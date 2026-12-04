namespace Reservas.Api.Models;

public class Resource
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public string? Location { get; set; }

    /// <summary>Número de unidades que podem ser reservadas ao mesmo tempo (≥ 1).</summary>
    public int Capacity { get; set; } = 1;

    public List<Reservation> Reservations { get; set; } = [];
}
