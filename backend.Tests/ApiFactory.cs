using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Reservas.Api.Tests;

/// <summary>
/// Arranca a API inteira em memória (TestServer, sem portas) com uma base de dados SQLite temporária,
/// para testar o pipeline HTTP sem tocar no <c>reservas.db</c> do utilizador.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    // Ficheiro único por fábrica: as migrações e o seed do arranque correm sobre ele e é apagado no fim.
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"reservas-tests-{Guid.NewGuid():N}.db");

    /// <summary>Ambiente do host. "Development" é o caso em que a Minimal API lança <c>BadHttpRequestException</c>.</summary>
    protected virtual string EnvironmentName => "Development";

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        // UseSetting é aplicado antes de o Program.cs ler a configuração, por isso substitui a connection string real.
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");

        // Nomes que os testes de integração usam para criar conta no primeiro login (a lista real está vazia).
        for (var i = 0; i < AllowedUsernames.Length; i++)
            builder.UseSetting($"Auth:AllowedUsernames:{i}", AllowedUsernames[i]);

        // Os testes fazem muitos logins seguidos do mesmo "IP": o limite por IP só fica ligado na fábrica que o testa.
        builder.UseSetting("Auth:LoginRateLimitEnabled", "false");
    }

    /// <summary>
    /// Nomes autorizados a criar conta nos testes de integração. "bloqueado" é usado só no teste do
    /// bloqueio da conta, para os PINs errados desse teste não afetarem as outras contas.
    /// </summary>
    public static readonly string[] AllowedUsernames = ["teste", "producao", "sessao", "outro", "bloqueado"];

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        // O pool de ligações do SQLite mantém o ficheiro aberto; é preciso fechá-lo antes de o apagar.
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // Um ficheiro temporário que fique para trás não deve fazer falhar os testes.
        }
    }
}

/// <summary>A mesma fábrica com o limite de pedidos de login ligado e baixo (3 por minuto), para testar o 429.</summary>
public sealed class RateLimitedApiFactory : ApiFactory
{
    /// <summary>Pedidos de login aceites por janela nesta fábrica.</summary>
    public const int Permits = 3;

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        // Aplicado depois da base, por isso substitui o "desligado" das outras fábricas.
        builder.UseSetting("Auth:LoginRateLimitEnabled", "true");
        builder.UseSetting("Auth:LoginRateLimitPermits", Permits.ToString());
        builder.UseSetting("Auth:LoginRateLimitWindowSeconds", "60");
    }
}

/// <summary>
/// A mesma fábrica com a hora da API controlada por um <see cref="FakeTimeProvider"/>, para testar prazos
/// (ex.: a validade do cookie) com valores exatos.
/// </summary>
public sealed class FakeTimeApiFactory : ApiFactory
{
    /// <summary>Relógio usado pela API inteira (o handler dos cookies lê o TimeProvider registado).</summary>
    public FakeTimeProvider Time { get; } = new(TestEnvironment.DefaultNow);

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            // Registado depois do Program.cs, por isso substitui o TimeProvider.System.
            services.AddSingleton<TimeProvider>(Time);
            // Chaves só em memória: com a hora falsa (2027), as chaves gravadas no perfil do Windows teriam
            // datas no futuro e poderiam baralhar o backend real do utilizador, que usa a mesma pasta.
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
        });
    }
}

/// <summary>A mesma fábrica em ambiente "Production" (a Minimal API devolve 400 sem lançar exceção).</summary>
public sealed class ProductionApiFactory : ApiFactory
{
    /// <inheritdoc />
    protected override string EnvironmentName => "Production";
}
