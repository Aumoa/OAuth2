namespace OAuth2.Frontend.Tests.Services;

public sealed class RedisFactAttribute : FactAttribute
{
    public RedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OAUTH2_TEST_REDIS")))
        {
            Skip = "Set OAUTH2_TEST_REDIS to a disposable Redis instance.";
        }
    }
}
