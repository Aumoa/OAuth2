#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateSet('Config', 'Basic', 'Stop')]
    [string]$Plan = 'Config',
    [switch]$ReuseBuild,
    [string]$Rerun
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$compose = Join-Path $PSScriptRoot 'compose.yaml'
if ($Plan -eq 'Stop') {
    docker compose -f $compose stop
    return
}

$work = Join-Path $root 'artifacts/oidc-conformance'
$suite = Join-Path $work 'suite'
$python = Join-Path $work 'venv/Scripts/python.exe'
$suiteCommit = '16ad152b1b2c0baacd3d2519128340d95deb2b8c'
$issuer = 'https://frontend:8443'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:CONFORMANCE_DEV_MODE = '1'
$env:CONFORMANCE_SERVER = 'https://127.0.0.1:18443/'
$env:CONFORMANCE_SERVER_LOCAL = 'https://nginx:8443/'
$env:CONFORMANCE_SERVER_MTLS = 'https://nginx:8444/'
$env:PYTHONUTF8 = '1'
$tls = New-Item -ItemType Directory -Path "$work/tls" -Force

if (!(Test-Path "$tls/frontend.crt") -or !(Test-Path "$tls/frontend.key")) {
    $rsa = [Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=frontend', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $san = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $san.AddDnsName('frontend')
        $request.CertificateExtensions.Add($san.Build())
        $now = [DateTimeOffset]::UtcNow
        $certificate = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddYears(1))
        $certificate.ExportCertificatePem() | Set-Content "$tls/frontend.crt"
        $rsa.ExportPkcs8PrivateKeyPem() | Set-Content "$tls/frontend.key"
        $certificate.Dispose()
    } finally {
        $rsa.Dispose()
    }
}

if (!(Test-Path "$suite/.git")) {
    git clone --depth 1 --single-branch --branch release-v5.1.43 https://github.com/openid-certification/conformance-suite.git $suite
}
if ((git -C $suite rev-parse HEAD) -ne $suiteCommit) {
    throw "Expected the official Suite checkout at $suiteCommit in $suite."
}
if (!(Test-Path "$work/venv/.ready")) {
    python -m venv "$work/venv"
    & $python -m pip install -r "$suite/scripts/requirements.txt"
    New-Item "$work/venv/.ready" -ItemType File -Force | Out-Null
}
if ($Plan -eq 'Basic' -and !(Test-Path "$work/venv/.browser-ready")) {
    & $python -m pip install playwright==1.65.3
    New-Item "$work/venv/.browser-ready" -ItemType File -Force | Out-Null
}

if (!$ReuseBuild) {
    dotnet publish "$root/OAuth2.Frontend" -c Release -o "$work/frontend"
    dotnet publish "$root/OAuth2.Backend" -c Release -o "$work/backend"
    git -C $root rev-parse HEAD | Set-Content "$work/build-source.txt"
    git -C $root status --short | Add-Content "$work/build-source.txt"
} elseif (!(Test-Path "$work/frontend/OAuth2.Frontend.dll") -or
          !(Test-Path "$work/backend/OAuth2.Backend.dll")) {
    throw 'No existing provider build. Run without -ReuseBuild first.'
}

docker compose -f $compose up -d --pull missing
if (!$ReuseBuild) {
    docker compose -f $compose restart backend frontend
}

$ready = $false
for ($attempt = 0; $attempt -lt 60; $attempt++) {
    try {
        Invoke-RestMethod "${env:CONFORMANCE_SERVER}api/plan/available" -SkipCertificateCheck -TimeoutSec 2 | Out-Null
        docker compose -f $compose exec -T redis wget -q --no-check-certificate -O /dev/null "$issuer/jwks"
        $ready = $true
        break
    } catch {
        Start-Sleep -Seconds 2
    }
}
if (!$ready) {
    docker compose -f $compose logs --tail 60 backend frontend server nginx
    throw 'The Suite and provider did not become ready.'
}

$run = New-Item -ItemType Directory -Path "$work/results/$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))-$Plan"
$configPath = Join-Path $run 'plan.json'
$config = @{
    description = "OAuth2 local $Plan"
    server = @{ discoveryUrl = "$issuer/.well-known/openid-configuration" }
}
$testPlan = 'oidcc-config-certification-test-plan'
if ($Plan -eq 'Basic') {
    $testPlan = 'oidcc-basic-certification-test-plan[server_metadata=discovery][client_registration=static_client]'
    . "$PSScriptRoot/basic-fixtures.ps1"
}
$config | ConvertTo-Json -Depth 12 | Set-Content $configPath -Encoding utf8NoBOM
"Suite: $suiteCommit" | Set-Content "$run/source.txt"
if (Test-Path "$work/build-source.txt") {
    Get-Content "$work/build-source.txt" | Add-Content "$run/source.txt"
}
$options = @('--export-dir', $run.FullName, '--verbose', '--no-parallel')
if ($Rerun) { $options += @('--rerun', $Rerun) }

Write-Host "OIDC results: $run"
$PSNativeCommandUseErrorActionPreference = $false
Push-Location $run.FullName
try {
    $entry = @("$suite/scripts/run-test-plan.py")
    if ($Plan -eq 'Basic') { $entry = @("$PSScriptRoot/browser.py") + $entry }
    & $python -u @entry @options $testPlan 'plan.json' 2>&1 |
        Tee-Object -FilePath "$run/runner.log"
    $result = $LASTEXITCODE
} finally {
    Pop-Location
    docker compose -f $compose logs --since $run.CreationTimeUtc.ToString('o') backend frontend |
        Set-Content "$run/provider.log"
}
if ($result -eq 0) {
    $outcomes = (Get-Content "$run/runner.log") -replace '\x1b\[[0-9;]*m', '' |
        Select-String -Pattern 'Test \[\d+:\d+\].* - result (\w+)'
    if (!$outcomes -or ($outcomes | Where-Object { $_.Matches[0].Groups[1].Value -ne 'PASSED' })) {
        Write-Host 'The Suite reported a result that requires review or a rerun.'
        $result = 2
    }
}
exit $result
