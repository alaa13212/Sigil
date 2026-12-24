using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Sigil.Infrastructure.Tests.Fixtures;

namespace Sigil.Infrastructure.Tests.Persistence;

/// <summary>Moves a database of the version before, which shares users and releases between projects, to the current one.</summary>
[Collection(DbCollection)]
public class ScopeEventUsersMigrationTests(TestDatabaseFixture fixture)
{
    private const string Before = "20261224002452_AddIdentityProviders";

    [Fact]
    public async Task Up_GivesEveryProjectItsOwnUsersWithoutTheDetailsOfAnother()
    {
        var database = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = $"migration_{Guid.NewGuid():N}" };
        await using (var admin = TestHelper.CreateContext(fixture.ConnectionString))
            await admin.Database.ExecuteSqlRawAsync($"CREATE DATABASE {database.Database}");

        await using var ctx = TestHelper.CreateContext(database.ConnectionString);
        var migrator = ctx.GetService<IMigrator>();
        await migrator.MigrateAsync(Before);
        // Without the checks of foreign keys, so that the events need no issue
        await ctx.Database.ExecuteSqlRawAsync(
            """
            SET session_replication_role = replica;
            INSERT INTO "Projects" ("Id", "Name", "Platform", "ApiKey") VALUES (1, 'One', 0, 'key1'), (2, 'Two', 0, 'key2');
            INSERT INTO "EventUsers" ("UniqueIdentifier", "Identifier", "Email", "Username", "IpAddress", "Data") VALUES
                ('own', '7', 'own@example.com', 'own', '10.0.0.1', jsonb_build_object('plan', 'free')),
                ('shared-id', '8', 'shared@example.com', 'shared', '10.0.0.2', jsonb_build_object('plan', 'paid')),
                ('shared-email', '', 'mail@example.com', 'mail', '10.0.0.3', NULL),
                ('unused', '9', 'unused@example.com', NULL, NULL, NULL);
            INSERT INTO "Events" ("EventId", "Timestamp", "ReceivedAt", "Level", "Platform", "IssueId", "ProjectId", "UserId", "RawCompressedJson")
            SELECT md5(random()::text), now(), now(), 0, 0, 1, project, person, ''::bytea
            FROM (VALUES (1, 'own'), (1, 'own'), (1, 'shared-id'), (2, 'shared-id'), (1, 'shared-email'), (2, 'shared-email'), (2, NULL)) AS e(project, person);
            SET session_replication_role = DEFAULT;
            """);

        await migrator.MigrateAsync();

        var users = await ctx.EventUsers.AsNoTracking().OrderBy(u => u.UniqueIdentifier).ThenBy(u => u.ProjectId).ToListAsync();
        users.Select(u => (u.ProjectId, u.UniqueIdentifier, u.Identifier, u.Email, u.Username, u.IpAddress)).Should().Equal(
            (1, "own", "7", "own@example.com", "own", "10.0.0.1"),
            (1, "shared-email", "", "mail@example.com", null, null),
            (2, "shared-email", "", "mail@example.com", null, null),
            (1, "shared-id", "8", null, null, null),
            (2, "shared-id", "8", null, null, null));
        users[0].Data.Should().ContainKey("plan");
        users.Skip(1).Should().OnlyContain(u => u.Data == null);
        (await ctx.Events.CountAsync(e => e.User != null)).Should().Be(6);

        // Back again, each user is one row
        await migrator.MigrateAsync(Before);
        (await ctx.Database.SqlQueryRaw<string>("SELECT \"UniqueIdentifier\" AS \"Value\" FROM \"EventUsers\"").ToListAsync())
            .Should().BeEquivalentTo("own", "shared-id", "shared-email");
    }
}
