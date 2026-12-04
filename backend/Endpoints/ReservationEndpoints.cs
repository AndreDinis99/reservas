using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Reservas.Api.Data;
using Reservas.Api.Dtos;
using Reservas.Api.Extensions;
using Reservas.Api.Services;

namespace Reservas.Api.Endpoints;

public static class ReservationEndpoints
{
    public static IEndpointRouteBuilder MapReservationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reservations").RequireAuthorization();

        group.MapPost("/", async (
            CreateReservationRequest request,
            ClaimsPrincipal principal,
            ReservationService reservations,
            TimeProvider time,
            CancellationToken ct) =>
        {
            var result = await reservations.CreateAsync(
                principal.GetUserId(),
                request.ResourceId,
                request.Start.UtcDateTime,
                request.End.UtcDateTime,
                ct);

            if (result.Outcome != ReservationOutcome.Ok)
                return ToProblem(result);

            var dto = ReservationService.ToDto(result.Reservation!, time.GetUtcNow().UtcDateTime);
            return Results.Created($"/api/reservations/{dto.Id}", dto);
        });

        // GET /api/reservations/mine            -> reservas ativas futuras
        // GET /api/reservations/mine?includePast=true -> todas (incluindo passadas e canceladas)
        group.MapGet("/mine", async (
            bool? includePast,
            ClaimsPrincipal principal,
            AppDbContext db,
            TimeProvider time,
            CancellationToken ct) =>
        {
            var userId = principal.GetUserId();
            var now = time.GetUtcNow().UtcDateTime;

            var query = db.Reservations.AsNoTracking().Include(r => r.Resource).Where(r => r.UserId == userId);
            query = includePast == true
                ? query.OrderByDescending(r => r.StartUtc)
                : query.Where(r => r.CancelledAt == null && r.EndUtc > now).OrderBy(r => r.StartUtc);

            var list = await query.ToListAsync(ct);
            return Results.Ok(list.Select(r => ReservationService.ToDto(r, now)));
        });

        group.MapDelete("/{id:int}", async (
            int id,
            ClaimsPrincipal principal,
            ReservationService reservations,
            CancellationToken ct) =>
        {
            var result = await reservations.CancelAsync(principal.GetUserId(), id, ct);
            return result.Outcome == ReservationOutcome.Ok ? Results.NoContent() : ToProblem(result);
        });

        return app;
    }

    private static IResult ToProblem(ReservationResult result) => result.Outcome switch
    {
        ReservationOutcome.NotFound => Results.Problem(
            statusCode: StatusCodes.Status404NotFound, title: "Não encontrado", detail: result.Error),
        ReservationOutcome.Conflict => Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Sem disponibilidade",
            detail: result.Error,
            extensions: new Dictionary<string, object?> { ["conflicts"] = result.Conflicts }),
        _ => Results.Problem(
            statusCode: StatusCodes.Status400BadRequest, title: "Pedido inválido", detail: result.Error),
    };
}
