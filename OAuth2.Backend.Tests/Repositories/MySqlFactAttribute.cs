namespace OAuth2.Backend.Tests.Repositories;

// Point only at a disposable local MySQL with an empty root password.
public sealed class MySqlFactAttribute : FactAttribute
{
    public MySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OAUTH2_TEST_MYSQL_PORT")))
        {
            Skip = "Set OAUTH2_TEST_MYSQL_PORT to run against a disposable local MySQL instance.";
        }
    }
}
