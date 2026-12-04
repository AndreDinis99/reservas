using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Reservas.Api.Data;
using Reservas.Api.Dtos;
using Reservas.Api.Extensions;
using Reservas.Api.Services;

namespace Reservas.Api.Endpoints;

public static class ResourceEndpoints
{
    public static IEndpointRouteBuilder MapResourceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/resources").RequireAuthorization();

        group.MapGet("/", async (AppDbContext db, CancellationToken ct) =>
            await db.Resources
                .AsNoTracking()
                .OrderBy(r => r.Name)
                .Select(r => new ResourceDto(r.Id, r.Name, r.Description, r.Location, r.Capacity))
                .ToListAsync(ct));

        group.MapGet("/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var resource = await db.Resources
                .AsNoTracking()
                .Where(r => r.Id == id)
                .Select(r => new ResourceDto(r.Id, r.Name, r.Description, r.Location, r.Capacity))
                .FirstOrDefaultAsync(ct);

            return resource is null ? ResourceNotFound() : Results.Ok(resource);
        });

        // GET /api/resources/{id}/availability?date=2026-12-04
        group.MapGet("/{id:int}/availability", async (
            int id,
            DateOnly date,
            ClaimsPrincipal principal,
            ReservationService reservations,
            CancellationToken ct) =>
        {
            var availability = await reservations.GetAvailabilityAsync(id, date, principal.GetUserId(), ct);
            return availability is null ? ResourceNotFound() : Results.Ok(availability);
        });

        return app;
    }

    private static IResult ResourceNotFound() =>
        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Não encontrado", detail: "Recurso não encontrado.");
}
