using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using OAuth2.Controllers;
using OAuth2.Services;
using SessionOptions = OAuth2.Options.SessionOptions;

namespace OAuth2.Frontend.Tests.Services;

public sealed class OfflineAccessProxyTests
{
    [Theory]
    [InlineData(false, true, StatusCodes.Status401Unauthorized)]
    [InlineData(true, false, StatusCodes.Status403Forbidden)]
    [InlineData(true, true, StatusCodes.Status204NoContent)]
    public async Task RevocationTargetsOnlyAuthenticatedAccount(bool signedIn, bool validAction, int expected)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?accountId=other-user");
        var sessions = DispatchProxy.Create<ISessionsRepository, StubProxy>();
        if (signedIn)
        {
            context.Request.Headers.Cookie = "__Host-oauth2_session=active";
            ((StubProxy)(object)sessions).Handler = (method, args) =>
            {
                Assert.Equal(nameof(ISessionsRepository.GetAsync), method.Name);
                Assert.Equal("active", args![0]);
                return ValueTask.FromResult<SessionRecord?>(new SessionRecord
                {
                    GrantedScope = "profile",
                    SessionScope = "profile",
                    Claims = new() { ["preferred_username"] = JsonSerializer.SerializeToElement("alice") }
                });
            };
        }

        if (validAction)
        {
            context.Request.Headers["X-OAuth2-Action"] = "1";
        }

        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://backend.test") };
        var controller = new OfflineAccessController(sessions, new HttpBackendClient(http),
            Microsoft.Extensions.Options.Options.Create(new SessionOptions()))
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var result = await controller.RevokeAsync("app:client", default);
        Assert.Equal(expected, Assert.IsAssignableFrom<StatusCodeResult>(result).StatusCode);
        if (expected == StatusCodes.Status204NoContent)
        {
            var uri = Assert.IsType<Uri>(handler.RequestUri);
            Assert.Equal("/api/v1/offline-access", uri.AbsolutePath);
            var query = QueryHelpers.ParseQuery(uri.Query);
            Assert.Equal("alice", query["accountId"].ToString());
            Assert.Equal("app:client", query["clientId"].ToString());
        }
        else
        {
            Assert.Null(handler.RequestUri);
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Delete, request.Method);
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}
