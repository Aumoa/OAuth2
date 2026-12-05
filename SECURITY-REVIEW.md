# 인증 서비스 보안 검토 · 2026-12-06

**우선 조치할 대상은 조직 앱 관리 권한, Backend·Redis 접근 제한, 운영 DB 계정이다.** 이 서비스에서 발급한 역할이나 개인정보를 신뢰하는 다른 서비스에도 영향이 이어진다. 다음 검토에는 [반복 점검표](SECURITY-CHECKLIST.md)를 사용한다.

## 검토 범위와 근거

| 대상 | 확인한 범위 |
|---|---|
| 코드 | 배포 후보 `b5f5099`의 Vue 로그인·동의 화면, ASP.NET Frontend(BFF)와 Backend, 공유 OIDC 정책, MySQL·Redis 저장소 및 기존 테스트. |
| 운영 | `accounts.libepriv.com` 로그인 페이지의 일반 응답 헤더, Kubernetes Deployment·Service·Ingress·NetworkPolicy와 관련 설정을 읽기 전용으로 확인했다. 운영 이미지 digest 접두사는 Backend `0cd354d7cf4e`, Frontend `1cc676e6fe1e`이고, 배포 기록상 소스는 `f2bb76e`다. 아래에서 후보 변경은 별도로 표시했다. |
| 검증 | 후보 소스에서 일회용 MySQL 8·Redis 7로 `dotnet test OAuth2.slnx --no-restore`를 실행했다. 223개 통과, 실패·건너뜀 0개. NuGet 직접·전이 패키지 7개 프로젝트와 웹 npm 잠금 파일을 조회했다. |
| 증거의 한계 | 운영 사용자의 요청·DB 행·Redis 값·Secret 원문을 열람하거나 운영에서 취약점 재현을 시도하지 않았다. 클러스터 밖 방화벽·WAF, 실제 DB 권한표, 백업 복원, 연결 서비스 각각의 토큰 검증과 운영 이미지의 OS 패키지 상태는 별도 확인 대상이다. |

## 우선 조치

### 1. 높음 · 일반 조직 멤버에게도 조직 앱 쓰기 권한이 있다

**후속 상태** — 아래는 최초 검토 당시의 발견이다. 개발본에서 역할 검사를 수정하고 격리 환경에서 B4를 재검증했다. [역할별 결과와 운영 확인 범위](SECURITY-CHECKLIST.md#b4-재점검--2026-12-06)

Frontend의 `ResolveOwnerAsync`는 조직 멤버십을 확인한 뒤 역할을 검사하지 않고 조직 소유자 ID를 반환한다. 앱 설정, 시크릿, 앱 역할을 변경하는 경로가 이 결과를 공유한다. Backend의 소유자 대조에는 실제 작업자의 조직 역할이 전달되지 않는다. 따라서 일반 멤버도 조직 앱의 로그인 반환 주소를 변경하거나 앱 역할을 부여할 수 있다. 해당 역할을 인가에 사용하는 연결 서비스라면 그 서비스의 권한에도 영향을 준다. 개인 소유 앱과 비회원의 권한은 별개다. [소유자 판정](OAuth2.Frontend/Controllers/OwnedApplicationsControllerBase.cs) · [멤버십 조회](OAuth2.Backend/Repositories/MySqlOrganizations.cs) · [앱 역할 변경](OAuth2.Frontend/Controllers/ApplicationRolesController.cs)

**완료 기준** — 조회·관리 권한표를 명시하고 변경 시 실제 작업자와 현재 역할을 서버에서 검증한다. 개인 소유자, 조직 owner/admin/member, 비회원, 권한이 방금 회수된 사용자를 포함한 테스트로 리디렉션·시크릿·역할·삭제 각각의 허용과 거절을 확인한다.

### 2. 높음 · 내부 API와 Redis가 클러스터 네트워크를 신뢰한다

운영 Ingress는 Frontend로 연결되고 Backend는 ClusterIP다. Backend 관리 API는 Frontend가 보내는 계정·소유자 식별자를 신뢰하며 호출 서비스 인증이 없다. 실제 Frontend→Backend 주소는 HTTP이고 두 서비스가 있는 `default` 네임스페이스의 표준 NetworkPolicy는 0개다. 다른 워크로드에서 Backend까지 도달할 수 있다면 BFF의 세션 검사를 거치지 않고 관리 작업을 수행할 위험이 있다. ClusterIP는 클러스터 내부 호출자를 구분하지 않는다. [Backend 시작 설정](OAuth2.Backend/Program.cs) · [소유자 입력을 받는 관리 API](OAuth2.Backend/Controllers/ApplicationSecretsController.cs) · [Kubernetes NetworkPolicy](https://kubernetes.io/docs/concepts/services-networking/network-policies/)

Redis는 인증 상태 자체를 담는다. BFF는 장치에 기억한 계정의 재로그인 토큰을 다시 사용하기 위해 Redis 레코드에 원문으로 직렬화한다. Backend의 기억 토큰 조회 키는 해시지만 BFF 저장값을 읽을 수 있는 주체에는 그 보호가 적용되지 않는다. 배포된 두 앱의 Redis 연결 설정에 인증 정보 참조와 명시적 TLS가 없었고, Redis StatefulSet에도 ACL·비밀번호 실행 인자 또는 설정·Secret 볼륨이 확인되지 않았다. 실제 ACL과 인프라 차원의 암호화는 미확인이다. [BFF 세션 저장](OAuth2.Frontend/Services/RedisSessionsRepository.cs) · [Backend 기억 토큰 저장](OAuth2.Backend/Repositories/RedisRememberedSessions.cs)

**완료 기준** — BFF만 Backend를 호출하도록 서비스 신원을 인증하고 필요한 트래픽만 허용하는 네트워크 정책을 적용한다. MySQL·Redis도 소비자별로 접근을 제한한다. Redis는 서비스별 ACL·전송 암호화와 별도 키로 보호한 기억 토큰 또는 동등한 설계를 적용한다. 배포 전 필요한 기존 소비자와 상태 점검 경로를 확인하고, 격리 환경에서 승인된 호출과 나머지 호출의 정책 결과를 모두 검증한다.

### 3. 높음 · 운영 Backend가 MySQL root를 사용한다

실제 Deployment에 `MySqlOptions__User=root`가 설정돼 있고 비밀번호는 관리자용 Kubernetes Secret을 참조한다. 같은 Deployment에서 시작 시 마이그레이션은 꺼져 있다. Backend 자격 증명이 유출됐을 때 피해 범위가 인증 데이터베이스와 일상 작업으로 제한된다는 근거가 없다. 실제 권한 범위는 계정의 host별 GRANT를 확인해야 한다. [DB 연결 구성](OAuth2.Backend/Options/MySqlOptions.cs) · [마이그레이션 시작 경로](OAuth2.Backend/Program.cs)

**완료 기준** — 운영용 계정과 마이그레이션 계정을 분리한다. 운영용 계정으로 가입·로그인·토큰 교환·앱 관리를 검증하고 관리 권한과 다른 스키마 접근이 없음을 권한표로 확인한다. 기존 root 자격 증명 교체 시에는 해당 Secret을 공유하는 서비스도 확인한다.

### 4. 높음 · 비밀번호 로그인과 메일 발송에 남용 방어가 부족하다

로그인·가입·메일 재발송 경로와 서버 시작 설정에서 계정별 지연, 시도 제한, 메일 재발송 대기 시간이 확인되지 않았다. 운영 Ingress에도 이 사이트 전용 제한 annotation이 없다. 재발송은 미인증 계정의 이전 인증 코드를 교체하고 실제 메일을 보내므로 반복 요청은 비용 증가와 정상 가입 방해로 이어질 수 있다. 공개 계정 존재 확인 기능도 있고, 로그인과 주요 관리 작업에 추가 인증 수단이 없다. 외부 WAF에 적용된 정책은 별도 확인 대상이다. [로그인 처리](OAuth2.Backend/Controllers/AuthorizationCodesController.cs) · [재발송](OAuth2.Backend/Controllers/EmailVerificationDeliveriesController.cs) · [인증 코드 교체](OAuth2.Backend/Repositories/MySqlAccounts.cs) · [OWASP Authentication](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html)

**완료 기준** — 계정·요청 출처별 제한과 메일 수신자별 대기 시간·총량 제한을 여러 replica에서 공유한다. 차단과 정상 복구를 격리 테스트하고 실패율·발송량 경보를 확인한다. 운영자 및 앱 시크릿·리디렉션·조직 소유권 변경에는 패스키 등 추가 인증이나 최근 재인증을 요구한다.

### 5. 높음 · 공개 인증 서비스의 Ingress 컨트롤러가 지원 종료 상태다

운영 Ingress의 클래스는 `nginx`, 컨트롤러 식별자는 `k8s.io/ingress-nginx`, 실제 이미지 버전은 커뮤니티 `ingress-nginx/controller:v1.15.1`이었다. Kubernetes 프로젝트는 2026년 3월 이 컨트롤러의 유지보수와 보안 패치 제공을 종료했다. 인증 서비스 앞단에서 새 보안 문제가 발견돼도 upstream 패치를 받을 수 없다. [Kubernetes 지원 종료 공지](https://kubernetes.io/blog/2025/11/11/ingress-nginx-retirement/)

**완료 기준** — 유지보수되는 컨트롤러를 별도 클래스에 준비하고 테스트 호스트에서 TLS, 원래 호스트·스킴 전달, 쿠키, OAuth 콜백, 요청 제한과 로그 마스킹을 검증한다. 같은 컨트롤러를 공유하는 다른 서비스의 전환 순서와 복구 경로도 정한다.

## 추가 발견

| 우선도 | 근거와 영향 | 조치 및 재점검 기준 |
|---|---|---|
| 중간 · 비밀번호 해시 비용 | 가입 시 무작위 32바이트 salt와 PBKDF2-HMAC-SHA256 해시만 저장하고 고정 시간 비교를 한다. 기본 100,000회이며 옵션 바인딩과 로그인 성공 시 재해시가 없다. DB 사본 유출 시 약한 비밀번호를 추측하는 비용이 현행 권고보다 낮다. [저장·로그인](OAuth2.Backend/Repositories/MySqlAccounts.cs) · [해시](OAuth2.Backend/Services/PasswordHasher.cs) · [기본값](OAuth2.Backend/Options/PasswordHasherOptions.cs) | 운영 CPU 한도에서 로그인 지연을 측정한 뒤 PBKDF2를 유지한다면 SHA256 600,000회 이상을 기준으로 조정한다. 기존 계정은 정상 로그인 시 새 비용으로 갱신하고 해시 원문 없이 버전·비용별 건수로 전환을 확인한다. [OWASP Password Storage](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) |
| 중간 · 개인정보 제공 동의 | 후보에서 명시적 `claims`에 제공할 개인정보를 앱 등록 시 허용한 scope 집합으로 결정한다. 로그인 화면에는 앱 이름과 오프라인 접근 동의가 보이지만 요청된 개별 개인정보를 보여주는 절차가 없다. 앱의 제공 가능 범위와 사용자가 이번에 승인한 항목이 달라질 수 있다. [발급](OAuth2.Backend/Services/OidcTokenIssuer.cs) · [로그인 화면](OAuth2.Web/src/views/Login.vue) | 요청 scope와 명시적 claims를 합쳐 제공 목적지와 항목을 표시하거나 사전 승인 정책을 명시한다. 추가 항목 동의, 거절, 조용한 로그인, ID Token·UserInfo 결과를 함께 검증한다. 명시적 claims 요청은 OIDC가 허용하는 기능이다. [OIDC Core 동의](https://openid.net/specs/openid-connect-core-1_0.html#Consent) |
| 중간 · 로그아웃 후 기억된 계정 | 일반 로그아웃은 활성 계정과 그 만료 시각을 지우고 장치의 기억 토큰은 유지한다. 계정 제거에는 별도의 폐기 경로가 있다. 공용 장치에서는 사용자가 로그아웃으로 기대하는 보호와 다를 수 있다. [세션 처리](OAuth2.Frontend/Controllers/SessionsController.cs) · [Redis 갱신](OAuth2.Frontend/Services/RedisSessionsRepository.cs) | 공용 장치에서 기억 여부를 선택하게 하고 장치에서 완전히 로그아웃하는 동작을 명확하게 제공한다. 세션 종료·장치 제거·전 장치 폐기를 구분해 검증한다. |
| 중간 · 서명 키 교체 | 비개발 환경은 RSA 개인 키 파일을 요구하고 2048비트 미만을 거부한다. 키셋과 검증기는 현재 키 하나만 사용한다. 정상 교체 중에도 기존 토큰이나 JWKS 캐시를 가진 클라이언트의 인증이 실패할 수 있다. [키 관리](OAuth2.Backend/Services/OidcSigningKey.cs) | 차기 공개 키 사전 게시, 활성 서명 키 전환, 기존 토큰 만료 후 구 키 제거를 검증한다. 키 유출 시의 긴급 폐기 절차도 별도로 연습한다. |
| 중간 · 인가 코드 수명과 재사용 | Redis 레코드 생성과 5분 TTL 설정이 별도 명령이다. 중간 장애 시 만료 없는 레코드가 남을 수 있다. 후보는 외부 코드 재사용 시 원래 access token을 UserInfo에서 폐기하지만 해당 교환에서 발급한 refresh token 계열과의 연결은 보이지 않는다. [코드 저장](OAuth2.Backend/Repositories/RedisAuthorizationCodes.cs) · [코드 교환](OAuth2.Backend/Controllers/OidcController.cs) | 생성과 TTL을 원자적으로 적용한다. 동시 교환·저장 중단·재사용에 대한 회귀 테스트에 access token과 refresh token 계열의 폐기 결과를 함께 넣는다. |
| 중간 · 인증 정보가 URL 로그에 남을 가능성 | 이메일 인증 링크와 인가 콜백은 일회용 값을 쿼리로 전달한다. Ingress ConfigMap에는 접근 로그 포맷 재정의가 없고 기본 포맷은 요청 줄을 기록한다. 운영 로그인 응답에 명시적인 Referrer-Policy도 없었다. 실제 로그 원문과 외부 수집기의 마스킹은 미확인이다. [메일 생성](OAuth2.Backend/Services/SESEmailVerify.cs) · [Ingress 기본 로그 형식](https://kubernetes.github.io/ingress-nginx/user-guide/nginx-configuration/log-format/) | 인증 경로에서 쿼리·Referer·본문·자격 증명 헤더를 기록하지 않도록 설정한다. 합성 표식으로 Ingress부터 보관소까지 마스킹을 검증하고 인증 페이지에 명시적 referrer 정책을 적용한다. |
| 중간 · 웹 패키지 보안 권고 | npm 잠금 파일의 `vue-i18n`은 11.4.16이다. 감사 결과는 high 3개·moderate 2개 **패키지**, 중복 제거한 권고는 2건이다. Vue 소스에서 `v-html`, `innerHTML`, 해당 HTML 이스케이프 옵션의 직접 사용은 찾지 못했다. 현재 화면에서 XSS가 발생한다는 증거는 없다. [잠금 파일](OAuth2.Web/package-lock.json) · [HTML 처리 권고](https://github.com/advisories/GHSA-9qc3-h48f-7h96) · [SSR 처리 권고](https://github.com/advisories/GHSA-786j-gfwp-vhm5) | 두 권고의 영향 범위를 벗어난 호환 버전으로 잠금 파일을 갱신한다. 전체 npm audit, 웹 빌드, 각 언어 로그인·오류 메시지 렌더링을 재검증한다. |

## 확인된 방어와 남은 운영 증거

- **계정과 토큰 저장** — 가입 비밀번호와 메일 확인 코드는 해시로 저장한다. 메일 코드는 난수·만료·사용 후 제거가 적용된다. 클라이언트 시크릿과 refresh token은 고엔트로피 난수의 해시를 보관한다. refresh token은 행 잠금과 트랜잭션으로 회전시키고 사용된 토큰이 다시 들어오면 같은 계열을 폐기한다. [클라이언트 시크릿](OAuth2.Backend/Repositories/MySqlApplicationSecrets.cs) · [refresh token](OAuth2.Backend/Repositories/MySqlRefreshTokens.cs)
- **OIDC** — 후보는 등록 리디렉션 일치, 공개 클라이언트 S256 PKCE, 교환 시 클라이언트·반환 주소 결합, 서명된 토큰의 유형·발급자·만료 검사를 구현한다. 인증된 confidential client는 PKCE 생략을 허용한다. 앞선 Basic OP 기록은 32 PASSED·3 REVIEW이며 이번 보안 검토에서는 기존 .NET 테스트를 재실행했다. 각 연결 서비스의 audience·nonce·역할 검증은 해당 서비스에서 점검한다. [인가 정책](OAuth2.Abstractions/OpenId/OidcAuthorizationPolicy.cs) · [JWT 검증](OAuth2.Abstractions/OpenId/OidcJwt.cs) · [OAuth 보안 권고](https://www.rfc-editor.org/rfc/rfc9700.html)
- **브라우저와 입력** — 세션 쿠키는 `__Host-`, Secure, HttpOnly, SameSite=Lax이며 주요 관리 요청은 사용자 정의 헤더를 요구한다. 운영 로그인 응답에서 HSTS, `frame-ancestors 'none'`, `X-Frame-Options: DENY`를 확인했다. CSP의 스크립트 출처 제한은 없다. 이미지 업로드는 허용 포맷·바이트·픽셀 수를 검사하고 WebP로 재인코딩한다. [쿠키](OAuth2.Frontend/Services/SessionCookieOptionsFactory.cs) · [브라우저 요청](OAuth2.Frontend/Services/BrowserActionRequest.cs) · [이미지 처리](OAuth2.Backend/Services/ProfileImageProcessor.cs)
- **운영에서 채울 증거** — Secret 열람 RBAC, 이미지 OS·네이티브 라이브러리 보안 권고, DB·Redis 백업의 암호화·복원 시간, 서명 키 복구, 이상 로그인·시크릿 발급·조직 역할 변경 경보, 전체 장치의 인증 폐기 시간을 점검표에 남긴다. 이 항목들은 이번 검토에서 통과로 판정하지 않았다.

## 다음 점검의 기준선

아래 번호는 [반복 점검표](SECURITY-CHECKLIST.md)와 대응한다. 부분 충족은 일부 통제가 확인됐으나 나머지 통제 또는 운영 증거가 필요하다는 뜻이다.

| 점검 범위 | 미충족 | 부분 충족 | 미확인 |
|---|---|---|---|
| 계정·복구 | A2 해시 갱신, A5 추가 인증 | A1 해시 저장 구현 확인·구형 데이터 미확인, A3 앱 제한 부재·외부 정책 미확인, A4 이메일 검증 구현 확인·복구 미검증 | — |
| 세션·권한 | B4 조직 앱 쓰기 권한 | B1 쿠키·세션 교체, B2 로그아웃과 장치 폐기, B3 주요 쓰기 경로의 요청 헤더, B5 프로필 claim 허용 목록 | — |
| OIDC | C4 사용자에게 제공 항목 표시, C5 서명 키 교체 시 키 중첩 | C1 후보 클라이언트 흐름, C2 발급 측 확인·연결 서비스 미검증, C3 코드와 refresh token 수명·폐기 | — |
| 운영·대응 | D1 내부 호출자 제한, D2 DB 최소 권한, D6 Ingress 지원 종료·웹 패키지 권고 | D3 저장 형태 확인·백업 통제 미확인, D4 공개 헤더·이미지 처리, D5 로그 설정 확인·수집기와 경보 미검증 | D7 복원·사고 대응 훈련 |
