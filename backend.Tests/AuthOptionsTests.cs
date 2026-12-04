using Reservas.Api.Options;

namespace Reservas.Api.Tests;

/// <summary>Testes da configuração "Auth": duração progressiva do bloqueio, lista de nomes e validação.</summary>
public class AuthOptionsTests
{
    // Os valores por omissão (iguais aos do appsettings.json) têm de passar a validação do arranque.
    [Fact]
    public void Defaults_AreValid()
    {
        Assert.True(new AuthOptions().IsValid());
    }

    // A duração duplica a cada bloqueio anterior e pára nos 60 min, mesmo com contadores enormes (sem overflow).
    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 40)]
    [InlineData(4, 60)]       // 80 seria o dobro, mas o máximo é 60
    [InlineData(5, 60)]
    [InlineData(1000, 60)]
    [InlineData(int.MaxValue, 60)]
    public void LockoutDuration_DoublesUpToMaximum(int previousLockouts, int expectedMinutes)
    {
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), new AuthOptions().LockoutDuration(previousLockouts));
    }

    // Caso limite: se o máximo não for múltiplo da base, o último passo é cortado no máximo.
    [Fact]
    public void LockoutDuration_CapsAtMaximum_WhenNotAPowerOfTwoOfBase()
    {
        var options = new AuthOptions { LockoutBaseMinutes = 7, LockoutMaxMinutes = 25 };

        Assert.Equal(TimeSpan.FromMinutes(14), options.LockoutDuration(1));
        Assert.Equal(TimeSpan.FromMinutes(25), options.LockoutDuration(2));
    }

    // A lista compara com a normalização do login (trim + minúsculas) e ignora entradas vazias.
    [Theory]
    [InlineData("ana", true)]
    [InlineData("rui", true)]
    [InlineData("anab", false)]
    [InlineData("", false)]
    public void IsAllowedUsername_NormalizesListEntries(string username, bool expected)
    {
        var options = new AuthOptions { AllowedUsernames = ["  ANA ", "Rui", ""] };

        Assert.Equal(expected, options.IsAllowedUsername(username));
    }

    // Valores sem sentido fazem a aplicação recusar arrancar.
    [Theory]
    [InlineData(0, 5, 60, 12, 10, 60)]   // tentativas = 0
    [InlineData(5, 0, 60, 12, 10, 60)]   // base = 0
    [InlineData(5, 30, 10, 12, 10, 60)]  // máximo < base
    [InlineData(5, 5, 60, 0, 10, 60)]    // sessão de 0 horas
    [InlineData(5, 5, 60, 12, 0, 60)]    // 0 pedidos por janela
    [InlineData(5, 5, 60, 12, 10, 0)]    // janela de 0 segundos
    public void InvalidValues_AreInvalid(int attempts, int baseMin, int maxMin, int sessionHours, int permits, int window)
    {
        var options = new AuthOptions
        {
            MaxFailedPinAttempts = attempts,
            LockoutBaseMinutes = baseMin,
            LockoutMaxMinutes = maxMin,
            SessionHours = sessionHours,
            LoginRateLimitPermits = permits,
            LoginRateLimitWindowSeconds = window,
        };

        Assert.False(options.IsValid());
    }

    // Teto do bloqueio: até 7 dias é aceite; um minuto acima (ou um valor perto de int.MaxValue, que faria
    // overflow ao duplicar e passaria da data máxima) faz a aplicação recusar arrancar.
    [Theory]
    [InlineData(AuthOptions.LockoutMaxMinutesLimit, true)]
    [InlineData(AuthOptions.LockoutMaxMinutesLimit + 1, false)]
    [InlineData(int.MaxValue, false)]
    public void LockoutMaxMinutes_AboveSevenDays_IsInvalid(int maxMinutes, bool expected)
    {
        Assert.Equal(expected, new AuthOptions { LockoutMaxMinutes = maxMinutes }.IsValid());
    }

    // Sem overflow: mesmo com um máximo enorme (que a validação recusaria), o cálculo é feito em long e a
    // duração continua a duplicar e a parar no máximo, nunca fica negativa.
    [Theory]
    [InlineData(0, 5L)]
    [InlineData(28, 5L << 28)]            // 1 342 177 280: o dobro seguinte já não cabe num int
    [InlineData(29, int.MaxValue)]        // em int daria um número negativo; em long fica no máximo
    [InlineData(int.MaxValue, int.MaxValue)]
    public void LockoutDuration_WithHugeMaximum_DoesNotOverflow(int previousLockouts, long expectedMinutes)
    {
        var options = new AuthOptions { LockoutMaxMinutes = int.MaxValue };

        var duration = options.LockoutDuration(previousLockouts);

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), duration);
        Assert.True(duration > TimeSpan.Zero);
    }

    // Com o teto máximo permitido (7 dias), a duração do bloqueio fica exatamente nos 7 dias, um valor que
    // "agora + duração" consegue sempre somar sem exceção.
    [Fact]
    public void LockoutDuration_AtLimit_IsSevenDays()
    {
        var options = new AuthOptions { LockoutMaxMinutes = AuthOptions.LockoutMaxMinutesLimit };

        Assert.True(options.IsValid());
        Assert.Equal(TimeSpan.FromDays(7), options.LockoutDuration(int.MaxValue));
    }

    // Caso limite: máximo igual à base é válido (bloqueio sempre com a mesma duração).
    [Fact]
    public void MaxEqualToBase_IsValid()
    {
        Assert.True(new AuthOptions { LockoutBaseMinutes = 10, LockoutMaxMinutes = 10 }.IsValid());
    }
}
