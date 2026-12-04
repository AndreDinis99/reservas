namespace Reservas.Api.Options;

/// <summary>
/// Regras de segurança do login e da sessão (secção "Auth" do appsettings.json): bloqueio progressivo,
/// lista de nomes que podem criar conta, duração do cookie e limite de pedidos de login por IP.
/// </summary>
public class AuthOptions
{
    /// <summary>Nome da secção no appsettings.json.</summary>
    public const string SectionName = "Auth";

    /// <summary>PINs errados seguidos que fazem bloquear a conta.</summary>
    public int MaxFailedPinAttempts { get; set; } = 5;

    /// <summary>Duração do primeiro bloqueio, em minutos. Cada bloqueio seguinte dura o dobro do anterior.</summary>
    public int LockoutBaseMinutes { get; set; } = 5;

    /// <summary>
    /// Duração máxima de um bloqueio, em minutos (o dobro deixa de crescer a partir daqui).
    /// Não pode passar de <see cref="LockoutMaxMinutesLimit"/> (7 dias).
    /// </summary>
    public int LockoutMaxMinutes { get; set; } = 60;

    /// <summary>
    /// Nomes que podem criar conta no primeiro login. As contas que já existem continuam a funcionar
    /// mesmo que o nome não esteja aqui. A comparação ignora maiúsculas e espaços nas pontas.
    /// </summary>
    public List<string> AllowedUsernames { get; set; } = [];

    /// <summary>Validade do cookie de sessão, em horas (renovada enquanto o utilizador vai usando o site).</summary>
    public int SessionHours { get; set; } = 12;

    /// <summary>Liga ou desliga o limite de pedidos de login por IP (desligado só nos testes).</summary>
    public bool LoginRateLimitEnabled { get; set; } = true;

    /// <summary>Pedidos de login permitidos por IP em cada janela.</summary>
    public int LoginRateLimitPermits { get; set; } = 10;

    /// <summary>Tamanho da janela do limite de pedidos de login, em segundos.</summary>
    public int LoginRateLimitWindowSeconds { get; set; } = 60;

    /// <summary>
    /// Duração de um bloqueio sabendo quantos bloqueios seguidos a conta já teve antes deste
    /// (0 no primeiro): base, 2×base, 4×base... sem passar do máximo.
    /// </summary>
    public TimeSpan LockoutDuration(int previousLockouts)
    {
        // Duplica um passo de cada vez e pára no máximo. As contas são feitas em long: com um máximo perto de
        // int.MaxValue, o dobro já não cabe num int e daria um valor negativo (overflow).
        long minutes = LockoutBaseMinutes;
        for (var i = 0; i < previousLockouts && minutes < LockoutMaxMinutes; i++)
            minutes *= 2;
        return TimeSpan.FromMinutes(Math.Min(minutes, LockoutMaxMinutes));
    }

    /// <summary>
    /// Teto aceite para <see cref="LockoutMaxMinutes"/>: 7 dias. Um bloqueio mais longo não faz sentido e um valor
    /// enorme levaria "agora + duração" a passar da data máxima suportada (exceção no login).
    /// </summary>
    public const int LockoutMaxMinutesLimit = 7 * 24 * 60;

    /// <summary>
    /// Verifica se um nome (já normalizado: trim + minúsculas) pode criar conta. Normaliza também os nomes
    /// da lista, para "Ana " no appsettings.json autorizar o login "ana".
    /// </summary>
    public bool IsAllowedUsername(string normalizedUsername)
    {
        // Um nome vazio nunca é autorizado: uma entrada vazia esquecida no appsettings.json ("") não pode
        // abrir a criação de contas a um nome vazio.
        if (string.IsNullOrWhiteSpace(normalizedUsername))
            return false;

        // Entradas vazias da lista são ignoradas; as restantes comparam-se já normalizadas.
        return AllowedUsernames.Any(n =>
            !string.IsNullOrWhiteSpace(n) && n.Trim().ToLowerInvariant() == normalizedUsername);
    }

    /// <summary>Confirma que os valores fazem sentido; chamado no arranque para falhar logo se estiverem errados.</summary>
    public bool IsValid() =>
        MaxFailedPinAttempts > 0
        && LockoutBaseMinutes > 0
        && LockoutMaxMinutes >= LockoutBaseMinutes
        // Com o teto de 7 dias, a duração do bloqueio cabe sempre num int e numa data válida.
        && LockoutMaxMinutes <= LockoutMaxMinutesLimit
        && SessionHours > 0
        && LoginRateLimitPermits > 0
        && LoginRateLimitWindowSeconds > 0;
}
