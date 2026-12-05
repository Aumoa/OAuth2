#Requires -Version 7.0
param(
    [Parameter(Mandatory)]
    [string]$Kubeconfig
)

$ErrorActionPreference = 'Stop'
$kubeconfigPath = (Resolve-Path -LiteralPath $Kubeconfig).Path
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$appNamespace = 'oauth2-d1'
$peerNamespace = 'oauth2-d1-peer'

function Invoke-LabKube([string[]]$Arguments) {
    & kubectl --kubeconfig $kubeconfigPath --context k3d-oauth2-d1 @Arguments
    if ($LASTEXITCODE -ne 0) { throw "kubectl failed with exit code $LASTEXITCODE ($($Arguments[0]))." }
}

function Invoke-OpenSsl([string[]]$Arguments) {
    & openssl @Arguments | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "openssl failed with exit code $LASTEXITCODE ($($Arguments[0]))." }
}

function New-TestAuthority([string]$Name) {
    Invoke-OpenSsl @('genrsa', '-out', "$Name.key", '2048')
    Invoke-OpenSsl @('req', '-config', 'req.cnf', '-new', '-x509', '-key', "$Name.key", '-out', "$Name.crt", '-days', '2',
        '-subj', "/CN=$Name", '-addext', 'basicConstraints=critical,CA:TRUE',
        '-addext', 'keyUsage=critical,keyCertSign,cRLSign')
}

function New-TestCertificate([string]$Name, [string]$DnsName, [string]$Usage, [string]$Authority, [int]$Serial) {
    Invoke-OpenSsl @('genrsa', '-out', "$Name.key", '2048')
    Invoke-OpenSsl @('req', '-config', 'req.cnf', '-new', '-key', "$Name.key", '-out', "$Name.csr", '-subj', "/CN=$DnsName")
    @('basicConstraints=critical,CA:FALSE', 'keyUsage=critical,digitalSignature,keyEncipherment',
        "extendedKeyUsage=$Usage", "subjectAltName=DNS:$DnsName") | Set-Content -Encoding ascii "$Name.ext"
    Invoke-OpenSsl @('x509', '-req', '-in', "$Name.csr", '-CA', "$Authority.crt", '-CAkey', "$Authority.key",
        '-set_serial', "$Serial", '-days', '2', '-extfile', "$Name.ext", '-out', "$Name.crt")
}

function Set-LabSecret([string]$Name, [string[]]$Files) {
    Invoke-LabKube (@('create', 'secret', 'generic', $Name, '-n', $appNamespace, '--dry-run=client', '-o', 'yaml') + $Files) |
        & kubectl --kubeconfig $kubeconfigPath --context k3d-oauth2-d1 apply -f -
    if ($LASTEXITCODE -ne 0) { throw "Failed to apply test secret $Name." }
}

function New-ProbePod([string]$Namespace, [string]$Name, [string]$App, [string]$Node, [switch]$UseTestCertificates) {
    Invoke-LabKube @('delete', 'pod', $Name, '-n', $Namespace, '--ignore-not-found=true', '--grace-period=1', '--wait=true')
    $container = @{name = 'curl'; image = 'curlimages/curl:8.17.0'; command = @('sleep', '3600')}
    $spec = @{
        restartPolicy = 'Never'; automountServiceAccountToken = $false
        nodeSelector = @{'kubernetes.io/hostname' = $Node}; containers = @($container)
    }
    if ($UseTestCertificates) {
        $container.volumeMounts = @(@{name = 'test-certs'; mountPath = '/test-certs'; readOnly = $true})
        $spec.volumes = @(@{name = 'test-certs'; secret = @{secretName = 'lab-probe-tls'}})
    }

    @{
        apiVersion = 'v1'; kind = 'Pod'; spec = $spec
        metadata = @{name = $Name; namespace = $Namespace; labels = @{app = $App}}
    } | ConvertTo-Json -Depth 12 -Compress | & kubectl --kubeconfig $kubeconfigPath --context k3d-oauth2-d1 apply -f -
    if ($LASTEXITCODE -ne 0) { throw "Failed to apply test Pod $Name." }
    Invoke-LabKube @('wait', '--for=condition=Ready', "pod/$Name", '-n', $Namespace, '--timeout=90s')
}

function Measure-LabRequest([string]$Namespace, [string]$Pod, [string]$Url, [string[]]$TlsArguments = @()) {
    $command = 'curl -s -o /dev/null --tls-max 1.2 --connect-timeout 2 --max-time 5 --write-out "%{http_code} %{time_connect}" "$@"; printf " %s\n" "$?"'
    $result = Invoke-LabKube (@('exec', '-n', $Namespace, $Pod, '--', 'sh', '-c', $command, 'curl') + $TlsArguments + $Url)
    if ($result -notmatch '^(\d{3}) (\d+\.\d+) (\d+)$') { throw "Unexpected curl result from $Pod." }
    [pscustomobject]@{Http = $Matches[1]; Connected = [double]::Parse($Matches[2], [cultureinfo]::InvariantCulture) -gt 0; Exit = [int]$Matches[3]}
}

function Set-LabBackendUrl([string]$Url) {
    Invoke-LabKube @('set', 'env', 'deployment/oauth2-frontend', '-n', $appNamespace, "OAuth2__BackendUrl=$Url")
    Invoke-LabKube @('rollout', 'status', 'deployment/oauth2-frontend', '-n', $appNamespace, '--timeout=90s')
}

$endpoint = [uri](Invoke-LabKube @('config', 'view', '--minify', '-o', 'jsonpath={.clusters[0].cluster.server}'))
if (!$endpoint.IsLoopback -or $endpoint.Scheme -ne 'https') { throw 'The D1 lab requires an HTTPS loopback Kubernetes API.' }

foreach ($namespace in $appNamespace, $peerNamespace) {
    Invoke-LabKube @('create', 'namespace', $namespace, '--dry-run=client', '-o', 'yaml') |
        & kubectl --kubeconfig $kubeconfigPath --context k3d-oauth2-d1 apply -f -
    if ($LASTEXITCODE -ne 0) { throw "Failed to apply test namespace $namespace." }
}

$certDirectory = New-Item -ItemType Directory -Force -Path (Join-Path $repo "artifacts/d1-backend-access/certs-$([guid]::NewGuid().ToString('N'))")
Push-Location -LiteralPath $certDirectory.FullName
try {
    @('[req]', 'distinguished_name=dn', '[dn]') | Set-Content -Encoding ascii 'req.cnf'
    New-TestAuthority 'lab-ca'
    New-TestAuthority 'untrusted-ca'
    New-TestCertificate 'backend' 'oauth2-backend-service' 'serverAuth' 'lab-ca' 1
    New-TestCertificate 'frontend' 'oauth2-frontend' 'clientAuth' 'lab-ca' 2
    New-TestCertificate 'other-client' 'other-workload' 'clientAuth' 'lab-ca' 3
    New-TestCertificate 'untrusted-client' 'oauth2-frontend' 'clientAuth' 'untrusted-ca' 1
    Invoke-OpenSsl @('genrsa', '-out', 'signing.key', '2048')
    Set-LabSecret 'lab-backend-tls' @('--from-file=tls.crt=backend.crt', '--from-file=tls.key=backend.key',
        '--from-file=ca.crt=lab-ca.crt', '--from-file=signing.key=signing.key')
    Set-LabSecret 'lab-frontend-tls' @('--from-file=tls.crt=frontend.crt', '--from-file=tls.key=frontend.key',
        '--from-file=ca.crt=lab-ca.crt')
    Set-LabSecret 'lab-probe-tls' @('--from-file=ca.crt=lab-ca.crt', '--from-file=other-client.crt',
        '--from-file=other-client.key', '--from-file=untrusted-client.crt', '--from-file=untrusted-client.key')
}
finally {
    Pop-Location
    Get-ChildItem -LiteralPath $certDirectory.FullName -File | ForEach-Object { Remove-Item -LiteralPath $_.FullName }
    Remove-Item -LiteralPath $certDirectory.FullName
}

Invoke-LabKube @('delete', 'networkpolicy', 'oauth2-backend-ingress', '-n', $appNamespace, '--ignore-not-found=true')
Invoke-LabKube @('apply', '-f', (Join-Path $PSScriptRoot 'fixtures.yaml'), '-n', $appNamespace)
foreach ($deployment in 'redis', 'oauth2-backend', 'oauth2-frontend') {
    Invoke-LabKube @('rollout', 'restart', "deployment/$deployment", '-n', $appNamespace)
    Invoke-LabKube @('rollout', 'status', "deployment/$deployment", '-n', $appNamespace, '--timeout=90s')
}
New-ProbePod $appNamespace 'allowed-network' 'oauth2-frontend' 'k3d-oauth2-d1-agent-0' -UseTestCertificates
New-ProbePod $appNamespace 'other-workload' 'probe' 'k3d-oauth2-d1-agent-0'
New-ProbePod $appNamespace 'other-on-backend-node' 'probe' 'k3d-oauth2-d1-server-0'
New-ProbePod $peerNamespace 'other-namespace' 'oauth2-frontend' 'k3d-oauth2-d1-agent-0'

$backendService = "https://oauth2-backend-service.$appNamespace.svc.cluster.local:8443/api/v1/oidc/jwks"
$backendIp = Invoke-LabKube @('get', 'pod', '-n', $appNamespace, '-l', 'app=oauth2-backend', '--field-selector=status.phase=Running',
    '-o', 'jsonpath={.items[0].status.podIP}')
$backendPod = "https://$($backendIp):8443/api/v1/oidc/jwks"
$deniedSources = @(
    @{Namespace = $appNamespace; Pod = 'other-workload'},
    @{Namespace = $appNamespace; Pod = 'other-on-backend-node'},
    @{Namespace = $peerNamespace; Pod = 'other-namespace'}
)
foreach ($source in $deniedSources) {
    if (!(Measure-LabRequest $source.Namespace $source.Pod $backendService).Connected) {
        throw "TCP baseline failed from $($source.Pod) before applying the policy."
    }
    Write-Output "PASS TCP baseline $($source.Pod)"
}

Invoke-LabKube @('apply', '-n', $appNamespace, '-f', (Join-Path $repo 'deploy/kubernetes/backend-ingress-policy.yaml'))
foreach ($source in $deniedSources) {
    foreach ($url in $backendService, $backendPod) {
        for ($attempt = 0; $attempt -lt 5; $attempt++) {
            $result = Measure-LabRequest $source.Namespace $source.Pod $url
            if (!$result.Connected -and $result.Http -eq '000' -and $result.Exit -in 7, 28) { break }
            Start-Sleep -Seconds 1
        }
        if ($result.Connected -or $result.Http -ne '000' -or $result.Exit -notin 7, 28) {
            throw "Expected NetworkPolicy to block $($source.Pod) to $url, but got curl $($result.Exit) and HTTP $($result.Http)."
        }
    }
    Write-Output "PASS NetworkPolicy blocks TCP to Service and Pod IP from $($source.Pod)"
}

$backendFromAllowedPod = 'https://oauth2-backend-service:8443/api/v1/oidc/jwks'
foreach ($identity in 'none', 'other-client', 'untrusted-client') {
    $tlsArguments = @('--cacert', '/test-certs/ca.crt')
    if ($identity -ne 'none') {
        $tlsArguments += @('--cert', "/test-certs/$identity.crt", '--key', "/test-certs/$identity.key")
    }
    $result = Measure-LabRequest $appNamespace 'allowed-network' $backendFromAllowedPod $tlsArguments
    if (!$result.Connected -or $result.Http -ne '000' -or $result.Exit -notin 35, 56) {
        throw "Expected a TLS handshake rejection for $identity."
    }
    Write-Output "PASS mTLS rejects $identity after TCP connects"
}

$frontendJwks = 'http://oauth2-service:8080/jwks'
$jwks = Invoke-LabKube @('exec', '-n', $appNamespace, 'allowed-network', '--', 'curl', '-fsS', '--max-time', '5', $frontendJwks) |
    ConvertFrom-Json
if ($jwks.keys.Count -ne 1 -or !$jwks.keys[0].kid) { throw 'Frontend did not receive valid JWKS from Backend.' }
Write-Output 'PASS Frontend -> Backend mTLS JWKS (HTTP 200)'

try {
    $mismatchedUrl = "https://oauth2-backend-service.$appNamespace.svc.cluster.local:8443"
    Set-LabBackendUrl $mismatchedUrl
    $frontendPods = Invoke-LabKube @('get', 'pods', '-n', $appNamespace, '-l', 'app=oauth2-frontend,component=frontend', '-o', 'json') |
        ConvertFrom-Json
    $configuredPod = $frontendPods.items | Where-Object {
        !$_.metadata.deletionTimestamp -and ($_.spec.containers.env | Where-Object { $_.name -eq 'OAuth2__BackendUrl' -and $_.value -eq $mismatchedUrl })
    } | Select-Object -First 1
    if (!$configuredPod.status.podIP) { throw 'The Frontend Pod for the certificate-name test is missing.' }
    $result = Measure-LabRequest $appNamespace 'allowed-network' "http://$($configuredPod.status.podIP):8080/jwks"
    $frontendLogs = Invoke-LabKube @('logs', '-n', $appNamespace, $configuredPod.metadata.name, '--tail=150')
    $nameRejected = [bool]($frontendLogs -match 'RemoteCertificateNameMismatch')
    if ($result.Http -ne '500' -or !$nameRejected) {
        throw "Expected a DNS SAN rejection from Frontend. HTTP $($result.Http), curl $($result.Exit), name mismatch logged $nameRejected."
    }
    Write-Output 'PASS Frontend rejects a mismatched Backend certificate DNS name'
}
finally {
    Set-LabBackendUrl 'https://oauth2-backend-service:8443'
}
Invoke-LabKube @('rollout', 'restart', 'deployment/oauth2-backend', '-n', $appNamespace)
Invoke-LabKube @('rollout', 'status', 'deployment/oauth2-backend', '-n', $appNamespace, '--timeout=90s')
$restarts = Invoke-LabKube @('get', 'pod', '-l', 'app=oauth2-backend', '-n', $appNamespace,
    '-o', 'jsonpath={.items[0].status.containerStatuses[0].restartCount}')
if ($restarts -ne '0') { throw "Backend restarted during verification ($restarts)." }
Invoke-LabKube @('exec', '-n', $appNamespace, 'allowed-network', '--', 'curl', '-fsS', '--max-time', '5', '-o', '/dev/null', $frontendJwks)
Write-Output 'PASS Backend starts with NetworkPolicy applied, TCP probes are Ready and JWKS returns HTTP 200'
