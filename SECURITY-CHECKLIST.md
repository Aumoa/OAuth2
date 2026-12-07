# 공개 인증 서비스 보안 점검표

릴리스 후보와 실제 배포본을 각각 기록한다. API·권한·인증 저장소·공개 경로가 바뀌면 해당 항목을 다시 확인한다. 최초 점검의 실제 근거와 미해결 사항은 [2026-12-06 검토 기록](SECURITY-REVIEW.md)에 있다.

**기록 양식** — 점검일 / 서비스·환경 / 소스 SHA와 배포 이미지 digest / 점검자. 각 번호 옆에 **충족 · 미충족 · 부분 충족 · 미확인 · 해당 없음** 중 하나와 근거, 후속 담당자, 재검증일을 기록한다. 설계상 예외에는 적용 범위와 만료일을 적는다. 증거에는 테스트 이름·판정·설정 키·집계값을 남기고 실제 토큰, 비밀번호, 사용자 정보는 제외한다.

## 계정과 복구

| 번호 | 무엇을 확인하는가 | 확인 방법과 통과 기준 |
|---|---|---|
| A1 | DB 사본이 유출돼도 비밀번호 원문을 읽을 수 없는가? | 가입·변경·가져오기·로그인의 저장 경로를 추적한다. 임시 DB에서 같은 시험 비밀번호로 만든 두 계정의 저장값이 다르고, 개별 난수 salt와 비용이 있는 단방향 해시를 사용하며, 검증은 고정 시간 비교를 사용해야 한다. [OWASP 저장 지침](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) |
| A2 | 이전 계정도 해시 정책 강화의 혜택을 받는가? | 합성 구형 해시로 정상 로그인 후 새 비용·알고리즘으로 교체되는지, 실패 시 값이 보존되는지 확인한다. 운영은 형식·비용별 건수만 집계하고 새 비용을 실제 자원 한도에서 측정한다. |
| A3 | 공개 로그인·가입·인증 메일을 반복 호출해도 계정과 서비스가 보호되는가? | 제한 설정과 격리 테스트를 확인한다. 계정·출처별 로그인 시도 제한, 수신자별 메일 대기 시간·총량, 다중 인스턴스 공유, 정상 복구와 경보가 있어야 한다. 계정 존재 조회가 공개라면 필요성과 허용량을 기록한다. |
| A4 | 이메일 소유와 계정 복구를 올바르게 증명하는가? | 합성 계정으로 인증 전 로그인 제한, 충분한 난수, 제한 수명, 새 코드 발급 시 이전 코드 무효화, 사용 후 상태 변경을 확인한다. 복구 수단은 평소 인증 수준에 맞고 기존 세션을 폐기할 수 있어야 한다. |
| A5 | 비밀번호 하나가 공개돼도 운영자와 핵심 관리 작업을 보호하는가? | 피싱 저항성 MFA·패스키, 복구 수단, 최근 인증 시각 검사를 확인한다. 관리자 로그인, 조직 소유권 이전, 앱 시크릿 발급·리디렉션 변경에 요구하는 인증 수준을 각각 기록한다. |

## 세션과 사용자 권한

| 번호 | 무엇을 확인하는가 | 확인 방법과 통과 기준 |
|---|---|---|
| B1 | 브라우저 세션을 탈취·고정하기 어렵게 했는가? | 쿠키 설정과 로그인 전후 식별자 교체를 확인한다. 세션 쿠키는 HTTPS·HttpOnly·호스트 전용이며 SameSite 설정이 인증 흐름에 맞아야 한다. 서버 만료와 장치 기억 만료를 분리한다. |
| B2 | 로그아웃·장치 분실·계정 차단의 폐기 범위가 명확한가? | 격리된 두 브라우저에서 활성 세션, 기억 로그인, refresh token, 이미 발급한 access token이 각 동작 뒤 언제 효력을 잃는지 표로 기록한다. 장치 완전 제거와 침해 시 전체 폐기가 가능해야 한다. |
| B3 | 외부 사이트의 요청이 로그인 상태로 관리 작업을 할 수 없는가? | 쿠키 기반 쓰기 경로 목록을 만들고 CSRF 토큰 또는 사용자 정의 헤더 검사와 CORS를 함께 확인한다. 보호 값 누락과 미승인 출처는 상태 변경 없이 거절되고 일반 사용 경로는 정상이어야 한다. |
| B4 | 개인·조직·앱 권한 경계를 모든 쓰기 동작이 지키는가? | 소유자·관리자·일반 멤버·비회원·권한 회수 사용자를 행으로, 앱 생성·리디렉션·시크릿·역할·삭제를 열로 한 표를 작성한다. 서버가 인증한 실제 작업자를 기준으로 권한표와 테스트 결과가 일치해야 한다. |
| B5 | 역할과 개인정보를 사용자가 임의로 높일 수 없는가? | 프로필 수정 허용 목록, 조직 간 격리, 앱별 역할·그룹 매핑을 확인한다. 다른 앱의 역할, 검증 여부, 주체 식별자 등 권한성 claim은 서버가 계산하고 연결 서비스가 신뢰하는 그룹 식별자 사이에 충돌이 없어야 한다. |

## OIDC와 클라이언트

| 번호 | 무엇을 확인하는가 | 확인 방법과 통과 기준 |
|---|---|---|
| C1 | 코드가 올바른 클라이언트와 리디렉션에만 전달되는가? | 등록 URI의 정확한 비교와 문서화된 네이티브 loopback 예외, 검증 전 오류 리디렉션 금지를 확인한다. 공개 클라이언트의 S256 PKCE, confidential client 인증, 코드 교환 시 원래 조건과의 결합을 회귀 테스트한다. [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700.html) |
| C2 | 인증 응답과 토큰을 올바른 종류·대상·시각에만 수락하는가? | 발급 측과 각 연결 서비스에서 issuer, audience, 서명 알고리즘·키·만료, 용도별 token type과 요청에 사용한 state·nonce 검증을 확인한다. 다른 앱용 토큰과 테스트용 만료 토큰에 대한 거절 테스트가 있어야 한다. |
| C3 | 인가 코드와 refresh token을 한 번만 쓸 수 있는가? | 원자적인 발급·만료·소비, 동시 교환, 같은 계열 재사용, 클라이언트 삭제·재등록을 검토한다. 회전 후 이전 값이 무효이고 폐기 대상과 폐기 시점이 사용자 서비스까지 문서화돼야 한다. |
| C4 | 사용자 승인이 실제 발급 내용과 일치하는가? | 요청 scope, 명시적 claims, 등록 허용 범위, 이전 동의, UI 표시, ID Token·UserInfo·refresh 결과를 한 행에 대조한다. 신규 항목과 offline_access는 승인 정책을 충족하고 `prompt=none`으로 새 권한을 얻을 수 없어야 한다. [OIDC Core](https://openid.net/specs/openid-connect-core-1_0.html#Consent) |
| C5 | 서명 키와 클라이언트 시크릿을 교체·폐기할 수 있는가? | JWKS에는 공개 요소만 있고 개인 키 접근은 발급기에 한정돼야 한다. 격리 환경에서 신·구 키 겹침, 캐시된 JWKS를 가진 클라이언트, 유출 시 긴급 폐기를 확인한다. 클라이언트 시크릿은 최초 발급에만 표시하고 저장소에는 검증용 해시를 남긴다. |

## 운영 경계와 사고 대응

| 번호 | 무엇을 확인하는가 | 확인 방법과 통과 기준 |
|---|---|---|
| D1 | 인터넷 및 다른 워크로드에서 누가 Backend·DB·Redis에 접근할 수 있는가? | Ingress부터 Service, Pod 선택자, 네트워크 정책, 워크로드 신원, 내부 TLS까지 실제 배포를 대조한다. 관리 API 호출자는 인증되며 필요한 통신만 허용돼야 한다. Redis 논리 DB 번호는 권한 경계를 제공하지 않는다. |
| D2 | 런타임의 자격 증명 범위가 제한되는가? | Secret 값 대신 참조, DB의 실효 GRANT, Redis ACL, 메일 발송 IAM, 서비스 계정 RBAC, 키 마운트와 컨테이너 권한을 확인한다. 런타임·마이그레이션·백업을 구분하고 런타임의 관리자 권한을 제거한다. |
| D3 | DB·Redis 사본 및 백업 유출의 영향 범위가 제한되는가? | 각 저장소별로 개인정보, 해시, 서명 키, 그대로 쓸 수 있는 자격 증명의 보관 형태를 목록화한다. 백업 암호화 키를 분리하고 보존 기간·접근 이력과 장치 토큰 폐기를 확인한다. |
| D4 | 브라우저와 입력 처리에 방어가 있는가? | 공개 로그인 응답의 TLS·HSTS·CSP·Referrer-Policy·캐시를 확인한다. 토큰·프로필별 캐시 정책, Vue의 HTML 삽입 지점, SQL 매개변수화, 업로드 바이트·픽셀 상한·포맷 검증·재인코딩을 점검한다. |
| D5 | 로그인 사고를 탐지하면서 비밀이 로그에 남지 않는가? | 합성 인증 흐름의 표식으로 프록시·앱·수집기·보관소를 확인한다. 코드, 쿠키, Bearer, 시크릿, 메일 검증 링크는 가려지고 로그인 실패 급증·권한 변경·시크릿 발급·키 교체는 감사와 경보로 추적돼야 한다. |
| D6 | 배포 체인의 구성 요소가 보안 업데이트를 받는가? | 잠금 파일, .NET 전이 패키지, 운영 이미지 digest의 OS·네이티브 구성, 공개 Ingress 컨트롤러의 지원 수명을 확인한다. 권고별 배포 버전·기능 도달성·업데이트 기한을 기록하고 수정 후 같은 명령으로 재조회한다. |
| D7 | 인증 기반 전체를 복구할 수 있는가? | 격리된 환경에서 DB·서명 키 복원과 Redis 세션 유실 시 동작을 확인한다. 사고 시 계정·시크릿·키·토큰 폐기 순서, 연결 서비스 연락처, 복구 목표 시간과 실제 소요 시간을 기록한다. |

## B4 재점검 · 2026-12-06

**운영 배포 완료 · 운영 역할별 확인 대기.** 브라우저 요청은 BFF의 로그인 세션에서 작업자를 결정하고, Backend는 조직 앱을 변경하는 트랜잭션 안에서 현재 멤버십을 잠그고 역할을 확인한다. 앱 쓰기에는 생성·삭제, 리디렉션 URI·scope·그룹 매핑 저장, 시크릿 발급·폐기, 앱 역할 생성·삭제와 멤버 배정·해제가 포함된다. 시크릿 조회는 접두사 등 메타데이터만 반환한다. [권한 판정](OAuth2.Backend/Repositories/MySqlApplicationAccess.cs)

| 작업자 | 조직 앱 조회 | 조직 앱 변경 |
|---|---|---|
| owner / admin | 허용 | 두 역할 각각 허용 |
| member | 앱·시크릿 목록·역할·배정 멤버 조회 허용 | HTTP 403, 기존 설정과 배정 유지 |
| 비회원 / 조직에서 제거된 사용자 | HTTP 403 | HTTP 403 |
| admin에서 member로 강등 | 계속 허용 | 강등 직후 다음 요청부터 HTTP 403 |
| 미로그인 | 세션 필요 | BFF에서 HTTP 401 |

일회용 MySQL·Redis를 사용한 .NET 테스트 226개 통과, 실패·건너뜀 0개. Backend HTTP 테스트에서 역할별 상태 코드와 거절 후 저장값을 확인했다. BFF 테스트에서는 세션 계정과 역할을 배정받는 대상 계정이 구분되는지 확인했다. Edge에서 합성 역할 데이터를 사용해 편집 화면과 생성 페이지도 대조했다. [Backend 권한 테스트](OAuth2.Backend.Tests/Repositories/OrganizationApplicationAccessTests.cs) · [BFF 세션 테스트](OAuth2.Frontend.Tests/Services/ApplicationManagementProxyTests.cs)

배포 시에는 Frontend·Backend를 같은 릴리스로 전환한다. 두 서비스 사이의 앱 관리 요청 형식이 바뀌어 구버전과 신버전이 섞이면 해당 요청이 거절될 수 있다. 운영 검증에는 테스트 조직의 역할별 조회·변경 결과와 이미지 digest를 기록한다. 내부 서비스 호출자 인증과 네트워크 격리는 D1에서 별도로 추적한다.

운영 v1.4.1 배포를 2026-12-06 01:49 KST에 확인했다. 소스는 `fa002411b10aef0b81c24d90e7aa030bd2aaca35`이다.

- Backend `sha256:85b4fe6e3e32de305323232e92d86e9c28faf3dd7d4b24602584137b1400a3fc`
- Frontend `sha256:d999fd8c705644231a61f34578264150bb9c0f78935c5678d078bc3a060a7cce`

구버전 두 Pod와 Service 엔드포인트가 모두 사라진 뒤 Backend, Frontend 순으로 기동했다. 두 Pod의 실행 digest와 Ready 상태를 확인했다. 공개 Discovery·JWKS·로그인 HTTP 200, 비로그인 앱 관리 조회 HTTP 401, 기존 등록 7개의 PKCE S256 로그인 리디렉션 HTTP 302를 확인했다. 격리 MySQL·Redis로 .NET 테스트 226개를 다시 실행해 실패와 건너뜀 없이 통과했다.

운영 역할별 쓰기 검증은 대기 중이다. Viewer는 개인 소유 앱이다. 운영 테스트 조직의 앱과 owner·admin·member의 로그인 세션을 확보한 뒤, 두 관리자 역할의 쓰기 성공, member 조회 및 쓰기 HTTP 403, 거절 후 리디렉션 URI·시크릿 목록·앱 역할 유지 여부를 확인한다.

## D1 운영 재점검 · 2026-12-06

**미충족.** Kubernetes `default` 네임스페이스의 OAuth2와 공유 Redis를 읽기 전용으로 확인했다. OAuth2 실행 이미지의 인덱스 digest는 Backend `9598b3d675d0`, Frontend `cdff9541291d`로, 배포 기록의 `b5f5099` 후보와 일치한다. Redis 실행 버전은 7.4.10이다.

| 점검 대상 | 운영 근거 |
|---|---|
| 공개 경로와 Backend 호출자 | `accounts.libepriv.com`의 Ingress는 `oauth2-service:8080`을 통해 Frontend로 연결된다. Backend는 `oauth2-backend-service:8080` ClusterIP이며, 직접 연결된 Ingress나 Service 외부 IP는 확인되지 않았다. 확인한 애플리케이션 호출 설정은 `oauth2-frontend`의 `http://oauth2-backend-service:8080`이다. Backend의 같은 주소 참조는 `AllowedHosts` 설정이다. 배포 소스에는 Backend의 호출 서비스 인증이 없으며, Frontend·Backend·Redis Pod 모두 `default` 서비스 계정을 사용한다. Frontend·Backend의 시작·준비·생존 점검은 TCP다. Backend의 8080 소켓 스냅샷에는 연결이 없었으므로 설정에 드러나지 않는 간헐적 호출자는 판단할 수 없다. [BFF의 Backend 클라이언트 등록](OAuth2.Frontend/Program.cs) · [Backend 시작 설정](OAuth2.Backend/Program.cs) |
| NetworkPolicy와 집행 | 전체 네임스페이스의 표준 NetworkPolicy는 0개였다. 추가 네트워크 정책 API나 별도 정책 집행 컨트롤러는 Kubernetes API와 워크로드 목록에서 확인되지 않았고, `kube-flannel` DaemonSet에는 Flannel v0.28.4 컨테이너만 있었다. Flannel 자체는 NetworkPolicy를 집행하지 않으므로 집행 구성부터 검증해야 한다. 노드 방화벽과 클러스터 외부 방화벽 규칙은 확인 범위 밖이다. [Kubernetes NetworkPolicy](https://kubernetes.io/docs/concepts/services-networking/network-policies/) · [Flannel 정책 집행 문서](https://github.com/flannel-io/flannel/blob/master/Documentation/netpol.md) |
| Redis ACL·TLS | `redis-service:6379`는 headless ClusterIP이며 EndpointSlice는 `redis-0`을 가리킨다. 운영 Redis의 `CONFIG GET` 결과는 `port=6379`, `tls-port=0`, `protected-mode=no`였다. ACL 사용자는 `default` 한 개이며 `on`, `nopass`, `+@all`, `~*`, `&*`로 활성화돼 있다. Redis에 연결할 수 있는 클라이언트는 비밀번호 없이 모든 명령·키·Pub/Sub 채널을 사용할 수 있다. OAuth2 양쪽의 연결 설정에도 TLS 옵션이나 Redis 자격 증명 참조가 없다. [Redis ACL](https://redis.io/docs/latest/operate/oss_and_stack/management/security/acl/) · [Redis TLS](https://redis.io/docs/latest/operate/oss_and_stack/management/security/encryption/) |

**공유 Redis 소비자.** `CLIENT LIST TYPE NORMAL`의 원격 주소를 실행 중인 Pod IP와 대조했다. 단일 시점에서 조회 자체의 로컬 연결을 제외하고 9개 워크로드의 연결 33개를 확인했다. 아래의 중지된 워크로드도 재가동 시 연결이 필요할 수 있다.

| 확인 근거 | 워크로드 (`default`) |
|---|---|
| 활성 연결과 설정 | `oauth2-frontend`, `oauth2-backend`, `discord-bot`, `lychee`, `master-admin`, `master-server`, `noraebook-v2`, `npay`, `secret-gate`. `secret-gate`는 ConfigMap의 `DataProtection__RedisConnectionString`을 사용한다. |
| 설정에 Redis 참조가 있고 복제본 0개 | `noraebook`, `planka`, `minecraft`, `viewer-clone`. `viewer-clone`은 ConfigMap을 참조한다. |

**필요한 조치와 완료 기준**

1. **Backend 접근 제한과 호출자 인증.** Flannel과 호환되는 NetworkPolicy 집행 구성을 검증한 뒤 Backend의 앱 호출을 Frontend에서만 받도록 제한한다. 기존 TCP 상태 점검을 보존한다. HTTP 호출은 전용 워크로드 신원을 검증하는 TLS 연결로 전환한다. 격리 환경에서 Frontend 호출·시작·준비·생존 점검은 성공하고, 미승인 워크로드와 서비스 신원을 제시하지 않은 앱 호출은 차단돼야 한다.
2. **OAuth2 Redis 분리와 최소 권한.** 인증용 Redis를 공유 인스턴스에서 분리하고, Frontend·Backend에 각자 필요한 명령·키만 허용하는 ACL 계정을 제공한다. 인증용 인스턴스는 TLS만 수신하고 클라이언트가 인증서를 검증하도록 구성하며 무암호 기본 사용자를 비활성화한다. 공유 Redis에도 접근 제한·ACL·TLS를 적용하되, 위 목록의 서비스별 설정과 재가동 절차를 확인한 뒤 전환한다.
3. **세션과 연결 서비스 회귀 확인.** 인증용 Redis 이동 시 기존 브라우저 세션·기억 로그인·인가 코드의 보존 또는 만료 계획을 정한다. 격리 환경에서 로그인·로그아웃·코드 교환·OIDC Config/Basic과 공유 Redis를 사용하는 다른 서비스의 대표 흐름을 확인한다. 전환 후 정책 집행, 인증서 검증, 서비스별 ACL 범위, 허용·거절 결과를 배포 digest와 함께 기록한다.

**재현 범위.** Kubernetes의 Ingress·Service·EndpointSlice·NetworkPolicy·워크로드 및 ConfigMap 참조와 Redis의 `CONFIG GET`, `ACL USERS`, `ACL GETUSER default`, `CLIENT LIST TYPE NORMAL`을 사용했다. ACL 플래그와 권한 범위, Pod별 연결 수만 남겼다. 운영에서 새 접근을 시도하지 않았으며 Secret 원문과 Redis 키·값은 읽지 않았다.

## D1 Backend 격리 환경 재검증 · 2026-12-06

**Backend 접근 제한·서비스 신원 인증은 격리 환경에서 충족 · 운영 적용 대기.** 로컬 K3s `v1.35.5+k3s1` 두 노드에서 Flannel과 내장 kube-router 정책 컨트롤러를 사용했다. Frontend와 Backend는 각각 다른 노드의 실제 앱 컨테이너로 실행했다. Backend의 TCP 8443 인바운드는 같은 네임스페이스의 Frontend 라벨을 선택한다. Backend는 전용 CA가 서명한 클라이언트 인증서의 `clientAuth` 용도와 지정한 Frontend DNS SAN을 검증하고, Frontend는 Backend 인증서의 CA와 호출 DNS 이름을 검증한다. [NetworkPolicy](deploy/kubernetes/backend-ingress-policy.yaml) · [배포 설정](deploy/kubernetes/README.md)

| 검증 | 결과 |
|---|---|
| Frontend의 정상 호출 | 정책 아래에서 Frontend를 통한 `/jwks` 조회 HTTP 200. Backend가 발급한 JWKS의 `kid`를 확인했다. |
| 허용되지 않은 워크로드 | 같은 네임스페이스의 다른 Pod는 Backend와 같은 노드 및 다른 노드에서 모두 차단됐다. 다른 네임스페이스에서 Frontend와 같은 라벨을 가진 Pod도 차단됐다. 세 출발지 모두 정책 적용 전 TCP 연결이 가능했고, 적용 후 Backend Service와 Pod IP 양쪽에서 TCP 연결이 거부됐다. |
| 허용된 네트워크에서 인증서 거절 | 클라이언트 인증서 없음, 신뢰 CA가 발급했지만 DNS SAN이 다른 인증서, DNS SAN은 같지만 신뢰하지 않는 CA가 발급한 인증서 모두 TLS 연결 단계에서 거절됐다. Frontend도 Backend URL과 서버 인증서의 DNS SAN이 다르면 TLS 연결을 거절했다. |
| 시작 조건과 회귀 | 운영 모드의 Frontend와 Backend는 mTLS 설정이 없으면 시작을 거절했다. 정책이 적용된 상태에서 Backend Pod를 교체한 뒤 TCP 상태 점검이 Ready였고 컨테이너 재시작은 0회였다. Frontend를 통한 `/jwks`는 다시 HTTP 200을 반환했다. 일회용 MySQL·Redis로 기존 .NET 테스트 226개가 통과했다. |

운영 완료 기준에는 후보 정책 컨트롤러의 실제 집행 확인, 두 서비스의 인증서 및 포트 전환, 운영에서의 정상 호출·차단 증거가 남아 있다. 공유 Redis의 분리와 ACL·TLS 적용은 앞 절의 D1 운영 후속 조치에 포함된다. [격리 검증 스크립트](tests/backend-access/verify.ps1)

#### 운영 집행 canary 및 v1.4.2 후보 · 2026-12-06

운영은 Flannel v0.28.4와 kube-proxy를 사용한다. `liberty-desktopserver`에서 kube-router v2.11.0의 정책 집행 기능만 시작했다. 별도 검증 네임스페이스에서 정책 적용 전 비교 요청이 연결됐다. 정책 적용 후 허용된 요청은 Service와 Pod IP에서 성공했고, 비허용 요청은 두 경로의 TCP 연결 단계에서 차단됐다. 4개 운영 노드 전체 집행기 적용은 승인 대기 중이다. 운영 OAuth2에는 v1.4.1과 기존 HTTP 8080이 적용돼 있다.

후보 소스는 `3f28c1eec954efd1cd180c4bbce70fe65641af0d`다.

- Backend 후보 인덱스 `sha256:5da3bb5658befa1b0b611a2f3309db439c16b9c2e3d5be958b7445586b0114ea`
- Frontend 후보 인덱스 `sha256:f4ff66e5c7a81c1a6872a7cacaf6c2bb93207105874ad6c0ac841c85d1640efb`

게시한 amd64 후보 이미지로 격리 테스트를 다시 실행했다. 비허용 Pod의 Service·Pod IP TCP 연결, 인증서 미제시·잘못된 신원·미신뢰 CA의 TLS 연결이 모두 차단됐다. 정상 Frontend를 통한 JWKS는 HTTP 200이었고, Backend 재시작 후 TCP probe와 JWKS가 다시 통과했다. 운영 전환과 운영에서의 TLS 거절·대표 클라이언트 세션 검증은 남아 있다.

#### 운영 4노드 적용 · 2026-12-06

**운영 Backend 접근 제한·mTLS 및 대표 클라이언트 세션 검증 완료.** kube-router v2.11.0의 정책 집행 기능이 4개 노드에서 Ready였고 Flannel과 kube-proxy도 4개 노드에서 Ready였다. 각 노드의 임시 Service·Pod IP에서 허용 8건 성공, 비허용 8건 차단을 확인한 뒤 구버전 두 Deployment를 내렸다. Backend Service와 TCP probe를 8443으로 바꾸고 Backend→Frontend 순으로 기동했다. 두 Pod 모두 Ready이고 재시작은 0회였다.

운영 소스는 `3f28c1eec954efd1cd180c4bbce70fe65641af0d`다.

- Backend `sha256:5da3bb5658befa1b0b611a2f3309db439c16b9c2e3d5be958b7445586b0114ea`
- Frontend `sha256:f4ff66e5c7a81c1a6872a7cacaf6c2bb93207105874ad6c0ac841c85d1640efb`

비허용 검증 Pod는 실제 Backend의 Service와 Pod IP 양쪽에서 TCP 연결이 거절됐다. 네트워크상 허용된 검증 Pod는 TCP 연결에 성공했으나 서버의 클라이언트 인증서 요청에 응답할 인증서가 없어 TLS 단계에서 차단됐다. 실제 Frontend를 통한 JWKS, Discovery, 로그인 페이지는 HTTP 200을 반환했다. 기존 등록 7개의 PKCE S256 요청은 로그인으로 HTTP 302 응답을 받았다.

2026-12-08 KST에 대표 클라이언트 Karaoke에서 운영 Accounts 로그인 후 `https://karaoke.libepriv.com/`로 복귀한 것을 확인했다. 새로고침 후에도 로그인 상태와 로그아웃 메뉴가 유지됐다.

## C4 오프라인 접근 동의 재점검 · 2026-12-08

**운영 v1.5.0 적용 및 검증 완료.** 비밀번호나 기억된 계정으로 본인을 확인한 뒤 계정·앱에 저장된 `offline_access` 승인 범위를 조회한다. 최초 요청, 기존 승인에 없는 범위, 철회 후 요청, 명시적 `prompt=consent`는 확인을 다시 요구한다. `prompt=none`은 현재 승인이 전체 요청 범위를 포함할 때만 오프라인 접근을 허용하며 새 동의를 기록하지 않는다. 일반 인가 요청과 오프라인 접근으로 받은 갱신 토큰의 동작을 구분해 검증했다. [통합 테스트](OAuth2.Backend.Tests/Repositories/OfflineAccessTests.cs)

계정 정보에서 앱별 오프라인 접근을 철회할 수 있다. 철회 전에 발급된 해당 앱의 갱신 토큰과 미교환 오프라인 인가 코드는 철회 뒤와 재동의 뒤 모두 거절된다. 이미 발급된 액세스 토큰은 기존 만료까지 유효할 수 있다. 브라우저의 철회 요청은 현재 세션 계정과 요청 보호 헤더를 검증한다. [철회 경계 테스트](OAuth2.Frontend.Tests/Services/OfflineAccessProxyTests.cs)

격리 MySQL·Redis에서 .NET 테스트 231개가 통과했다. Edge에서 최초 동의, 기억 로그인 시 생략, 범위 확대, `prompt=consent`, 계정 화면의 철회와 갱신 토큰 재발급을 확인했다. 공식 Basic OP는 32 PASSED·3 REVIEW, 실패·경고 0개였으며 `oidcc-refresh-token`도 통과했다.

운영 전환 전에 MySQL 마이그레이션 24를 적용하고 Frontend와 Backend를 함께 전환한다. 기존 갱신 토큰은 현재 정책의 만료 또는 사용자 철회까지 사용할 수 있다. 기존 토큰에서 지속 동의를 추정하지 않으므로 전환 후 첫 오프라인 인가에서 동의를 받을 수 있다. 운영에서 철회를 처리하기 시작한 뒤에는 동의 버전을 검사하지 않는 Backend를 배포하면 철회 상태를 집행할 수 없으므로 호환되는 버전으로 복구한다. [마이그레이션](OAuth2.Backend/SQL/AddOfflineConsentVersion.cs)

### 운영 적용 · 2026-12-08

소스는 `9f9fcb5ff07638ab39dae02c42e3cc86e5b04c53`이다. Backend 인덱스 digest는
`sha256:9a8e2552991fd291e55e71b79fc15332c9aea05f2a31eaf6cb7db662fbb9be05`,
Frontend는 `sha256:38875d12d74aeff6ff065d756f86e741863b6a06d5cf959f232ef6cd5d45028b`이다.
운영 MySQL의 23 스키마와 전체 백업을 확인한 뒤 24를 적용했다.
추가 열 세 개의 형식과 기본값, 계정·앱·승인·갱신 토큰 행 수 보존을 확인했다.
Frontend와 Backend를 내린 뒤 Backend부터 새 이미지로 시작했다.
Discovery·JWKS·로그인 HTTP 200, Backend 8443 NetworkPolicy 차단과 인증서 없는 TLS 거절을 확인했다.

| 운영 검증 | 결과 |
| --- | --- |
| 최초 오프라인 접근 요청 | 동의 화면을 여는 응답을 확인했고 동의 후 토큰 발급과 갱신이 성공했다. |
| 동일 범위 및 추가 동의 | 동일 범위는 `prompt=consent` 없이 기존 동의를 재사용했다. 범위 증가와 명시적 `prompt=consent`는 다시 동의를 요구했다. |
| 계정의 앱별 철회 | 계정의 오프라인 접근 목록에서 앱을 확인했다. 요청 보호 헤더 없는 철회는 403, 정상 철회는 성공했고 목록에서 앱이 사라졌다. |
| 기존 자격 증명 | 철회 전에 발급한 갱신 토큰과 미교환 인가 코드는 각각 HTTP 400 `invalid_grant`였다. |
| 재동의 | 다시 동의를 요구했으며 재동의 후 새 갱신 토큰의 발급과 갱신이 성공했다. |

운영 테스트는 일회용 계정·앱으로 로그인 화면이 사용하는 API를 검증했다.
화면 렌더링은 앞선 격리 브라우저 검증에서 확인했다. 운영 테스트 세션과 DB 행은 정리했다.
운영 철회 후 복구는 마이그레이션 24와 철회 상태를 보존하고, 이 v1.5.0 이미지 쌍 또는
동의 버전을 검사하는 검증된 후속 버전으로 진행한다. 호환 쌍을 복구할 수 없으면 점검 상태에서 전진 수정한다.

## 이 저장소에서 다시 실행하기

- **기능 회귀** — 루트에서 `dotnet test OAuth2.slnx`. 일회용 MySQL 포트를 `OAUTH2_TEST_MYSQL_PORT`, 일회용 Redis 연결 문자열을 `OAUTH2_TEST_REDIS`에 지정한다. 실행 후 통과·실패·건너뜀 수를 모두 기록한다. [MySQL 테스트 조건](OAuth2.Backend.Tests/Repositories/MySqlFactAttribute.cs) · [Redis 테스트 조건](OAuth2.Frontend.Tests/Services/RedisFactAttribute.cs)
- **의존성** — 루트에서 `dotnet list OAuth2.slnx package --vulnerable --include-transitive`, `OAuth2.Web`에서 `npm audit --json`을 실행한다. 조회 실패와 결과 0건을 구별하고 npm은 권고 ID 기준으로 중복을 제거한다.
- **OIDC 회귀** — 로컬 격리 환경에서 Config와 Basic 계획을 모두 실행한다. 결과 요약, REVIEW 증거, 소스 SHA와 이미지 식별자를 보관한다. [러너 사용법](tests/oidc-conformance/README.md)
- **운영 대조** — 릴리스 기록의 digest와 실제 Deployment를 비교한다. 비밀값을 제외한 배포 설정, IngressClass·Service·NetworkPolicy와 일반 로그인 응답 헤더를 기록한다. 복원·폐기·제한 동작 시험에는 격리 환경을 사용한다.
