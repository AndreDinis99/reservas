namespace Reservas.Api.Options;

public class BookingOptions
{
    public const string SectionName = "Booking";

    /// <summary>Hora local de abertura (a reserva mais cedo pode começar a esta hora).</summary>
    public TimeOnly OpenTime { get; set; } = new(8, 0);

    /// <summary>Hora local de fecho (a reserva mais tarde tem de acabar até esta hora).</summary>
    public TimeOnly CloseTime { get; set; } = new(20, 0);

    /// <summary>Fuso horário (IANA) em que o horário é definido.</summary>
    public string TimeZone { get; set; } = "Europe/Lisbon";

    /// <summary>Duração mínima de uma reserva, em minutos.</summary>
    public int MinDurationMinutes { get; set; } = 15;

    /// <summary>Duração máxima de uma reserva, em minutos.</summary>
    public int MaxDurationMinutes { get; set; } = 240;

    public int MaxDaysAhead { get; set; } = 30;

    public int MaxActiveReservationsPerUser { get; set; } = 5;

    public bool IsValid() =>
        OpenTime < CloseTime
        && MinDurationMinutes > 0
        && MinDurationMinutes <= MaxDurationMinutes
        && MaxDurationMinutes <= (CloseTime - OpenTime).TotalMinutes
        && MaxDaysAhead >= 0
        && MaxActiveReservationsPerUser > 0
        && !string.IsNullOrWhiteSpace(TimeZone)
        && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _);
}
