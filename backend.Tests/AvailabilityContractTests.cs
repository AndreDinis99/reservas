using System.Text.Json;

namespace Reservas.Api.Tests;

/// <summary>Confirma o formato JSON de /availability (as mesmas opções "Web" da Minimal API).</summary>
public class AvailabilityContractTests : IDisposable
{
    private readonly TestEnvironment _env = new();

    public void Dispose() => _env.Dispose();

    [Fact]
    public async Task Availability_SerializesWithContractShape()
    {
        var resource = _env.AddResource("Projetor", capacity: 2);
        var a = _env.AddUser("a");
        var b = _env.AddUser("b");
        var mine = await _env.Service.CreateAsync(a.Id, resource.Id, _env.Local(2027, 7, 2, 9, 10), _env.Local(2027, 7, 2, 10, 47));
        await _env.Service.CreateAsync(b.Id, resource.Id, _env.Local(2027, 7, 2, 10), _env.Local(2027, 7, 2, 11));

        var availability = await _env.Service.GetAvailabilityAsync(resource.Id, new DateOnly(2027, 7, 2), a.Id);
        var json = JsonSerializer.Serialize(availability, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(
            "{\"date\":\"2027-07-02\",\"open\":\"2027-07-02T07:00:00Z\",\"close\":\"2027-07-02T19:00:00Z\"," +
            "\"capacity\":2,\"minDurationMinutes\":15,\"maxDurationMinutes\":240,\"maxDaysAhead\":30," +
            "\"busy\":[" +
            "{\"start\":\"2027-07-02T08:10:00Z\",\"end\":\"2027-07-02T09:00:00Z\",\"used\":1,\"available\":1}," +
            "{\"start\":\"2027-07-02T09:00:00Z\",\"end\":\"2027-07-02T09:47:00Z\",\"used\":2,\"available\":0}," +
            "{\"start\":\"2027-07-02T09:47:00Z\",\"end\":\"2027-07-02T10:00:00Z\",\"used\":1,\"available\":1}]," +
            $"\"mine\":[{{\"id\":{mine.Reservation!.Id},\"start\":\"2027-07-02T08:10:00Z\",\"end\":\"2027-07-02T09:47:00Z\"}}]}}",
            json);
    }
}
