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

public sealed class ApplicationManagementProxyTests
{
    [Theory]
    [InlineData(true, StatusCodes.Status403Forbidden)]
    [InlineData(false, StatusCodes.Status401Unauthorized)]
    public async Task RoleMemberChange_UsesSessionActorAndKeepsTargetSeparate(bool signedIn, int expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-OAuth2-Action"] = "1";
        context.Request.QueryString = new QueryString("?actorAccountId=untrusted&ownerId=untrusted");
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
                    Claims = new() { ["preferred_username"] = JsonSerializer.SerializeToElement("carol") }
                });
            };
        }
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://backend.test") };
        var controller = new ApplicationRolesController(sessions, new HttpBackendClient(http),
            Microsoft.Extensions.Options.Options.Create(new SessionOptions()))
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var result = await controller.DeleteMemberAsync("portal", "editor", "dan", "org", default);
        Assert.Equal(expected, Assert.IsAssignableFrom<StatusCodeResult>(result).StatusCode);
        if (signedIn)
        {
            var uri = Assert.IsType<Uri>(handler.RequestUri);
            Assert.Equal("/api/v1/application-roles/members", uri.AbsolutePath);
            var parameters = QueryHelpers.ParseQuery(uri.Query);
            Assert.Equal("portal", parameters["clientId"].ToString());
            Assert.Equal("editor", parameters["roleId"].ToString());
            Assert.Equal("dan", parameters["memberAccountId"].ToString());
            Assert.Equal("carol", parameters["actorAccountId"].ToString());
            Assert.Equal("org", parameters["organizationId"].ToString());
            Assert.False(parameters.ContainsKey("ownerId"));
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
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        }
    }
}
