using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using OAuth2.DataTransfer;
using OAuth2.Mcp;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Frontend.Tests.Services;

public sealed class McpProfileTests
{
    [Fact]
    public async Task StreamableHttpUsesAuthenticatedAccountAndEnforcesToolScopes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var cancellation = timeout.Token;
        var profiles = new Dictionary<string, AccountProfile>
        {
            ["alice"] = new() { FullName = "Alice", Claims = [], UpdatedAt = 1 },
            ["bob"] = new() { FullName = "Bob", Nickname = "B", Claims = [], UpdatedAt = 1 }
        };
        var backend = DispatchProxy.Create<IBackendClient, StubProxy>();
        ((StubProxy)(object)backend).Handler = (method, args) => method.Name switch
        {
            nameof(IBackendClient.ResolveMcpProfileIdentityAsync) => Task.FromResult(
                args![0] switch
                {
                    "alice" => CreateIdentity("alice", string.Join(' ', McpAuthorization.ToolScopes)),
                    "bob" => CreateIdentity("bob", McpAuthorization.ProfileRead),
                    _ => new BackendResponse<McpProfileIdentity>(HttpStatusCode.Unauthorized, null, null, null)
                }),
            nameof(IBackendClient.GetAccountProfileAsync) => Task.FromResult(
                new BackendResponse<AccountProfile>(HttpStatusCode.OK, profiles[(string)args![0]!], null, null)),
            nameof(IBackendClient.PatchMcpProfileAsync) => PatchProfile((string)args![0]!, (PatchAccountProfileForm)args[1]!),
            _ => throw new InvalidOperationException(method.Name)
        };

        var options = new OidcProviderOptions { Issuer = "http://127.0.0.1", McpClientId = "test-mcp" };
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));
        builder.Services.AddSingleton(backend);
        builder.Services.AddSsoMcp();
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseSsoMcpOriginValidation(options);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseSsoMcpScopeChallenge(options);
        app.MapSsoMcp(options);
        await app.StartAsync(cancellation);

        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var missing = await http.PostAsync("/mcp", null, cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Contains(McpAuthorization.MetadataPath, missing.Headers.WwwAuthenticate.ToString());
        using var metadata = await http.GetAsync(McpAuthorization.MetadataPath, cancellation);
        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        using var originRequest = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        originRequest.Headers.Add("Origin", "https://other.example.test");
        using var originResponse = await http.SendAsync(originRequest, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, originResponse.StatusCode);

        await using var alice = await ConnectAsync("alice");
        await using var bob = await ConnectAsync("bob");
        var tools = await alice.ListToolsAsync(cancellationToken: cancellation);
        var read = Assert.Single(tools, tool => tool.Name == "get_my_profile");
        var write = Assert.Single(tools, tool => tool.Name == "update_my_profile");
        Assert.Empty(read.JsonSchema.GetProperty("properties").EnumerateObject());
        Assert.Equal(["claims", "fullName", "nickname"], write.JsonSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name).Order().ToArray());
        Assert.Equal(36, tools.Count);
        Assert.All(tools, tool => Assert.False(tool.JsonSchema.GetProperty("properties").TryGetProperty("actorAccountId", out _)));

        var initial = await alice.CallToolAsync("get_my_profile", cancellationToken: cancellation);
        Assert.Contains("Alice", JsonSerializer.Serialize(initial.Content));
        var change = await alice.CallToolAsync("update_my_profile",
            new Dictionary<string, object?> { ["nickname"] = "A" }, cancellationToken: cancellation);
        Assert.NotEqual(true, change.IsError);
        Assert.Equal("A", profiles["alice"].Nickname);

        var bobProfile = await bob.CallToolAsync("get_my_profile", cancellationToken: cancellation);
        Assert.Contains("Bob", JsonSerializer.Serialize(bobProfile.Content));
        var rejected = await Record.ExceptionAsync(() => bob.CallToolAsync("update_my_profile",
            new Dictionary<string, object?> { ["nickname"] = "change" }, cancellationToken: cancellation).AsTask());
        Assert.True(rejected is HttpRequestException or ModelContextProtocol.McpProtocolException, rejected?.ToString());
        using var insufficient = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        insufficient.Headers.Add("Authorization", "Bearer bob");
        insufficient.Headers.Add("Mcp-Method", "tools/call");
        insufficient.Headers.Add("Mcp-Name", "update_my_profile");
        using var insufficientResponse = await http.SendAsync(insufficient, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, insufficientResponse.StatusCode);
        Assert.Contains(McpAuthorization.ProfileWrite, insufficientResponse.Headers.WwwAuthenticate.ToString());
        Assert.Equal("B", profiles["bob"].Nickname);

        using var deniedManagement = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        deniedManagement.Headers.Add("Authorization", "Bearer bob");
        deniedManagement.Headers.Add("Mcp-Method", "tools/call");
        deniedManagement.Headers.Add("Mcp-Name", "create_application_secret");
        using var managementResponse = await http.SendAsync(deniedManagement, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managementResponse.StatusCode);
        Assert.Contains(McpAuthorization.SecretsWrite, managementResponse.Headers.WwwAuthenticate.ToString());

        static BackendResponse<McpProfileIdentity> CreateIdentity(string id, string scopes) =>
            new(HttpStatusCode.OK, new(id, $"openid {scopes}"), null, null);

        Task<BackendResponse<AccountProfile>> PatchProfile(string id, PatchAccountProfileForm form)
        {
            var current = profiles[id];
            var profile = current with
            {
                Nickname = form.Nickname ?? current.Nickname,
                FullName = form.FullName ?? current.FullName,
                Claims = form.Claims ?? current.Claims
            };
            profiles[id] = profile;
            return Task.FromResult(new BackendResponse<AccountProfile>(HttpStatusCode.OK, profile, null, null));
        }

        async Task<McpClient> ConnectAsync(string token) =>
            await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" }
            }), cancellationToken: cancellation);
    }
}
