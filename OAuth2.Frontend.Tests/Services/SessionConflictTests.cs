using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using OAuth2.Controllers;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Options;
using OAuth2.Services;
using Factory = Microsoft.Extensions.Options.Options;

namespace OAuth2.Frontend.Tests.Services;

public sealed class SessionConflictTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignInConflict_Returns409AndRevokesUnusedGrantWithoutOverwritingCookie(bool callback)
    {
        var grant = new GrantedUserInfo
        {
            Scope = InternalOidcAuthorization.Scope,
            Claims = new() { ["sub"] = JsonSerializer.SerializeToElement("alice") },
            RememberedSession = new()
            {
                Token = "unused-new-token",
                AuthenticatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(14)
            }
        };
        var revoked = new List<string>();
        var sessions = DispatchProxy.Create<ISessionsRepository, StubProxy>();
        ((StubProxy)(object)sessions).Handler = (method, args) =>
            ValueTask.FromException<CreatedSession>(new SessionChangedException());
        var backend = DispatchProxy.Create<IBackendClient, StubProxy>();
        ((StubProxy)(object)backend).Handler = (method, args) => method.Name switch
        {
            nameof(IBackendClient.CreateAuthorizationCodeAsync) => Task.FromResult(new BackendResponse<LoginResponse>(
                HttpStatusCode.OK, new LoginResponse { State = LoginStates.Authenticated, SessionGrant = grant }, null, null)),
            nameof(IBackendClient.ExchangeAuthorizationCodeAsync) => Task.FromResult(new BackendResponse<GrantedUserInfo>(
                HttpStatusCode.OK, grant, null, null)),
            nameof(IBackendClient.RevokeRememberedSessionAsync) => Revoke((string)args![0]!),
            _ => throw new NotSupportedException(method.Name)
        };
        Task<BackendResponse> Revoke(string token)
        {
            revoked.Add(token);
            return Task.FromResult(new BackendResponse(HttpStatusCode.NoContent, null, null));
        }

        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = $"__Host-oauth2_session=old-session; {OidcFlowCookies.VerifierName}={Pkce.CreateCodeVerifier()}; {OidcFlowCookies.StateName}=state";
        context.Request.Headers["X-OAuth2-Action"] = "1";
        var signIn = new BrowserSessionSignIn(sessions, backend, Factory.Create(new SessionOptions()),
            NullLogger<BrowserSessionSignIn>.Instance);
        IActionResult result;
        if (callback)
        {
            var controller = new OidcCallbackController(backend, Factory.Create(new OAuthOptions { ClientId = "oauth2", BackendUrl = "https://localhost" }), signIn)
            {
                ControllerContext = new() { HttpContext = context }
            };
            result = await controller.CallbackAsync("code", "state");
        }
        else
        {
            var controller = new AuthorizationCodesController(backend, signIn)
            {
                ControllerContext = new() { HttpContext = context }
            };
            result = await controller.CreateAsync(new LoginForm { Id = "alice", Password = "legacy-password" }, default);
        }

        Assert.Equal(409, Assert.IsType<ConflictObjectResult>(result).StatusCode);
        Assert.Equal(["unused-new-token"], revoked);
        Assert.DoesNotContain(context.Response.Headers.SetCookie, cookie =>
            cookie!.StartsWith("__Host-oauth2_session=", StringComparison.Ordinal));
    }

    public class StubProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!, args);
    }
}
