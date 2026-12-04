using Reservas.Api.Services;

namespace Reservas.Api.Tests;

public class OccupancyTests
{
    private static DateTime T(int h, int min = 0) => new(2027, 1, 15, h, min, 0, DateTimeKind.Utc);

    private static TimePeriod P(int sh, int sm, int eh, int em) => new(T(sh, sm), T(eh, em));

    [Fact]
    public void Segments_Empty_ReturnsEmpty()
    {
        Assert.Empty(Occupancy.Segments([], T(8), T(20)));
    }

    [Fact]
    public void Segments_OverlappingIntervals_SplitsByCount()
    {
        var segments = Occupancy.Segments([P(9, 0, 10, 0), P(9, 30, 11, 0)], T(8), T(20));

        Assert.Equal(
        [
            new OccupancySegment(T(9), T(9, 30), 1),
            new OccupancySegment(T(9, 30), T(10), 2),
            new OccupancySegment(T(10), T(11), 1),
        ], segments);
    }

    [Fact]
    public void Segments_AdjacentWithSameCount_AreMerged()
    {
        var segments = Occupancy.Segments([P(9, 0, 10, 0), P(10, 0, 10, 45)], T(8), T(20));

        Assert.Equal([new OccupancySegment(T(9), T(10, 45), 1)], segments);
    }

    [Fact]
    public void Segments_ClipsToRange_AndSkipsOutside()
    {
        var segments = Occupancy.Segments([P(7, 0, 9, 0), P(19, 30, 21, 0), P(21, 0, 22, 0)], T(8), T(20));

        Assert.Equal(
        [
            new OccupancySegment(T(8), T(9), 1),
            new OccupancySegment(T(19, 30), T(20), 1),
        ], segments);
    }

    [Fact]
    public void FullPeriods_MergesContiguousFullSegments()
    {
        // Capacidade 2: 09:30–10:00 tem 2, 10:00–10:15 tem 3 -> um único período cheio.
        var segments = Occupancy.Segments([P(9, 0, 10, 15), P(9, 30, 11, 0), P(10, 0, 10, 15)], T(8), T(20));

        Assert.Equal([new TimePeriod(T(9, 30), T(10, 15))], Occupancy.FullPeriods(segments, capacity: 2));
    }
}
