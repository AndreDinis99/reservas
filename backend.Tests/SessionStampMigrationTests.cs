using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Reservas.Api.Data;

namespace Reservas.Api.Tests;

/// <summary>
/// Testes da migração "SessionStamp" sobre contas que já existiam (como as da base de dados do utilizador),
/// numa base de dados SQLite temporária.
/// </summary>
public sealed class SessionStampMigrationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"reservas-migr-{Guid.NewGuid():N}.db");

    private AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path}").Options);

    // Contas criadas antes da migração (com o contador SessionVersion) ficam, cada uma, com um carimbo aleatório
    // de 32 carateres hexadecimais, todos diferentes entre si; os restantes dados da conta mantêm-se.
    [Fact]
    public async Task ExistingUsers_GetDistinctRandomStamps_AndKeepTheirData()
    {
        await using (var db = NewContext())
        {
            // Aplica só até à migração anterior e cria contas no formato antigo.
            await db.GetService<IMigrator>().MigrateAsync("20261203140136_LoginSecurity");
            for (var i = 1; i <= 3; i++)
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "Users" ("Username", "PinHash", "FailedPinAttempts", "LockoutCount", "SessionVersion", "CreatedAt")
                    VALUES ({"user" + i}, {"hash" + i}, 0, 0, 0, '2026-12-01 10:00:00')
                    """);
            }

            await db.Database.MigrateAsync();
        }

        await using var check = NewContext();
        var users = await check.Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync();

        Assert.Equal(["user1", "user2", "user3"], users.Select(u => u.Username));
        Assert.Equal(["hash1", "hash2", "hash3"], users.Select(u => u.PinHash));
        Assert.All(users, u => Assert.Matches("^[0-9a-f]{32}$", u.SessionStamp));
        Assert.Equal(users.Count, users.Select(u => u.SessionStamp).Distinct().Count());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            // Ficheiro temporário: se ainda estiver em uso, o sistema limpa-o mais tarde.
        }
    }
}
