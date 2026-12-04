using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Reservas.Api.Data;
using Reservas.Api.Dtos;
using Reservas.Api.Models;
using Reservas.Api.Options;

namespace Reservas.Api.Services;

public enum ReservationOutcome
{
    Ok,
    Invalid,
    NotFound,
    Conflict,
}

public record ReservationResult(
    ReservationOutcome Outcome,
    Reservation? Reservation = null,
    string? Error = null,
    IReadOnlyList<PeriodDto>? Conflicts = null)
{
    public static ReservationResult Ok(Reservation reservation) => new(ReservationOutcome.Ok, reservation);
    public static ReservationResult Invalid(string error) => new(ReservationOutcome.Invalid, Error: error);
    public static ReservationResult NotFound(string error) => new(ReservationOutcome.NotFound, Error: error);
}

public sealed class ReservationService(
    AppDbContext db,
    OpeningHoursService hours,
    IOptions<BookingOptions> options,
    TimeProvider time)
{
    private readonly BookingOptions _options = options.Value;

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Ocupação de um recurso num dia local: horário, limites e períodos ocupados (sem dados de outros
    /// utilizadores), mais as reservas ativas do próprio utilizador. Null se o recurso não existir.
    /// </summary>
    public async Task<AvailabilityDto?> GetAvailabilityAsync(
        int resourceId, DateOnly date, int userId, CancellationToken ct = default)
    {
        var capacity = await db.Resources
            .AsNoTracking()
            .Where(r => r.Id == resourceId)
            .Select(r => (int?)r.Capacity)
            .FirstOrDefaultAsync(ct);
        if (capacity is null)
            return null;

        var day = hours.GetOpeningHours(date);
        var reservations = await ActiveOverlapping(resourceId, day.OpenUtc, day.CloseUtc)
            .AsNoTracking()
            .OrderBy(r => r.StartUtc)
            .Select(r => new { r.Id, r.UserId, r.StartUtc, r.EndUtc })
            .ToListAsync(ct);

        var busy = Occupancy
            .Segments(reservations.Select(r => new TimePeriod(r.StartUtc, r.EndUtc)), day.OpenUtc, day.CloseUtc)
            .Select(s => new BusyPeriodDto(s.StartUtc, s.EndUtc, s.Count, Math.Max(0, capacity.Value - s.Count)))
            .ToList();

        var mine = reservations
            .Where(r => r.UserId == userId)
            .Select(r => new MyPeriodDto(r.Id, r.StartUtc, r.EndUtc))
            .ToList();

        return new AvailabilityDto(
            date,
            day.OpenUtc,
            day.CloseUtc,
            capacity.Value,
            _options.MinDurationMinutes,
            _options.MaxDurationMinutes,
            _options.MaxDaysAhead,
            busy,
            mine);
    }

    public async Task<ReservationResult> CreateAsync(
        int userId, int resourceId, DateTime startUtc, DateTime endUtc, CancellationToken ct = default)
    {
        var now = UtcNow;

        if (startUtc.Ticks % TimeSpan.TicksPerMinute != 0 || endUtc.Ticks % TimeSpan.TicksPerMinute != 0)
            return ReservationResult.Invalid("O início e o fim têm de ser indicados ao minuto (sem segundos nem milissegundos).");

        if (endUtc <= startUtc)
            return ReservationResult.Invalid("O fim tem de ser depois do início.");

        var duration = endUtc - startUtc;
        if (duration < TimeSpan.FromMinutes(_options.MinDurationMinutes))
            return ReservationResult.Invalid($"Uma reserva tem de durar pelo menos {DescribeMinutes(_options.MinDurationMinutes)}.");

        if (duration > TimeSpan.FromMinutes(_options.MaxDurationMinutes))
            return ReservationResult.Invalid($"Uma reserva não pode durar mais de {DescribeMinutes(_options.MaxDurationMinutes)}.");

        var hoursError = hours.ValidateWithinOpeningHours(startUtc, endUtc);
        if (hoursError is not null)
            return ReservationResult.Invalid(hoursError);

        if (startUtc <= now)
            return ReservationResult.Invalid("Não é possível reservar um horário que já começou.");

        var lastDay = hours.LocalDate(now).AddDays(_options.MaxDaysAhead);
        if (hours.LocalDate(startUtc) > lastDay)
            return ReservationResult.Invalid($"Só é possível reservar com até {_options.MaxDaysAhead} dias de antecedência.");

        // Com SQLite, a transação por omissão é "BEGIN IMMEDIATE": obtém logo o lock de escrita,
        // por isso a verificação de capacidade e a inserção não podem ser intercaladas por outro pedido.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var resource = await db.Resources.FirstOrDefaultAsync(r => r.Id == resourceId, ct);
        if (resource is null)
            return ReservationResult.NotFound("Recurso não encontrado.");

        var activeCount = await db.Reservations.CountAsync(
            r => r.UserId == userId && r.CancelledAt == null && r.EndUtc > now, ct);
        if (activeCount >= _options.MaxActiveReservationsPerUser)
        {
            return ReservationResult.Invalid(
                $"Já tens {_options.MaxActiveReservationsPerUser} reservas ativas, que é o máximo permitido.");
        }

        var overlapping = await ActiveOverlapping(resourceId, startUtc, endUtc)
            .AsNoTracking()
            .Select(r => new { r.UserId, r.StartUtc, r.EndUtc })
            .ToListAsync(ct);

        if (overlapping.Any(r => r.UserId == userId))
            return ReservationResult.Invalid("Já tens uma reserva deste recurso que se sobrepõe a este horário.");

        // Varrimento sobre as reservas sobrepostas (recortadas a [startUtc, endUtc)): o recurso está cheio
        // onde o número de reservas em simultâneo já chega à capacidade.
        var segments = Occupancy.Segments(
            overlapping.Select(r => new TimePeriod(r.StartUtc, r.EndUtc)), startUtc, endUtc);
        var conflicts = Occupancy.FullPeriods(segments, resource.Capacity);

        if (conflicts.Count > 0)
        {
            return new ReservationResult(
                ReservationOutcome.Conflict,
                Error: "Não há disponibilidade em todo o horário escolhido.",
                Conflicts: conflicts.Select(p => new PeriodDto(p.StartUtc, p.EndUtc)).ToList());
        }

        var reservation = new Reservation
        {
            ResourceId = resource.Id,
            Resource = resource,
            UserId = userId,
            StartUtc = startUtc,
            EndUtc = endUtc,
            CreatedAt = now,
        };

        db.Reservations.Add(reservation);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ReservationResult.Ok(reservation);
    }

    /// <summary>
    /// Cancela uma reserva ativa do próprio utilizador, se ainda não tiver começado. Reservas de outros
    /// utilizadores são tratadas como inexistentes (NotFound).
    /// </summary>
    public async Task<ReservationResult> CancelAsync(int userId, int reservationId, CancellationToken ct = default)
    {
        // O dono faz parte da própria consulta: id inexistente, reserva já cancelada ou reserva de outra pessoa
        // dão todos o mesmo "não encontrada", para a resposta não revelar que existem reservas de outros.
        var reservation = await db.Reservations
            .Include(r => r.Resource)
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.UserId == userId && r.CancelledAt == null, ct);

        if (reservation is null)
            return ReservationResult.NotFound("Reserva não encontrada.");

        var now = UtcNow;
        if (reservation.StartUtc <= now)
            return ReservationResult.Invalid("Não é possível cancelar uma reserva que já começou.");

        reservation.CancelledAt = now;
        await db.SaveChangesAsync(ct);

        return ReservationResult.Ok(reservation);
    }

    public static ReservationDto ToDto(Reservation r, DateTime nowUtc) => new(
        r.Id,
        r.ResourceId,
        r.Resource.Name,
        r.StartUtc,
        r.EndUtc,
        r.CreatedAt,
        r.CancelledAt,
        r.CancelledAt is not null ? "cancelled" : r.EndUtc <= nowUtc ? "past" : "active");

    /// <summary>"15 minutos", "1 hora", "4 horas", "90 minutos".</summary>
    private static string DescribeMinutes(int minutes) => minutes switch
    {
        60 => "1 hora",
        _ when minutes % 60 == 0 => $"{minutes / 60} horas",
        1 => "1 minuto",
        _ => $"{minutes} minutos",
    };

    private IQueryable<Reservation> ActiveOverlapping(int resourceId, DateTime fromUtc, DateTime toUtc) =>
        db.Reservations.Where(r =>
            r.ResourceId == resourceId
            && r.CancelledAt == null
            && r.StartUtc < toUtc
            && fromUtc < r.EndUtc);
}
