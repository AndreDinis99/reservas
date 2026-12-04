using System.Security.Claims;

namespace Reservas.Api.Extensions;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Tipo do claim que guarda no cookie o <c>User.SessionStamp</c> do momento do login. Tem um nome novo
    /// (o antigo era "reservas:session_version"), por isso os cookies antigos não o têm e são recusados.
    /// </summary>
    public const string SessionStampClaim = "reservas:session_stamp";

    /// <summary>Carimbo da sessão guardado no cookie, ou null se não existir ou estiver vazio (ex.: cookie antigo).</summary>
    public static string? FindSessionStamp(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(SessionStampClaim) is { Length: > 0 } stamp ? stamp : null;

    public static int? FindUserId(this ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>Id do utilizador autenticado. Só usar em endpoints que exigem autenticação.</summary>
    public static int GetUserId(this ClaimsPrincipal principal) =>
        principal.FindUserId() ?? throw new InvalidOperationException("Utilizador não autenticado.");
}
