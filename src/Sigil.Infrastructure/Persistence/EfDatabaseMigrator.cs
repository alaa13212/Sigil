using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Auth;

namespace Sigil.Infrastructure.Persistence;

internal class EfDatabaseMigrator(
    SigilDbContext dbContext,
    IServiceProvider serviceProvider
) : IDatabaseMigrator
{
    public async Task MigrateAsync()
    {
        await dbContext.Database.MigrateAsync();

        foreach (IAsyncStartupInitializer service in serviceProvider.GetServices<IAsyncStartupInitializer>()) 
            await service.InitializeAsync();
    }

    public async Task<DbConnectionStatus> CheckConnectionAsync()
    {
        try
        {
            await dbContext.Database.OpenConnectionAsync();
            await dbContext.Database.CloseConnectionAsync();
            return DbConnectionStatus.Connected;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            // The server answered and accepted the credentials; only the database is missing.
            return DbConnectionStatus.DatabaseNotFound;
        }
        catch
        {
            return DbConnectionStatus.ConnectionFailed;
        }
    }

    public async Task<IReadOnlyList<string>> GetPendingMigrationsAsync()
    {
        var pending = await dbContext.Database.GetPendingMigrationsAsync();
        return pending.ToList();
    }

    public async Task<IReadOnlyList<string>> GetAppliedMigrationsAsync()
    {
        var applied = await dbContext.Database.GetAppliedMigrationsAsync();
        return applied.ToList();
    }
}
