# OpenID Connect provider

This service acts as an OpenID Provider for applications registered in the
application management screen. Public clients use Authorization Code with
PKCE (`S256`). Web applications with a client secret are confidential clients
and may use Authorization Code without PKCE. PKCE is recommended for both.

## Public endpoints

- `/.well-known/openid-configuration`
- `/.well-known/oauth-authorization-server`
- `/authorize`
- `/token`
- `/userinfo`
- `/jwks`

The discovery document is the source of truth for endpoint URLs and supported
capabilities.

## Configuration

Configure the same canonical public issuer in both `OAuth2.Frontend` and
`OAuth2.Backend`:

```json
{
  "OpenId": {
    "Issuer": "https://sso.example.com"
  }
}
```

The issuer must be an HTTPS origin without a path, query, or fragment. HTTP is
accepted only for loopback development origins.

The backend also requires an RSA private key in non-Development environments:

```json
{
  "OpenId": {
    "Issuer": "https://sso.example.com",
    "AccessTokenLifetimeMinutes": 30,
    "SigningKeyPath": "/run/secrets/oidc-signing-key.pem"
  }
}
```

The PEM key must contain an RSA private key of at least 2048 bits. Development
uses an ephemeral key when `SigningKeyPath` is omitted; tokens then become
invalid whenever the backend restarts.

The public reverse proxy must route the endpoints above to `OAuth2.Frontend`.
The frontend forwards private validation, token issuance, user-info, and JWKS
requests to `OAuth2.Backend`.

## Client setup

1. Create an application and use the generated ID returned by the server as `client_id`.
2. Register the client's exact callback URL as a redirect URI.
3. Keep `openid` enabled and select any additional claim scopes.
4. Configure Authorization Code flow with PKCE `S256`. For a confidential web
   client, configure `client_secret_basic` or `client_secret_post` as well.
5. Set the authority/issuer to the configured `OpenId:Issuer`.

Redirect URI rules depend on the immutable application type:

- Web: exact HTTPS redirects; exact HTTP loopback redirects are accepted for
  local development.
- Android and iOS: exact claimed HTTPS redirects or reverse-domain private URI
  schemes such as `com.example.app:/oauth/callback`.
- macOS: the Android/iOS options plus dynamic loopback redirects. Register a
  port-free base such as `http://127.0.0.1/oauth/callback`; an authorization
  request may use any ephemeral port while retaining the exact IP, path, and
  query. The token request must repeat that actual redirect URI exactly.

Prefer `127.0.0.1` and `[::1]` over `localhost` for macOS loopback redirects.

Send `client_id`, `redirect_uri`, `response_type=code`, a scope containing
`openid`, and client-generated `state` to `/authorize` by GET or form POST.
When using PKCE, send `code_challenge` and `code_challenge_method=S256`.
Exchange the returned code at `/token` with the same client and redirect URI,
and include the matching `code_verifier` for a PKCE-bound code. Confidential
clients that omit PKCE should send a fresh `nonce` and verify it in the ID token.
To request a refresh token, enable `offline_access` on the application and send
`scope=openid offline_access` with `prompt=consent`.

`prompt=none` uses the active login and a prior authorization of the same
client and scopes. It returns `login_required` or `consent_required` when the
session or authorization is missing.
`prompt=login` and an elapsed `max_age` require fresh authentication.
Unsigned Request Objects passed by value use the same authorization checks as
query parameters. Discovery indicates that the `request` parameter is supported.
Profile scopes grant claims through UserInfo. Use the `claims` parameter to
request specific ID token claims within the application's allowed scopes.
The ID token's `acr` describes the password authentication behind the session.

## MCP profile management

Set `OpenId__McpClientId` on both Frontend and Backend to the ID of a
registered MCP client. Use a dedicated application with its registered HTTPS
or loopback HTTP callback. Configure the MCP client to connect over Streamable
HTTP to `<issuer>/mcp` using its registered client ID. The Frontend serves
protected resource metadata at `/.well-known/oauth-protected-resource/mcp`.
Route both paths to the Frontend through the public proxy.

The client sends the exact `<issuer>/mcp` URL as `resource` at both authorization
and code exchange. Use Authorization Code with PKCE S256 and request `openid`
with `mcp:profile:read` for `get_my_profile` or `mcp:profile:write` for
`update_my_profile`. The user approves the requested access on the login
screen. `update_my_profile` accepts a `nickname` string. An empty string
clears the nickname.

## Application identifiers

Existing applications retain their OAuth client IDs. New registrations accept an
application ID (up to 128 characters) unique within the owner. The server issues
`p:{encoded-account-sub}:{application-id}` for personal applications and
`o:{encoded-organization-sub}:{application-id}` for organization applications.
The subject is encoded as unpadded base64url of its UTF-8 bytes. Always copy the
returned client ID for OAuth requests; the input application ID alone is not the
OAuth client ID. Generated client IDs and all database references support 320 characters.

Organizations receive an immutable random subject independent of their reusable
URL ID. Deleting and recreating an organization with the same URL ID issues a new
subject and a distinct application owner key. Migration 23 backfills subjects and
moves existing organization application ownership without changing client IDs.
Apply it with application writers stopped and deploy Backend and Frontend together.
The migration requires forward fixes rather than automatic rollback because issued
identifiers cannot safely be discarded. Deleting and recreating an application
within the same owner may reuse its generated client ID, as before.

To run the MySQL migration/repository integration test, point
`OAUTH2_TEST_MYSQL_PORT` at a disposable local MySQL 8 instance with an empty root
password, then run `dotnet test OAuth2.Backend.Tests`. The test creates and removes
its own database. Without this variable the integration test is skipped.
