using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Reservas.Api.Data;
using Reservas.Api.Models;
using Reservas.Api.Options;

namespace Reservas.Api.Services;

/// <summary>Resultado possível de uma tentativa de login.</summary>
public enum LoginOutcome
{
    Ok,
    Created,
    WrongPin,

    /// <summary>O nome não existe e não está na lista de nomes que podem criar conta.</summary>
    NotAllowed,
    LockedOut,
    Conflict,
}

/// <summary>
/// Resultado do login. <c>SessionStamp</c> é o carimbo atual das sessões do utilizador, a guardar no cookie.
/// <c>RemainingAttempts</c> é só informação interna: não vai para a resposta HTTP, para não revelar que o nome existe.
/// </summary>
public record LoginResult(
    LoginOutcome Outcome,
    int UserId = 0,
    string Username = "",
    int RemainingAttempts = 0,
    TimeSpan RetryAfter = default,
    string SessionStamp = "")
{
    public static LoginResult Ok(int userId, string username, string sessionStamp) =>
        new(LoginOutcome.Ok, userId, username, SessionStamp: sessionStamp);
    public static LoginResult Created(int userId, string username, string sessionStamp) =>
        new(LoginOutcome.Created, userId, username, SessionStamp: sessionStamp);
    public static LoginResult WrongPin(int remaining) => new(LoginOutcome.WrongPin, RemainingAttempts: remaining);

    /// <summary>Nome inexistente e não autorizado a criar conta.</summary>
    public static LoginResult NotAllowed() => new(LoginOutcome.NotAllowed);
    public static LoginResult LockedOut(TimeSpan retryAfter) => new(LoginOutcome.LockedOut, RetryAfter: retryAfter);
    public static LoginResult Conflict() => new(LoginOutcome.Conflict);
}

/// <summary>Regras do login (PIN, bloqueio progressivo, lista de nomes autorizados) e das sessões (logout no servidor).</summary>
public sealed class AuthService(
    AppDbContext db,
    IPasswordHasher<User> hasher,
    IOptions<AuthOptions> options,
    TimeProvider time)
{
    private readonly AuthOptions _options = options.Value;

    // Utilizador e hash "falsos" para gastar o mesmo tempo de verificação quando o nome não existe:
    // sem isto, a rapidez da resposta revelaria que o nome não tem conta.
    private static readonly User DummyUser = new();
    private static string? _dummyHash;

    /// <summary>
    /// Autentica o utilizador ou, no primeiro login de um nome autorizado, cria a conta.
    /// Espera username e PIN já normalizados e validados.
    /// </summary>
    public async Task<LoginResult> LoginAsync(string username, string pin, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var snapshot = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username == username, ct);

        if (snapshot is null)
            return await CreateIfAllowedAsync(username, pin, now, ct);

        // Atalho: se a conta já está bloqueada, evita o custo do hash. A decisão final é tomada na transação.
        if (snapshot.LockoutUntil is { } knownUntil && knownUntil > now)
            return LoginResult.LockedOut(knownUntil - now);

        // A verificação do hash (PBKDF2) é lenta: fica fora da transação para não serializar todos os logins.
        var verification = hasher.VerifyHashedPassword(snapshot, snapshot.PinHash, pin);

        // Com SQLite, a transação por omissão é "BEGIN IMMEDIATE": obtém logo o lock de escrita, por isso
        // ler o estado do bloqueio e gravar o contador não pode ser intercalado por outro pedido.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == snapshot.Id, ct);
        if (user is null)
        {
            // Apagado entretanto: trata como primeiro login (só se o nome for autorizado), fora desta transação.
            await transaction.RollbackAsync(ct);
            return await CreateIfAllowedAsync(username, pin, now, ct);
        }

        if (user.LockoutUntil is { } until && until > now)
            return LoginResult.LockedOut(until - now);

        // O hash pode ter mudado entretanto (rehash feito por outro pedido): volta a verificar com o atual.
        if (user.PinHash != snapshot.PinHash)
            verification = hasher.VerifyHashedPassword(user, user.PinHash, pin);

        var users = db.Users.Where(u => u.Id == user.Id);

        if (verification == PasswordVerificationResult.Failed)
        {
            var attempts = user.FailedPinAttempts + 1;
            if (attempts >= _options.MaxFailedPinAttempts)
            {
                // Bloqueio progressivo: a duração depende de quantos bloqueios seguidos já houve
                // (5, 10, 20, 40 min... até ao máximo), para tornar inútil insistir depois de cada desbloqueio.
                var duration = _options.LockoutDuration(user.LockoutCount);
                var lockoutUntil = now + duration;
                var lockoutCount = user.LockoutCount + 1;
                await users.ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.FailedPinAttempts, 0)
                    .SetProperty(u => u.LockoutUntil, lockoutUntil)
                    .SetProperty(u => u.LockoutCount, lockoutCount), ct);
                await transaction.CommitAsync(ct);
                return LoginResult.LockedOut(duration);
            }

            await users.ExecuteUpdateAsync(s => s.SetProperty(u => u.FailedPinAttempts, attempts), ct);
            await transaction.CommitAsync(ct);
            return LoginResult.WrongPin(_options.MaxFailedPinAttempts - attempts);
        }

        var newHash = verification == PasswordVerificationResult.SuccessRehashNeeded
            ? hasher.HashPassword(user, pin)
            : user.PinHash;

        // Login correto: limpa tentativas e bloqueio, e só aqui o contador de bloqueios seguidos volta a 0.
        await users.ExecuteUpdateAsync(s => s
            .SetProperty(u => u.FailedPinAttempts, 0)
            .SetProperty(u => u.LockoutUntil, (DateTime?)null)
            .SetProperty(u => u.LockoutCount, 0)
            .SetProperty(u => u.PinHash, newHash), ct);
        await transaction.CommitAsync(ct);

        return LoginResult.Ok(user.Id, user.Username, user.SessionStamp);
    }

    /// <summary>
    /// Termina todas as sessões do utilizador (em todos os dispositivos): troca o carimbo das sessões por um
    /// novo aleatório, o que faz o servidor rejeitar os cookies emitidos antes.
    /// </summary>
    public async Task LogoutAsync(int userId, CancellationToken ct = default)
    {
        // Dois logouts em paralelo gravam carimbos diferentes, mas qualquer um deles invalida o carimbo antigo.
        var newStamp = User.NewSessionStamp();
        await db.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionStamp, newStamp), ct);
    }

    /// <summary>
    /// Indica se um cookie ainda é válido: o utilizador tem de existir e o carimbo do cookie tem de ser o atual
    /// (deixa de ser depois de um logout ou se a base de dados for recriada).
    /// </summary>
    public async Task<bool> IsSessionValidAsync(int userId, string sessionStamp, CancellationToken ct = default)
    {
        // Um carimbo vazio nunca é válido, mesmo que algum registo ficasse com a coluna vazia.
        if (string.IsNullOrEmpty(sessionStamp))
            return false;

        var current = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.SessionStamp)
            .FirstOrDefaultAsync(ct);
        return current == sessionStamp;
    }

    private async Task<LoginResult> CreateIfAllowedAsync(string username, string pin, DateTime now, CancellationToken ct)
    {
        // Só os nomes da lista podem criar conta. Para os outros, gasta o mesmo tempo de uma verificação
        // de PIN e devolve um resultado que o endpoint trata como "credenciais inválidas".
        if (!_options.IsAllowedUsername(username))
        {
            _dummyHash ??= hasher.HashPassword(DummyUser, "0000");
            hasher.VerifyHashedPassword(DummyUser, _dummyHash, pin);
            return LoginResult.NotAllowed();
        }

        // Primeiro login de um nome autorizado: cria a conta, define o PIN e gera o primeiro carimbo das sessões.
        var user = new User { Username = username, CreatedAt = now, SessionStamp = User.NewSessionStamp() };
        user.PinHash = hasher.HashPassword(user, pin);
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Outro pedido criou o mesmo utilizador ao mesmo tempo.
            db.Entry(user).State = EntityState.Detached;
            return LoginResult.Conflict();
        }

        return LoginResult.Created(user.Id, user.Username, user.SessionStamp);
    }
}
