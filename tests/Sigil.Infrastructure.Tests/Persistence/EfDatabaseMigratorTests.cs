using Npgsql;
using Sigil.Application.Models.Auth;
using Sigil.Infrastructure.Persistence;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

[Collection(DbCollection)]
public class EfDatabaseMigratorTests(TestDatabaseFixture fixture)
{
    [Fact]
    public async Task CheckConnection_ExistingDatabase_IsConnected()
        => (await CheckAsync(_ => { })).Should().Be(DbConnectionStatus.Connected);

    [Fact]
    public async Task CheckConnection_MissingDatabase_IsNotReportedAsAFailedConnection()
        => (await CheckAsync(b => b.Database = "sigil_does_not_exist")).Should().Be(DbConnectionStatus.DatabaseNotFound);

    [Fact]
    public async Task CheckConnection_WrongPassword_Fails()
        => (await CheckAsync(b => b.Password = "wrong")).Should().Be(DbConnectionStatus.ConnectionFailed);

    private async Task<DbConnectionStatus> CheckAsync(Action<NpgsqlConnectionStringBuilder> change)
    {
        var builder = new NpgsqlConnectionStringBuilder(fixture.ConnectionString);
        change(builder);
        await using var context = TestHelper.CreateContext(builder.ConnectionString);

        return await new EfDatabaseMigrator(context, Substitute.For<IServiceProvider>()).CheckConnectionAsync();
    }
}
