using Microsoft.Extensions.Options;
using Reservas.Api.Options;

namespace Reservas.Api.Services;

/// <summary>Horário de abertura de um dia, em UTC: [OpenUtc, CloseUtc).</summary>
public record OpeningHours(DateTime OpenUtc, DateTime CloseUtc);

/// <summary>
/// Converte o horário de abertura (hora local, no fuso configurado) para UTC, tendo em conta a mudança
/// de hora, e valida se um intervalo fica dentro do horário de um único dia.
/// </summary>
public sealed class OpeningHoursService
{
    private readonly BookingOptions _options;

    public OpeningHoursService(IOptions<BookingOptions> options)
    {
        _options = options.Value;
        Zone = TimeZoneInfo.FindSystemTimeZoneById(_options.TimeZone);
    }

    public TimeZoneInfo Zone { get; }

    public DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    public DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(ToLocal(utc));

    /// <summary>Abertura e fecho de um dia local, em UTC.</summary>
    public OpeningHours GetOpeningHours(DateOnly date) => new(
        LocalToUtc(date.ToDateTime(_options.OpenTime)),
        LocalToUtc(date.ToDateTime(_options.CloseTime)));

    /// <summary>
    /// Devolve null se [startUtc, endUtc) fica dentro do horário do dia local de <paramref name="startUtc"/>
    /// (e portanto no mesmo dia); caso contrário, uma mensagem de erro.
    /// </summary>
    public string? ValidateWithinOpeningHours(DateTime startUtc, DateTime endUtc)
    {
        var hours = GetOpeningHours(LocalDate(startUtc));
        if (startUtc >= hours.OpenUtc && endUtc <= hours.CloseUtc)
            return null;

        return $"A reserva tem de começar e acabar no mesmo dia, entre as {_options.OpenTime:HH:mm} " +
               $"e as {_options.CloseTime:HH:mm} (hora local).";
    }

    /// <summary>
    /// Converte uma hora local para UTC. Uma hora que não existe (salto da mudança de hora)
    /// passa para o primeiro minuto válido a seguir; numa hora repetida usa-se a hora de inverno.
    /// </summary>
    private DateTime LocalToUtc(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        for (var i = 0; i < 24 * 60 && Zone.IsInvalidTime(local); i++)
            local = local.AddMinutes(1);

        return TimeZoneInfo.ConvertTimeToUtc(local, Zone);
    }
}
