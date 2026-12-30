using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace RevolutReplica.Identity.IntegrationTests;

internal static class IdentityTestDatabase
{
    private const string DatabaseName = "RevolutReplica.Identity.Tests";
    private static readonly string? ContainerPassword = Environment.GetEnvironmentVariable("IDENTITY_TEST_SQL_PASSWORD");
    private static string Server => string.IsNullOrEmpty(ContainerPassword) ? @"(localdb)\MSSQLLocalDB" : "127.0.0.1,1433";

    public static string ConnectionString
    {
        get
        {
            var connection = new SqlConnectionStringBuilder
            {
                DataSource = Server,
                InitialCatalog = DatabaseName,
                TrustServerCertificate = true
            };
            if (string.IsNullOrEmpty(ContainerPassword))
            {
                connection.IntegratedSecurity = true;
            }
            else
            {
                connection.UserID = "sa";
                connection.Password = ContainerPassword;
            }
            return connection.ConnectionString;
        }
    }

    public static void VerifyTarget(DbConnection connection)
    {
        Assert.Equal(DatabaseName, connection.Database);
        Assert.Equal(Server, connection.DataSource);
    }
}
