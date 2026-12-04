namespace Reservas.Api.Models;

public class Reservation
{
    public int Id { get; set; }

    public int ResourceId { get; set; }
    public Resource Resource { get; set; } = null!;

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public DateTime StartUtc { get; set; }

    public DateTime EndUtc { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Preenchido quando a reserva é cancelada (soft delete).</summary>
    public DateTime? CancelledAt { get; set; }
}
