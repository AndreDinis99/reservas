namespace Reservas.Api.Models;

public class User
{
    public int Id { get; set; }

    /// <summary>Nome normalizado (trim + minúsculas). Único.</summary>
    public string Username { get; set; } = "";

    /// <summary>Hash do PIN (PasswordHasher&lt;User&gt;).</summary>
    public string PinHash { get; set; } = "";

    public int FailedPinAttempts { get; set; }

    public DateTime? LockoutUntil { get; set; }

    /// <summary>
    /// Bloqueios seguidos desde o último login correto. Define a duração do próximo bloqueio
    /// (duplica a cada bloqueio, até ao máximo configurado) e só volta a 0 com o PIN certo.
    /// </summary>
    public int LockoutCount { get; set; }

    /// <summary>
    /// Carimbo aleatório das sessões do utilizador, guardado também no cookie. É gerado ao criar a conta e
    /// trocado por outro em cada logout, o que invalida no servidor todos os cookies emitidos antes (em todos
    /// os dispositivos). Por ser aleatório (e não um contador a começar em 0), um cookie de uma base de dados
    /// antiga nunca coincide com o de um utilizador novo que tenha recebido o mesmo id.
    /// </summary>
    public string SessionStamp { get; set; } = NewSessionStamp();

    /// <summary>Gera um carimbo de sessão novo: 128 bits aleatórios (gerador criptográfico), em hexadecimal.</summary>
    public static string NewSessionStamp() =>
        Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    public DateTime CreatedAt { get; set; }

    public List<Reservation> Reservations { get; set; } = [];
}
