namespace OAuth2.Backend.Tests.Repositories;

public sealed class OfflineAccessFactAttribute : FactAttribute
{
    public OfflineAccessFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OAUTH2_TEST_MYSQL_PORT"))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OAUTH2_TEST_REDIS")))
        {
            Skip = "Set OAUTH2_TEST_MYSQL_PORT and OAUTH2_TEST_REDIS to disposable local services.";
        }
    }
}
