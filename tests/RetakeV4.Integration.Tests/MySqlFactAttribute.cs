namespace RetakeV4.Integration.Tests;

// Skipped, and reported as such, without RETAKEV4_MYSQL_TEST (connection string of a disposable MySQL database).
public sealed class MySqlFactAttribute : FactAttribute
{
    public MySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RETAKEV4_MYSQL_TEST")))
        {
            Skip = "RETAKEV4_MYSQL_TEST is not set";
        }
    }
}
