using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Reservas.Api.Data;
using Reservas.Api.Models;
using Reservas.Api.Options;
using Reservas.Api.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace Reservas.Api.Tests;

/// <summary>
/// Testes do login. Usam um ficheiro SQLite temporário (e não ":memory:") para que cada pedido simulado
/// tenha a sua própria ligação e o seu próprio DbContext, com o locking real do SQLite entre ligações.
/// </summary>
public sealed class AuthServiceTests : IDisposable
{
    private const string Username = "ana";
    private const string CorrectPin = "1234";
    private const string WrongPin = "0000";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"reservas-auth-{Guid.NewGuid():N}.db");
    private readonly FakeTimeProvider _time = new(TestEnvironment.DefaultNow);
    private readonly PasswordHasher<User> _hasher = new();

    // Opções por omissão (5 tentativas, 5 min a duplicar até 60 min). Só "novo" pode criar conta;
    // "ana" já existe e não está na lista, para provar que as contas existentes continuam a funcionar.
    private readonly AuthOptions _options = new() { AllowedUsernames = ["novo"] };
    private readonly int _userId;

    public AuthServiceTests()
    {
        using var db = NewContext();
        db.Database.EnsureCreated();

        var user = new User { Username = Username, CreatedAt = Now };
        user.PinHash = _hasher.HashPassword(user, CorrectPin);
        db.Users.Add(user);
        db.SaveChanges();
        _userId = user.Id;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_path}").Options);

    // Cada chamada simula um pedido novo: DbContext e serviço próprios, com as opções do teste.
    private AuthService NewService(AppDbContext db, IPasswordHasher<User>? hasher = null) =>
        new(db, hasher ?? _hasher, MsOptions.Create(_options), _time);

    private async Task<LoginResult> LoginAsync(string pin, IPasswordHasher<User>? hasher = null, string username = Username)
    {
        await using var db = NewContext();
        return await NewService(db, hasher).LoginAsync(username, pin);
    }

    private User LoadUser()
    {
        using var db = NewContext();
        return db.Users.AsNoTracking().Single(u => u.Id == _userId);
    }

    private void UpdateUser(Action<User> change)
    {
        using var db = NewContext();
        var user = db.Users.Single(u => u.Id == _userId);
        change(user);
        db.SaveChanges();
    }

    /// <summary>Falha o PIN as vezes necessárias para bloquear a conta e devolve o resultado do bloqueio.</summary>
    private async Task<LoginResult> LockOutAsync()
    {
        LoginResult last = LoginResult.Conflict();
        for (var i = 0; i < _options.MaxFailedPinAttempts; i++)
            last = await LoginAsync(WrongPin);
        return last;
    }

    [Fact]
    public async Task WrongPin_CountsDown_ThenLocksOnFifthAttempt()
    {
        for (var remaining = _options.MaxFailedPinAttempts - 1; remaining >= 1; remaining--)
        {
            var result = await LoginAsync(WrongPin);
            Assert.Equal(LoginOutcome.WrongPin, result.Outcome);
            Assert.Equal(remaining, result.RemainingAttempts);
        }

        var locked = await LoginAsync(WrongPin);
        Assert.Equal(LoginOutcome.LockedOut, locked.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(5), locked.RetryAfter);

        var user = LoadUser();
        Assert.Equal(0, user.FailedPinAttempts);
        Assert.Equal(1, user.LockoutCount);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), user.LockoutUntil);
    }

    [Fact]
    public async Task CorrectPin_WhileLocked_IsRejected_AndDoesNotChangeState_UntilLockoutExpires()
    {
        await LockOutAsync();
        var lockedUntil = LoadUser().LockoutUntil;

        var correct = await LoginAsync(CorrectPin);
        Assert.Equal(LoginOutcome.LockedOut, correct.Outcome);

        var wrong = await LoginAsync(WrongPin);
        Assert.Equal(LoginOutcome.LockedOut, wrong.Outcome);

        var user = LoadUser();
        Assert.Equal(0, user.FailedPinAttempts);
        Assert.Equal(lockedUntil, user.LockoutUntil);
        // Tentativas durante o bloqueio não contam como bloqueios novos.
        Assert.Equal(1, user.LockoutCount);

        // Um instante antes do fim do bloqueio continua bloqueado; no limite já entra.
        _time.Now += TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1);
        Assert.Equal(LoginOutcome.LockedOut, (await LoginAsync(CorrectPin)).Outcome);

        _time.Now += TimeSpan.FromSeconds(1);
        var ok = await LoginAsync(CorrectPin);
        Assert.Equal(LoginOutcome.Ok, ok.Outcome);
        Assert.Equal(_userId, ok.UserId);
        Assert.Null(LoadUser().LockoutUntil);
    }

    // Bloqueio progressivo: cada bloqueio seguido dura o dobro (5, 10, 20, 40) e pára no máximo de 60 min.
    [Fact]
    public async Task ConsecutiveLockouts_DoubleDuration_UpToMaximum()
    {
        int[] expectedMinutes = [5, 10, 20, 40, 60, 60];

        for (var i = 0; i < expectedMinutes.Length; i++)
        {
            var locked = await LockOutAsync();

            var expected = TimeSpan.FromMinutes(expectedMinutes[i]);
            Assert.Equal(LoginOutcome.LockedOut, locked.Outcome);
            Assert.Equal(expected, locked.RetryAfter);
            var user = LoadUser();
            Assert.Equal(i + 1, user.LockoutCount);
            Assert.Equal(Now + expected, user.LockoutUntil);

            // Espera exatamente o fim do bloqueio antes da série seguinte de PINs errados.
            _time.Now += expected;
        }
    }

    // O contador de bloqueios só volta a 0 com um login correto: o bloqueio seguinte volta a durar 5 min.
    [Fact]
    public async Task CorrectPin_AfterLockouts_ResetsLockoutCount()
    {
        await LockOutAsync();
        _time.Now += TimeSpan.FromMinutes(5);
        await LockOutAsync();
        _time.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(2, LoadUser().LockoutCount);

        Assert.Equal(LoginOutcome.Ok, (await LoginAsync(CorrectPin)).Outcome);
        Assert.Equal(0, LoadUser().LockoutCount);

        var locked = await LockOutAsync();
        Assert.Equal(TimeSpan.FromMinutes(5), locked.RetryAfter);
    }

    // Caso limite: um bloqueio expirado não reinicia o contador de bloqueios; só o PIN certo o faz.
    [Fact]
    public async Task ExpiredLockout_WithoutCorrectLogin_KeepsDoubling()
    {
        await LockOutAsync();
        // Passa muito tempo (um dia) sem nenhum login correto.
        _time.Now += TimeSpan.FromDays(1);

        var locked = await LockOutAsync();

        Assert.Equal(TimeSpan.FromMinutes(10), locked.RetryAfter);
    }

    [Fact]
    public async Task CorrectPin_ResetsFailedAttempts()
    {
        await LoginAsync(WrongPin);
        await LoginAsync(WrongPin);
        Assert.Equal(2, LoadUser().FailedPinAttempts);

        var ok = await LoginAsync(CorrectPin);

        Assert.Equal(LoginOutcome.Ok, ok.Outcome);
        Assert.Equal(0, LoadUser().FailedPinAttempts);
    }

    [Fact]
    public async Task ConcurrentWrongPins_DoNotExceedLimit()
    {
        const int requests = 20;

        var results = await Task.WhenAll(
            Enumerable.Range(0, requests).Select(_ => Task.Run(() => LoginAsync(WrongPin))));

        // Equivalente a processar uma a uma: 4 falhas com tentativas restantes (4, 3, 2, 1), depois bloqueio.
        var wrong = results.Where(r => r.Outcome == LoginOutcome.WrongPin).ToList();
        Assert.Equal(_options.MaxFailedPinAttempts - 1, wrong.Count);
        Assert.Equal([1, 2, 3, 4], wrong.Select(r => r.RemainingAttempts).Order());
        Assert.Equal(requests - wrong.Count, results.Count(r => r.Outcome == LoginOutcome.LockedOut));

        // Os pedidos em paralelo só aplicam um bloqueio (o contador de bloqueios não dispara).
        var user = LoadUser();
        Assert.Equal(0, user.FailedPinAttempts);
        Assert.Equal(1, user.LockoutCount);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), user.LockoutUntil);

        Assert.Equal(LoginOutcome.LockedOut, (await LoginAsync(CorrectPin)).Outcome);
    }

    [Fact]
    public async Task LockoutAppliedDuringHashVerification_RejectsCorrectPin()
    {
        // Simula a intercalação de forma determinística: o pedido lê a conta desbloqueada e, enquanto
        // verifica o hash, outro pedido bloqueia-a.
        var lockedUntil = Now + TimeSpan.FromMinutes(5);
        var hasher = new InterleavingHasher(_hasher, () => UpdateUser(u => u.LockoutUntil = lockedUntil));

        var result = await LoginAsync(CorrectPin, hasher);

        Assert.Equal(LoginOutcome.LockedOut, result.Outcome);
        Assert.Equal(lockedUntil, LoadUser().LockoutUntil);
    }

    [Fact]
    public async Task FailuresRecordedDuringHashVerification_AreNotLost()
    {
        // O pedido lê o contador a 0; enquanto verifica o hash, outros pedidos levam-no a 4 e registam
        // um bloqueio anterior. A 5.ª falha tem de bloquear a conta com a duração do 2.º bloqueio (10 min),
        // lida dentro da transação e não do instantâneo inicial.
        var hasher = new InterleavingHasher(_hasher, () => UpdateUser(u =>
        {
            u.FailedPinAttempts = _options.MaxFailedPinAttempts - 1;
            u.LockoutCount = 1;
        }));

        var result = await LoginAsync(WrongPin, hasher);

        Assert.Equal(LoginOutcome.LockedOut, result.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(10), result.RetryAfter);
        var user = LoadUser();
        Assert.Equal(0, user.FailedPinAttempts);
        Assert.Equal(2, user.LockoutCount);
        Assert.Equal(Now + TimeSpan.FromMinutes(10), user.LockoutUntil);
    }

    // Um nome da lista de autorizados cria a conta no primeiro login e entra normalmente a seguir.
    [Fact]
    public async Task AllowedUnknownUser_IsCreated()
    {
        var created = await LoginAsync(CorrectPin, username: "novo");

        Assert.Equal(LoginOutcome.Created, created.Outcome);
        Assert.Equal("novo", created.Username);

        var again = await LoginAsync(CorrectPin, username: "novo");
        Assert.Equal(LoginOutcome.Ok, again.Outcome);
        Assert.Equal(created.UserId, again.UserId);
    }

    // Um nome que não existe e não está na lista é recusado e a conta não é criada.
    [Fact]
    public async Task NotAllowedUnknownUser_IsRejected_AndNotCreated()
    {
        var result = await LoginAsync(CorrectPin, username: "intruso");

        Assert.Equal(LoginOutcome.NotAllowed, result.Outcome);
        await using var db = NewContext();
        Assert.False(await db.Users.AnyAsync(u => u.Username == "intruso"));
    }

    // Sem lista (vazia, o valor por omissão), nenhum nome novo consegue criar conta.
    [Fact]
    public async Task EmptyAllowList_RejectsEveryNewUser()
    {
        _options.AllowedUsernames = [];

        Assert.Equal(LoginOutcome.NotAllowed, (await LoginAsync(CorrectPin, username: "novo")).Outcome);
    }

    // A lista é comparada com a mesma normalização do login (trim + minúsculas): " Novo " autoriza "novo".
    [Fact]
    public async Task AllowList_IgnoresCaseAndSurroundingSpaces()
    {
        _options.AllowedUsernames = [" Novo "];

        Assert.Equal(LoginOutcome.Created, (await LoginAsync(CorrectPin, username: "novo")).Outcome);
    }

    // Uma conta já existente entra mesmo que o nome não esteja na lista (ninguém fica trancado fora).
    [Fact]
    public async Task ExistingUser_NotInAllowList_CanStillLogIn()
    {
        _options.AllowedUsernames = [];

        var result = await LoginAsync(CorrectPin);

        Assert.Equal(LoginOutcome.Ok, result.Outcome);
        Assert.Equal(_userId, result.UserId);
    }

    // O login devolve o carimbo atual das sessões (para ir no cookie); o logout troca-o por outro aleatório,
    // o que invalida o antigo, e o login seguinte já recebe o novo.
    [Fact]
    public async Task Logout_ReplacesSessionStamp_AndInvalidatesOldSessions()
    {
        var first = await LoginAsync(CorrectPin);
        Assert.Equal(LoadUser().SessionStamp, first.SessionStamp);
        Assert.Equal(32, first.SessionStamp.Length);

        await using (var db = NewContext())
        {
            var service = NewService(db);
            Assert.True(await service.IsSessionValidAsync(_userId, first.SessionStamp));

            await service.LogoutAsync(_userId);

            Assert.False(await service.IsSessionValidAsync(_userId, first.SessionStamp));
        }

        var newStamp = LoadUser().SessionStamp;
        Assert.NotEqual(first.SessionStamp, newStamp);

        var second = await LoginAsync(CorrectPin);
        Assert.Equal(newStamp, second.SessionStamp);
        await using (var db = NewContext())
            Assert.True(await NewService(db).IsSessionValidAsync(_userId, second.SessionStamp));
    }

    // Caso limite: um carimbo vazio nunca é aceite, mesmo que a coluna da conta também estivesse vazia
    // (ex.: um registo antigo mal migrado), para um cookie sem carimbo não passar.
    [Fact]
    public async Task EmptySessionStamp_IsNeverValid()
    {
        UpdateUser(u => u.SessionStamp = "");
        await using var db = NewContext();

        Assert.False(await NewService(db).IsSessionValidAsync(_userId, ""));
    }

    // Caso limite: a sessão de um utilizador que já não existe nunca é válida e o logout dele não falha.
    [Fact]
    public async Task UnknownUser_SessionIsInvalid_AndLogoutDoesNothing()
    {
        await using var db = NewContext();
        var service = NewService(db);

        await service.LogoutAsync(9999);

        Assert.False(await service.IsSessionValidAsync(9999, LoadUser().SessionStamp));
    }

    // Cada conta nova recebe um carimbo aleatório próprio: duas contas nunca partilham o carimbo, por isso
    // o cookie de uma não serve para a outra mesmo que tenham o mesmo id (base de dados recriada).
    [Fact]
    public async Task NewAccounts_GetDistinctRandomStamps()
    {
        var created = await LoginAsync(CorrectPin, username: "novo");

        Assert.Equal(LoginOutcome.Created, created.Outcome);
        Assert.Equal(32, created.SessionStamp.Length);
        Assert.NotEqual(LoadUser().SessionStamp, created.SessionStamp);
    }

    // Criação simultânea da mesma conta (determinística): enquanto o pedido calcula o hash do PIN, outro
    // pedido cria a mesma conta. O índice único rejeita a segunda inserção e o serviço devolve Conflict
    // (o endpoint responde 409), sem exceção e sem conta duplicada.
    [Fact]
    public async Task SimultaneousCreation_OfSameAccount_ReturnsConflict()
    {
        var hasher = new InterleavingCreateHasher(_hasher, () =>
        {
            using var db = NewContext();
            var other = new User { Username = "novo", CreatedAt = Now };
            other.PinHash = _hasher.HashPassword(other, CorrectPin);
            db.Users.Add(other);
            db.SaveChanges();
        });

        var result = await LoginAsync(CorrectPin, hasher, username: "novo");

        Assert.Equal(LoginOutcome.Conflict, result.Outcome);
        await using var check = NewContext();
        Assert.Equal(1, await check.Users.CountAsync(u => u.Username == "novo"));
    }

    // Criação simultânea com pedidos reais em paralelo: só um cria a conta; os outros entram nela (Ok) ou
    // recebem Conflict, e nunca há exceção nem contas duplicadas.
    [Fact]
    public async Task ConcurrentFirstLogins_CreateExactlyOneAccount()
    {
        const int requests = 10;

        var results = await Task.WhenAll(
            Enumerable.Range(0, requests).Select(_ => Task.Run(() => LoginAsync(CorrectPin, username: "novo"))));

        Assert.Single(results, r => r.Outcome == LoginOutcome.Created);
        Assert.All(results, r => Assert.Contains(
            r.Outcome, new[] { LoginOutcome.Created, LoginOutcome.Ok, LoginOutcome.Conflict }));
        await using var db = NewContext();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Username == "novo"));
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

    /// <summary>Executa uma ação (uma única vez) no meio da verificação do hash, simulando outro pedido.</summary>
    private sealed class InterleavingHasher(IPasswordHasher<User> inner, Action interleave) : IPasswordHasher<User>
    {
        private Action? _pending = interleave;

        public string HashPassword(User user, string password) => inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
        {
            var result = inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
            Interlocked.Exchange(ref _pending, null)?.Invoke();
            return result;
        }
    }

    /// <summary>
    /// Executa uma ação (uma única vez) ao calcular o hash de um PIN novo, ou seja, durante a criação da conta
    /// e antes de a gravar: simula outro pedido a criar a mesma conta nesse intervalo.
    /// </summary>
    private sealed class InterleavingCreateHasher(IPasswordHasher<User> inner, Action interleave) : IPasswordHasher<User>
    {
        private Action? _pending = interleave;

        public string HashPassword(User user, string password)
        {
            var hash = inner.HashPassword(user, password);
            Interlocked.Exchange(ref _pending, null)?.Invoke();
            return hash;
        }

        public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword) =>
            inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }
}
