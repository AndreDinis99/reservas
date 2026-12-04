using Microsoft.EntityFrameworkCore;
using Reservas.Api.Dtos;
using Reservas.Api.Models;
using Reservas.Api.Options;
using Reservas.Api.Services;

namespace Reservas.Api.Tests;

public class ReservationServiceTests : IDisposable
{
    private static readonly DateOnly Tomorrow = new(2027, 7, 2);

    private readonly TestEnvironment _env = new();

    public void Dispose() => _env.Dispose();

    // Amanhã (2 de julho de 2027), hora local de Lisboa.
    private DateTime At(int hour, int minute = 0) => _env.Local(2027, 7, 2, hour, minute);

    // ---------- Duração e precisão ----------

    [Theory]
    [InlineData(9, 10, 10, 47)]  // minutos arbitrários
    [InlineData(9, 0, 13, 0)]    // exatamente 240 min
    [InlineData(9, 0, 9, 15)]    // exatamente 15 min
    [InlineData(8, 0, 8, 15)]    // à abertura
    [InlineData(19, 45, 20, 0)]  // ao fecho
    public async Task Create_ValidMinuteRanges_Succeed(int sh, int sm, int eh, int em)
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        var result = await _env.Service.CreateAsync(a.Id, resource.Id, At(sh, sm), At(eh, em));

        Assert.Equal(ReservationOutcome.Ok, result.Outcome);
        Assert.Equal(At(sh, sm), result.Reservation!.StartUtc);
        Assert.Equal(At(eh, em), result.Reservation.EndUtc);
    }

    [Theory]
    [InlineData(9, 0, 13, 1)]    // 241 min
    [InlineData(9, 0, 9, 14)]    // 14 min
    [InlineData(10, 0, 10, 0)]   // duração zero
    [InlineData(10, 0, 9, 0)]    // fim antes do início
    [InlineData(7, 50, 8, 30)]   // começa antes da abertura
    [InlineData(19, 30, 20, 10)] // acaba depois do fecho
    public async Task Create_InvalidRanges_AreInvalid(int sh, int sm, int eh, int em)
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        var result = await _env.Service.CreateAsync(a.Id, resource.Id, At(sh, sm), At(eh, em));

        Assert.Equal(ReservationOutcome.Invalid, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task Create_AcrossMidnight_IsInvalid()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var options = new BookingOptions { OpenTime = new TimeOnly(0, 0), CloseTime = new TimeOnly(23, 59) };
        using var env = new TestEnvironment(options);
        var r = env.AddResource("Sala", capacity: 1);
        var u = env.AddUser("a");

        // Com o horário por omissão e com um horário de quase 24h: 23:30–00:30 nunca é aceite.
        var result = await _env.Service.CreateAsync(a.Id, resource.Id, At(23, 30), _env.Local(2027, 7, 3, 0, 30));
        var result24 = await env.Service.CreateAsync(u.Id, r.Id, env.Local(2027, 7, 2, 23, 30), env.Local(2027, 7, 3, 0, 30));

        Assert.Equal(ReservationOutcome.Invalid, result.Outcome);
        Assert.Equal(ReservationOutcome.Invalid, result24.Outcome);
    }

    [Fact]
    public async Task Create_WithSecondsOrMilliseconds_IsInvalid()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        var seconds = await _env.Service.CreateAsync(a.Id, resource.Id, At(9).AddSeconds(30), At(10));
        var millis = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10).AddMilliseconds(1));

        Assert.Equal(ReservationOutcome.Invalid, seconds.Outcome);
        Assert.Equal(ReservationOutcome.Invalid, millis.Outcome);
        Assert.Contains("ao minuto", seconds.Error);
    }

    [Fact]
    public async Task Create_WinterDay_UsesWinterOffset()
    {
        // Em janeiro, 08:00 local = 08:00 UTC; 07:30 UTC está fora do horário.
        var options = new BookingOptions { MaxDaysAhead = 365 };
        using var env = new TestEnvironment(options);
        var resource = env.AddResource("Sala", capacity: 1);
        var a = env.AddUser("a");
        DateTime Utc(int h, int m = 0) => new(2028, 1, 14, h, m, 0, DateTimeKind.Utc);

        Assert.Equal(ReservationOutcome.Invalid, (await env.Service.CreateAsync(a.Id, resource.Id, Utc(7, 30), Utc(8, 30))).Outcome);
        Assert.Equal(ReservationOutcome.Ok, (await env.Service.CreateAsync(a.Id, resource.Id, Utc(8), Utc(9))).Outcome);
        Assert.Equal(ReservationOutcome.Ok, (await env.Service.CreateAsync(a.Id, resource.Id, Utc(19), Utc(20))).Outcome);
    }

    // ---------- Capacidade ----------

    [Fact]
    public async Task Create_UpToCapacity_Succeeds_ThenConflicts()
    {
        var resource = _env.AddResource("Projetor", capacity: 2);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var c = _env.AddUser("c");

        var r1 = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        var r2 = await _env.Service.CreateAsync(b.Id, resource.Id, At(9), At(10));
        var r3 = await _env.Service.CreateAsync(c.Id, resource.Id, At(9), At(10));

        Assert.Equal(ReservationOutcome.Ok, r1.Outcome);
        Assert.Equal(ReservationOutcome.Ok, r2.Outcome);
        Assert.Equal(ReservationOutcome.Conflict, r3.Outcome);
        Assert.Equal([new PeriodDto(At(9), At(10))], r3.Conflicts);
    }

    [Fact]
    public async Task Create_Capacity2_ArbitraryIntervals_ConflictOnlyWhereFull()
    {
        // MinDurationMinutes = 5 para poder pedir 09:45–09:50.
        using var env = new TestEnvironment(new BookingOptions { MinDurationMinutes = 5 });
        var resource = env.AddResource("Projetor", capacity: 2);
        var a = env.AddUser("a");
        var b = env.AddUser("b");
        var c = env.AddUser("c");
        DateTime T(int h, int m = 0) => env.Local(2027, 7, 2, h, m);

        Assert.Equal(ReservationOutcome.Ok, (await env.Service.CreateAsync(a.Id, resource.Id, T(9), T(10))).Outcome);
        Assert.Equal(ReservationOutcome.Ok, (await env.Service.CreateAsync(b.Id, resource.Id, T(9, 30), T(11))).Outcome);

        var inside = await env.Service.CreateAsync(c.Id, resource.Id, T(9, 45), T(9, 50));
        Assert.Equal(ReservationOutcome.Conflict, inside.Outcome);
        Assert.Equal([new PeriodDto(T(9, 45), T(9, 50))], inside.Conflicts);

        var afterFirstEnds = await env.Service.CreateAsync(c.Id, resource.Id, T(10), T(10, 30));
        Assert.Equal(ReservationOutcome.Ok, afterFirstEnds.Outcome);

        var adjacentBefore = await env.Service.CreateAsync(c.Id, resource.Id, T(8, 30), T(9));
        Assert.Equal(ReservationOutcome.Ok, adjacentBefore.Outcome);
    }

    [Fact]
    public async Task Create_Capacity2_DefaultOptions_ConflictIsClippedToRequest()
    {
        var resource = _env.AddResource("Projetor", capacity: 2);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var c = _env.AddUser("c");
        await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        await _env.Service.CreateAsync(b.Id, resource.Id, At(9, 30), At(11));

        var result = await _env.Service.CreateAsync(c.Id, resource.Id, At(9, 45), At(10, 15));

        Assert.Equal(ReservationOutcome.Conflict, result.Outcome);
        Assert.Equal([new PeriodDto(At(9, 45), At(10))], result.Conflicts);
    }

    [Fact]
    public async Task Create_Capacity1_OverlappingTwoReservations_ReturnsTwoConflicts()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(9, 30));
        await _env.Service.CreateAsync(a.Id, resource.Id, At(10), At(10, 30));

        var result = await _env.Service.CreateAsync(b.Id, resource.Id, At(9, 15), At(10, 17));

        Assert.Equal(ReservationOutcome.Conflict, result.Outcome);
        Assert.Equal(
            [new PeriodDto(At(9, 15), At(9, 30)), new PeriodDto(At(10), At(10, 17))],
            result.Conflicts);
    }

    [Fact]
    public async Task Create_Capacity1_AdjacentIsAllowed()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var c = _env.AddUser("c");
        await _env.Service.CreateAsync(a.Id, resource.Id, At(9, 10), At(10, 47));

        Assert.Equal(ReservationOutcome.Ok, (await _env.Service.CreateAsync(b.Id, resource.Id, At(10, 47), At(11, 3))).Outcome);
        Assert.Equal(ReservationOutcome.Ok, (await _env.Service.CreateAsync(b.Id, resource.Id, At(8, 50), At(9, 10))).Outcome);

        var oneMinuteOverlap = await _env.Service.CreateAsync(c.Id, resource.Id, At(10, 46), At(11, 3));
        Assert.Equal(ReservationOutcome.Conflict, oneMinuteOverlap.Outcome);
        Assert.Equal([new PeriodDto(At(10, 46), At(11, 3))], oneMinuteOverlap.Conflicts);
    }

    [Fact]
    public async Task Create_CancelledReservations_DoNotCount()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");

        var first = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        var cancel = await _env.Service.CancelAsync(a.Id, first.Reservation!.Id);
        var second = await _env.Service.CreateAsync(b.Id, resource.Id, At(9, 20), At(9, 40));

        Assert.Equal(ReservationOutcome.Ok, cancel.Outcome);
        Assert.Equal(ReservationOutcome.Ok, second.Outcome);
    }

    [Fact]
    public async Task Create_SameUserOverlappingSameResource_IsInvalid()
    {
        var resource = _env.AddResource("Portáteis", capacity: 5);
        var a = _env.AddUser("a");

        await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        var again = await _env.Service.CreateAsync(a.Id, resource.Id, At(9, 59), At(11));
        var adjacent = await _env.Service.CreateAsync(a.Id, resource.Id, At(10), At(11));

        Assert.Equal(ReservationOutcome.Invalid, again.Outcome);
        Assert.Equal(ReservationOutcome.Ok, adjacent.Outcome);
    }

    // ---------- Limites de tempo e de quantidade ----------

    [Fact]
    public async Task Create_InPast_IsInvalid()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        _env.Time.Now = new DateTimeOffset(At(9, 15));

        var started = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        var exactlyNow = await _env.Service.CreateAsync(a.Id, resource.Id, At(9, 15), At(10));
        var later = await _env.Service.CreateAsync(a.Id, resource.Id, At(9, 16), At(10));

        Assert.Equal(ReservationOutcome.Invalid, started.Outcome);
        Assert.Equal(ReservationOutcome.Invalid, exactlyNow.Outcome);
        Assert.Equal(ReservationOutcome.Ok, later.Outcome);
    }

    [Fact]
    public async Task Create_TooFarAhead_IsInvalid()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        var ok = await _env.Service.CreateAsync(a.Id, resource.Id, _env.Local(2027, 7, 31, 19, 10), _env.Local(2027, 7, 31, 20));
        var tooFar = await _env.Service.CreateAsync(a.Id, resource.Id, _env.Local(2027, 8, 1, 8), _env.Local(2027, 8, 1, 8, 20));

        Assert.Equal(ReservationOutcome.Ok, ok.Outcome);
        Assert.Equal(ReservationOutcome.Invalid, tooFar.Outcome);
    }

    [Fact]
    public async Task Create_MoreThanMaxActive_IsInvalid()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        for (var i = 0; i < _env.Options.MaxActiveReservationsPerUser; i++)
        {
            var ok = await _env.Service.CreateAsync(a.Id, resource.Id, At(9 + i, 5), At(9 + i, 40));
            Assert.Equal(ReservationOutcome.Ok, ok.Outcome);
        }

        var extra = await _env.Service.CreateAsync(a.Id, resource.Id, At(18), At(19));
        Assert.Equal(ReservationOutcome.Invalid, extra.Outcome);
    }

    [Fact]
    public async Task Create_UnknownResource_IsNotFound()
    {
        var a = _env.AddUser("a");

        var result = await _env.Service.CreateAsync(a.Id, 999, At(9), At(10));

        Assert.Equal(ReservationOutcome.NotFound, result.Outcome);
    }

    // ---------- Cancelamento ----------

    // Privacidade: cancelar a reserva de outra pessoa dá "não encontrada" (como um id inexistente), não revela
    // que a reserva existe, e a reserva continua ativa.
    [Fact]
    public async Task Cancel_OtherUsersReservation_IsNotFound_AndStaysActive()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var created = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));

        var result = await _env.Service.CancelAsync(b.Id, created.Reservation!.Id);

        Assert.Equal(ReservationOutcome.NotFound, result.Outcome);
        Assert.Equal("Reserva não encontrada.", result.Error);
        var stored = await _env.Db.Reservations.AsNoTracking().SingleAsync(r => r.Id == created.Reservation.Id);
        Assert.Null(stored.CancelledAt);
    }

    // Id inexistente, reserva de outro e reserva já cancelada devolvem exatamente o mesmo erro.
    [Fact]
    public async Task Cancel_UnknownOthersAndCancelled_AllReturnSameNotFound()
    {
        var resource = _env.AddResource("Sala", capacity: 2);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var mine = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        var others = await _env.Service.CreateAsync(b.Id, resource.Id, At(9), At(10));
        await _env.Service.CancelAsync(a.Id, mine.Reservation!.Id);

        var unknown = await _env.Service.CancelAsync(a.Id, 9999);
        var ofOther = await _env.Service.CancelAsync(a.Id, others.Reservation!.Id);
        var cancelled = await _env.Service.CancelAsync(a.Id, mine.Reservation.Id);

        Assert.All(new[] { unknown, ofOther, cancelled }, r =>
        {
            Assert.Equal(ReservationOutcome.NotFound, r.Outcome);
            Assert.Equal("Reserva não encontrada.", r.Error);
        });
    }

    [Fact]
    public async Task Cancel_AlreadyStarted_IsInvalid_AndTwice_IsNotFound()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var r1 = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        var r2 = await _env.Service.CreateAsync(a.Id, resource.Id, At(11), At(12));

        Assert.Equal(ReservationOutcome.Ok, (await _env.Service.CancelAsync(a.Id, r2.Reservation!.Id)).Outcome);
        Assert.Equal(ReservationOutcome.NotFound, (await _env.Service.CancelAsync(a.Id, r2.Reservation!.Id)).Outcome);

        _env.Time.Now = new DateTimeOffset(At(9, 15));
        Assert.Equal(ReservationOutcome.Invalid, (await _env.Service.CancelAsync(a.Id, r1.Reservation!.Id)).Outcome);
    }

    // ---------- Disponibilidade ----------

    [Fact]
    public async Task GetAvailability_ReturnsHoursLimitsBusySegmentsAndMine()
    {
        var resource = _env.AddResource("Projetor", capacity: 3);
        var other = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var c = _env.AddUser("c");

        var mine = await _env.Service.CreateAsync(a.Id, resource.Id, At(9), At(10));
        await _env.Service.CreateAsync(b.Id, resource.Id, At(9, 30), At(11));
        await _env.Service.CreateAsync(c.Id, resource.Id, At(10), At(10, 30));
        var cancelled = await _env.Service.CreateAsync(a.Id, resource.Id, At(12), At(13));
        await _env.Service.CancelAsync(a.Id, cancelled.Reservation!.Id);
        await _env.Service.CreateAsync(a.Id, other.Id, At(14), At(15));                                        // outro recurso
        await _env.Service.CreateAsync(a.Id, resource.Id, _env.Local(2027, 7, 3, 9), _env.Local(2027, 7, 3, 10)); // outro dia

        var availability = await _env.Service.GetAvailabilityAsync(resource.Id, Tomorrow, a.Id);

        Assert.NotNull(availability);
        Assert.Equal(Tomorrow, availability.Date);
        Assert.Equal(At(8), availability.Open);
        Assert.Equal(At(20), availability.Close);
        Assert.Equal(3, availability.Capacity);
        Assert.Equal(15, availability.MinDurationMinutes);
        Assert.Equal(240, availability.MaxDurationMinutes);
        Assert.Equal(30, availability.MaxDaysAhead);

        // 09:30–10:00 (a, b) e 10:00–10:30 (b, c) têm o mesmo "used" e são fundidos.
        Assert.Equal(
        [
            new BusyPeriodDto(At(9), At(9, 30), 1, 2),
            new BusyPeriodDto(At(9, 30), At(10, 30), 2, 1),
            new BusyPeriodDto(At(10, 30), At(11), 1, 2),
        ], availability.Busy);

        Assert.Equal([new MyPeriodDto(mine.Reservation!.Id, At(9), At(10))], availability.Mine);
    }

    [Fact]
    public async Task GetAvailability_FullPeriods_HaveZeroAvailable_AndMineIsOnlyForUser()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        await _env.Service.CreateAsync(a.Id, resource.Id, At(9, 10), At(10, 47));

        var forB = await _env.Service.GetAvailabilityAsync(resource.Id, Tomorrow, b.Id);

        Assert.NotNull(forB);
        Assert.Equal([new BusyPeriodDto(At(9, 10), At(10, 47), 1, 0)], forB.Busy);
        Assert.Empty(forB.Mine);
    }

    [Fact]
    public async Task GetAvailability_ClipsReservationsToOpeningHours()
    {
        var resource = _env.AddResource("Sala", capacity: 2);
        var a = _env.AddUser("a");
        // Inserida diretamente (fora das regras), para confirmar o recorte ao horário do dia.
        _env.Db.Reservations.Add(new Reservation
        {
            ResourceId = resource.Id,
            UserId = a.Id,
            StartUtc = At(7),
            EndUtc = At(8, 30),
            CreatedAt = TestEnvironment.DefaultNow.UtcDateTime,
        });
        await _env.Db.SaveChangesAsync();

        var availability = await _env.Service.GetAvailabilityAsync(resource.Id, Tomorrow, a.Id);

        Assert.NotNull(availability);
        Assert.Equal([new BusyPeriodDto(At(8), At(8, 30), 1, 1)], availability.Busy);
    }

    [Fact]
    public async Task GetAvailability_EmptyDay_HasNoBusyPeriods()
    {
        var resource = _env.AddResource("Sala", capacity: 1);
        var a = _env.AddUser("a");

        var availability = await _env.Service.GetAvailabilityAsync(resource.Id, Tomorrow, a.Id);

        Assert.NotNull(availability);
        Assert.Empty(availability.Busy);
        Assert.Empty(availability.Mine);
    }

    [Fact]
    public async Task GetAvailability_UnknownResource_ReturnsNull()
    {
        Assert.Null(await _env.Service.GetAvailabilityAsync(999, Tomorrow, 1));
    }
}
