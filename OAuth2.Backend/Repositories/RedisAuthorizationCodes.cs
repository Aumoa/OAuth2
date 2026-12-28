using System.Globalization;
using System.Security.Cryptography;
using OAuth2.Services;
using StackExchange.Redis;

namespace OAuth2.Repositories;

internal sealed class RedisAuthorizationCodes(
    RedisConnection connection,
    ILogger<RedisAuthorizationCodes> logger) : IAuthorizationCodes
{
    private const string KeyPrefix = "oauth2:authorization_code:";
    private const string RevokedAccessTokenPrefix = "oauth2:revoked_access_token:";

    private const string PopScript = """
        if redis.call('HGET', KEYS[1], 'client_id') ~= ARGV[1] then
            return nil
        end

        local values = redis.call('HMGET', KEYS[1], unpack(ARGV, 2))

        redis.call('DEL', KEYS[1])
        return values
        """;

    private const string RedeemScript = """
        local ttl = redis.call('PTTL', KEYS[1])
        if ttl <= 0 then
            return 0
        end

        if redis.call('HEXISTS', KEYS[1], 'redeemed') == 1 then
            redis.call('SET', KEYS[2], '1', 'PX', ttl)
            return 0
        end

        redis.call('HSET', KEYS[1], 'redeemed', '1')
        redis.call('PEXPIRE', KEYS[1], math.max(ttl, tonumber(ARGV[1])))
        return 1
        """;

    private static readonly RedisValue[] s_BodyFields =
    [
        "account_id", "client_id", "scope", "redirect_uri", "nonce", "code_challenge",
        "code_challenge_method", "auth_time", "create_remembered_session", "claims", "consent_version", "resource"
    ];

    public async ValueTask<string> PushAsync(
        AuthorizationCodeBody body,
        CancellationToken cancellationToken = default)
    {
        var code = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var key = KeyPrefix + code;
        HashEntry[] entries =
        [
            new("account_id", body.AccountId),
            new("client_id", body.ClientId),
            new("scope", body.Scope),
            new("redirect_uri", body.RedirectUri),
            new("nonce", body.Nonce ?? string.Empty),
            new("code_challenge", body.CodeChallenge ?? string.Empty),
            new("code_challenge_method", body.CodeChallengeMethod ?? string.Empty),
            new("auth_time", body.AuthTime.ToString(CultureInfo.InvariantCulture)),
            new("create_remembered_session", body.CreateRememberedSession ? "1" : "0"),
            new("claims", body.Claims ?? string.Empty),
            new("consent_version", body.ConsentVersion ?? string.Empty),
            new("resource", body.Resource ?? string.Empty)
        ];

        var database = connection.GetDatabase();
        await database.HashSetAsync(key, entries).WaitAsync(cancellationToken);
        await database.KeyExpireAsync(key, TimeSpan.FromMinutes(5)).WaitAsync(cancellationToken);
        return code;
    }

    public async ValueTask<AuthorizationCodeBody?> PopAsync(
        string code,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        var result = await connection.GetDatabase()
            .ScriptEvaluateAsync(PopScript, [KeyPrefix + code], [clientId, ..s_BodyFields])
            .WaitAsync(cancellationToken);
        if (result.IsNull)
        {
            return null;
        }

        return Parse(((RedisResult[])result!).Select(static value => (RedisValue)value).ToArray());
    }

    public async ValueTask<AuthorizationCodeBody?> ReadAsync(
        string code, CancellationToken cancellationToken)
    {
        var values = await connection.GetDatabase()
            .HashGetAsync(KeyPrefix + code, s_BodyFields)
            .WaitAsync(cancellationToken);
        return values[0].IsNull ? null : Parse(values);
    }

    public async ValueTask<bool> RedeemAsync(
        string code, string accessTokenId, TimeSpan retention, CancellationToken cancellationToken)
    {
        var result = await connection.GetDatabase()
            .ScriptEvaluateAsync(RedeemScript, [KeyPrefix + code, RevokedAccessTokenPrefix + accessTokenId],
                [(long)retention.TotalMilliseconds])
            .WaitAsync(cancellationToken);
        return (long)result == 1;
    }

    public async ValueTask RevokeAccessTokenAsync(
        string accessTokenId, TimeSpan retention, CancellationToken cancellationToken)
    {
        if (retention > TimeSpan.Zero)
        {
            await connection.GetDatabase()
                .StringSetAsync(RevokedAccessTokenPrefix + accessTokenId, "1", retention)
                .WaitAsync(cancellationToken);
        }
    }

    public async ValueTask<bool> IsAccessTokenRevokedAsync(string accessTokenId, CancellationToken cancellationToken)
    {
        return await connection.GetDatabase()
            .KeyExistsAsync(RevokedAccessTokenPrefix + accessTokenId)
            .WaitAsync(cancellationToken);
    }

    private AuthorizationCodeBody? Parse(RedisValue[] values)
    {
        var accountId = Read(values[0]);
        var clientId = Read(values[1]);
        var scope = Read(values[2]);
        var redirectUri = Read(values[3]);
        var nonce = Read(values[4]);
        var codeChallenge = Read(values[5]);
        var codeChallengeMethod = Read(values[6]);
        var authTimeValue = Read(values[7]);
        var createRememberedSessionValue = Read(values[8]);

        if (string.IsNullOrWhiteSpace(accountId)
            || string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(scope)
            || string.IsNullOrWhiteSpace(redirectUri)
            || !long.TryParse(authTimeValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var authTime))
        {
            logger.LogError("Authorization code record contained invalid data.");
            return null;
        }

        return new AuthorizationCodeBody(
            accountId,
            clientId,
            scope,
            redirectUri,
            EmptyToNull(nonce),
            EmptyToNull(codeChallenge),
            EmptyToNull(codeChallengeMethod),
            authTime,
            string.Equals(createRememberedSessionValue, "1", StringComparison.Ordinal),
            EmptyToNull(Read(values[9])),
            EmptyToNull(Read(values[10])),
            EmptyToNull(Read(values[11])));
    }

    private static string? Read(RedisValue value)
    {
        return value.IsNull ? null : value.ToString();
    }

    private static string? EmptyToNull(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static string Base64UrlEncode(byte[] value)
    {
        return Convert.ToBase64String(value)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
