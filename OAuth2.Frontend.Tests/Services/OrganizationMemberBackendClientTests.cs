using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using OAuth2.DataTransfer;
using OAuth2.Services;

namespace OAuth2.Frontend.Tests.Services;

public sealed class OrganizationMemberBackendClientTests
{
    [Theory]
    [InlineData("..")]
    [InlineData("legacy/member?accountId=other&name=percent%+")]
    public async Task MemberMutations_PreserveAccountIdInQuery(string memberAccountId)
    {
        using var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://backend.test") };
        var backend = new HttpBackendClient(http);

        await backend.UpdateOrganizationMemberAsync(
            "actor", "example", memberAccountId, new UpdateOrganizationMemberForm { Role = "admin" });
        await backend.DeleteOrganizationMemberAsync("actor", "example", memberAccountId);
        await backend.DeleteOrganizationGroupMemberAsync("actor", "example", "team", memberAccountId);

        Assert.Collection(
            handler.Requests,
            request => AssertMutation(request, HttpMethod.Put, "/api/v1/organizations/example/members"),
            request => AssertMutation(request, HttpMethod.Delete, "/api/v1/organizations/example/members"),
            request => AssertMutation(request, HttpMethod.Delete, "/api/v1/organizations/example/groups/team/members"));

        void AssertMutation((HttpMethod Method, Uri Uri) request, HttpMethod method, string path)
        {
            Assert.Equal(method, request.Method);
            Assert.Equal(path, request.Uri.AbsolutePath);
            var query = QueryHelpers.ParseQuery(request.Uri.Query);
            Assert.Equal("actor", Assert.Single(query["accountId"]));
            Assert.Equal(memberAccountId, Assert.Single(query["memberAccountId"]));
        }
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, Assert.IsType<Uri>(request.RequestUri)));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}
