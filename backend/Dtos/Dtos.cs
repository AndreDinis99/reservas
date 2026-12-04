namespace Reservas.Api.Dtos;

public record LoginRequest(string? Username, string? Pin);

public record UserDto(int Id, string Username);

/// <summary>Resposta do login. <c>Created</c> indica que a conta foi criada agora (PIN definido).</summary>
public record LoginResponse(int Id, string Username, bool Created);

public record ResourceDto(int Id, string Name, string? Description, string? Location, int Capacity);

/// <summary>Período [Start, End) em UTC.</summary>
public record PeriodDto(DateTime Start, DateTime End);

/// <summary>Período [Start, End) em UTC com <c>Used</c> unidades reservadas (constante em todo o período).</summary>
public record BusyPeriodDto(DateTime Start, DateTime End, int Used, int Available);

/// <summary>Uma reserva ativa do utilizador autenticado, no dia pedido. Datas em UTC.</summary>
public record MyPeriodDto(int Id, DateTime Start, DateTime End);

/// <summary>Disponibilidade de um recurso num dia (hora local). Datas em UTC.</summary>
public record AvailabilityDto(
    DateOnly Date,
    DateTime Open,
    DateTime Close,
    int Capacity,
    int MinDurationMinutes,
    int MaxDurationMinutes,
    int MaxDaysAhead,
    IReadOnlyList<BusyPeriodDto> Busy,
    IReadOnlyList<MyPeriodDto> Mine);

public record CreateReservationRequest(int ResourceId, DateTimeOffset Start, DateTimeOffset End);

/// <summary>Status: "active", "past" ou "cancelled". Datas em UTC.</summary>
public record ReservationDto(
    int Id,
    int ResourceId,
    string ResourceName,
    DateTime Start,
    DateTime End,
    DateTime CreatedAt,
    DateTime? CancelledAt,
    string Status);
