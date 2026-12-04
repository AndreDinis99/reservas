using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Reservas.Api.Data;
using Reservas.Api.Dtos;
using Reservas.Api.Extensions;
using Reservas.Api.Services;

namespace Reservas.Api.Endpoints;

public static partial class AuthEndpoints
{
    private static readonly Regex UsernameRegex = new("^[a-z0-9._-]{3,50}$", RegexOptions.Compiled);
    private static readonly Regex PinRegex = new("^[0-9]{4}$", RegexOptions.Compiled);

    /// <summary>Nome da política de rate limiting do login (registada no Program.cs).</summary>
    public const string LoginRateLimitPolicy = "login";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        // O login é o único endpoint anónimo; o limite de pedidos por IP trava ataques que tentam muitos PINs/nomes.
        group.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimitPolicy);

        group.MapPost("/logout", async (
            ClaimsPrincipal principal,
            AuthService auth,
            HttpContext http,
            CancellationToken ct) =>
        {
            // Invalida a sessão no servidor (todos os cookies deste utilizador) e só depois apaga o cookie
            // deste browser: assim um cookie copiado antes do logout deixa de servir.
            await auth.LogoutAsync(principal.GetUserId(), ct);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();

        group.MapGet("/me", async (ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        {
            var userId = principal.GetUserId();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            return user is null ? Results.Unauthorized() : Results.Ok(new UserDto(user.Id, user.Username));
        }).RequireAuthorization();

        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        AuthService auth,
        HttpContext http,
        CancellationToken ct)
    {
        var username = (request.Username ?? "").Trim().ToLowerInvariant();
        var pin = (request.Pin ?? "").Trim();

        var errors = new Dictionary<string, string[]>();
        if (!UsernameRegex.IsMatch(username))
        {
            errors["username"] =
                ["O nome de utilizador deve ter entre 3 e 50 caracteres: letras, números, '.', '_' ou '-'."];
        }
        if (!PinRegex.IsMatch(pin))
            errors["pin"] = ["O PIN deve ter exatamente 4 dígitos."];
        // Título em português em vez do genérico da framework ("One or more validation errors occurred.").
        if (errors.Count > 0)
            return Results.ValidationProblem(errors, title: "Dados inválidos");

        var result = await auth.LoginAsync(username, pin, ct);

        switch (result.Outcome)
        {
            case LoginOutcome.Conflict:
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Conflito",
                    detail: "Este utilizador acabou de ser criado. Tenta entrar novamente.");
            case LoginOutcome.LockedOut:
                return LockedOut(http, result.RetryAfter);
            // PIN errado e nome sem conta (não autorizado) dão exatamente a mesma resposta, sem tentativas
            // restantes: assim a resposta não revela que nomes existem.
            case LoginOutcome.WrongPin:
            case LoginOutcome.NotAllowed:
                return Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Credenciais inválidas",
                    detail: "Nome de utilizador ou PIN incorretos.");
        }

        // O carimbo da sessão vai no cookie: o logout troca-o na base de dados e o cookie deixa de ser aceite.
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, result.UserId.ToString()),
            new Claim(ClaimTypes.Name, result.Username),
            new Claim(ClaimsPrincipalExtensions.SessionStampClaim, result.SessionStamp),
        };
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));

        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = true });

        return Results.Ok(new LoginResponse(result.UserId, result.Username, result.Outcome == LoginOutcome.Created));
    }

    /// <summary>
    /// Resposta 423 da conta bloqueada, com o cabeçalho Retry-After (segundos até ao fim do bloqueio),
    /// tal como o 429 do limite de pedidos, para o cliente saber quando pode tentar de novo.
    /// </summary>
    private static IResult LockedOut(HttpContext http, TimeSpan retryAfter)
    {
        // Pelo menos 1 segundo: um Retry-After de 0 levaria o cliente a repetir logo e a apanhar outro 423.
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        http.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
        return Results.Problem(
            statusCode: StatusCodes.Status423Locked,
            title: "Conta bloqueada",
            detail: $"Demasiadas tentativas falhadas. Tenta novamente daqui a {minutes} minuto(s).");
    }
}
