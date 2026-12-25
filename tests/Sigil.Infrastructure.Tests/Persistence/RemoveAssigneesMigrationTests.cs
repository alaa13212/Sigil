using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Sigil.Domain.Enums;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

/// <summary>Moves a database that still has assignees and comments to the current version.</summary>
[Collection(DbCollection)]
public class RemoveAssigneesMigrationTests(TestDatabaseFixture fixture)
{
    private const string Before = "20261224090703_AddTrustedIdentityProviders";

    [Fact]
    public async Task Up_DeletesAssignmentsAndCommentsAndKeepsTheRestOfTheHistory()
    {
        var database = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = $"migration_{Guid.NewGuid():N}" };
        await using (var admin = TestHelper.CreateContext(fixture.ConnectionString))
            await admin.Database.ExecuteSqlRawAsync($"CREATE DATABASE {database.Database}");

        await using var ctx = TestHelper.CreateContext(database.ConnectionString);
        var migrator = ctx.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);
        // One entry of every action there was, without the checks of foreign keys, so that they need no issue
        await ctx.Database.ExecuteSqlRawAsync(
            """
            SET session_replication_role = replica;
            INSERT INTO "IssueActivities" ("IssueId", "Action", "Timestamp") SELECT 1, action, now() FROM generate_series(0, 10) AS action;
            SET session_replication_role = DEFAULT;
            """);

        await migrator.MigrateAsync();

        (await ctx.IssueActivities.Select(a => a.Action).ToListAsync()).Should().BeEquivalentTo(Enum.GetValues<IssueActivityAction>());
    }
}
