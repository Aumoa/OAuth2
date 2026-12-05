# OAuth2 Backend 접근 제한

Backend는 전용 HTTPS 리스너에서 Frontend의 클라이언트 인증서를 요구한다. NetworkPolicy는 같은 네임스페이스의 `app=oauth2-frontend` Pod에만 `app=oauth2-backend` Pod의 TCP 8443을 허용한다. Pod 라벨과 Secret 사용 권한은 배포 주체로 제한한다. [정책](backend-ingress-policy.yaml) · [Kubernetes 정책 집행 조건](https://kubernetes.io/docs/concepts/services-networking/network-policies/)

## 배포 설정

| 대상 | 설정 |
|---|---|
| 양쪽 | `BackendTls__CertificatePath`, `BackendTls__PrivateKeyPath`, `BackendTls__CaCertificatePath`에 각각 자신의 PEM 인증서·개인 키와 상대방을 발급한 전용 CA의 PEM 번들 경로를 지정한다. 각 워크로드에는 자신의 키만 읽기 전용으로 마운트하고, CA 서명 키는 클러스터 밖에서 관리한다. |
| Backend | 서버 인증서에는 `serverAuth`와 Frontend가 호출하는 Backend DNS 이름의 SAN을 넣는다. `BackendTls__FrontendDnsName`은 허용할 Frontend DNS SAN이며 기본값은 `oauth2-frontend`다. TLS 리스너 기본 포트는 8443이다. 다른 `BackendTls__Port`를 사용하면 Service의 `targetPort`, TCP probe, NetworkPolicy 포트도 맞춘다. |
| Frontend | 클라이언트 인증서에는 `clientAuth`와 Backend에 설정한 정확한 Frontend DNS SAN을 넣는다. `OAuth2__BackendUrl`은 예를 들어 `https://oauth2-backend-service:8443`으로 지정한다. DNS 이름과 서버 인증서가 일치해야 한다. |

`Development`에서 `BackendTls` 전체가 생략되면 기존 로컬 실행 방식으로 동작한다. 그 외 환경에는 양쪽 모두 인증서 설정이 필요하다. 현재 프로필은 전용 CA가 직접 발급한 단기 인증서를 사용하고 온라인 폐기 조회를 사용하지 않는다. 새 CA를 함께 신뢰하도록 번들을 배포한 뒤 인증서를 교체하고 기존 CA를 제거한다. 각 단계에서 Pod를 재생성해 파일을 다시 읽고 기존 연결을 닫는다.

운영 클러스터에는 정책 집행 컨트롤러가 필요하다. 운영 도입 전 후보 컨트롤러로 허용·차단을 재검증한다. 새 Frontend·Backend를 같은 릴리스로 전환하면서 인증서·Backend Service의 대상 포트·TCP probe를 맞춘다. 평문 연결을 쓰는 기존 인스턴스가 있는 상태에서 새 정책이 기존 Backend Pod를 먼저 선택하면 기존 경로가 끊긴다. 기존 경로를 별도로 유지하면서 신버전 쌍을 검증한 뒤 공개 트래픽을 넘기거나, 점검창을 사용한다. Redis 정책 및 ACL·TLS 전환은 공유 소비자 확인 후 진행한다. [점검표의 기존 운영 근거](../../SECURITY-CHECKLIST.md#d1-운영-재점검--2026-12-06)

## 격리 검증

PowerShell 7, Docker Desktop의 Linux 컨테이너, `k3d`, `kubectl`, `openssl`, .NET SDK를 사용한다. 아래 명령은 별도의 로컬 Kubernetes API를 사용하고 기본 kubeconfig를 변경하지 않는다. 테스트는 자체 인증서와 Redis를 만들고 `/jwks`를 사용한다.

```powershell
$lab = New-Item -ItemType Directory -Force artifacts/d1-backend-access
k3d cluster create oauth2-d1 --servers 1 --agents 1 --api-port '127.0.0.1:16550' `
    --kubeconfig-update-default=false --kubeconfig-switch-context=false `
    --k3s-arg '--disable=traefik,servicelb,metrics-server@server:0' --wait
k3d kubeconfig get oauth2-d1 | Set-Content -Encoding ascii "$($lab.FullName)/kubeconfig.yaml"

foreach ($name in 'Backend', 'Frontend') {
    $output = Join-Path $lab.FullName ($name.ToLowerInvariant())
    dotnet publish "OAuth2.$name/OAuth2.$name.csproj" -c Release -o $output
    @"
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY . .
ENTRYPOINT ["dotnet", "OAuth2.$name.dll"]
"@ | docker build -f - -t "oauth2-d1-$($name.ToLowerInvariant()):local" $output
}
docker pull redis:7-alpine
docker pull curlimages/curl:8.17.0
k3d image import oauth2-d1-backend:local oauth2-d1-frontend:local redis:7-alpine curlimages/curl:8.17.0 -c oauth2-d1
./tests/backend-access/verify.ps1 -Kubeconfig "$($lab.FullName)/kubeconfig.yaml"
```

테스트는 두 노드에서 실제 TCP 접속을 측정한다. 정책 적용 전 연결 가능, 적용 후 Service·Pod IP 양쪽에서 다른 워크로드 차단, Frontend 경로의 JWKS 성공, 잘못된 인증서의 TLS 실패, Backend TCP probe 정상 상태를 각각 확인한다. 완료 후 `k3d cluster delete oauth2-d1`로 격리 클러스터를 정리한다. [K3s 정책 컨트롤러](https://docs.k3s.io/networking/networking-services#network-policy-controller)
