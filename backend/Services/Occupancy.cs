namespace Reservas.Api.Services;

/// <summary>Período [StartUtc, EndUtc) com <see cref="Count"/> reservas em simultâneo.</summary>
public record OccupancySegment(DateTime StartUtc, DateTime EndUtc, int Count);

/// <summary>Período [StartUtc, EndUtc) em UTC.</summary>
public record TimePeriod(DateTime StartUtc, DateTime EndUtc);

/// <summary>Cálculo da ocupação de um recurso ao longo do tempo (varrimento sobre inícios e fins).</summary>
public static class Occupancy
{
    /// <summary>
    /// Parte [fromUtc, toUtc) em segmentos com um número constante de intervalos sobrepostos.
    /// Os intervalos são recortados a [fromUtc, toUtc); os encostados não se sobrepõem.
    /// Só devolve segmentos com Count &gt; 0, ordenados, e funde os contíguos com o mesmo Count.
    /// </summary>
    public static IReadOnlyList<OccupancySegment> Segments(
        IEnumerable<TimePeriod> intervals, DateTime fromUtc, DateTime toUtc)
    {
        // Variação do número de reservas em cada instante. Somar os deltas no mesmo instante
        // faz com que um fim e um início encostados se anulem (intervalos semiabertos).
        var events = new SortedDictionary<DateTime, int>();
        foreach (var interval in intervals)
        {
            var start = interval.StartUtc > fromUtc ? interval.StartUtc : fromUtc;
            var end = interval.EndUtc < toUtc ? interval.EndUtc : toUtc;
            if (start >= end)
                continue;

            events[start] = events.GetValueOrDefault(start) + 1;
            events[end] = events.GetValueOrDefault(end) - 1;
        }

        var segments = new List<OccupancySegment>();
        var count = 0;
        var previous = fromUtc;

        foreach (var (instant, delta) in events)
        {
            if (count > 0 && previous < instant)
            {
                if (segments.Count > 0 && segments[^1].EndUtc == previous && segments[^1].Count == count)
                    segments[^1] = segments[^1] with { EndUtc = instant };
                else
                    segments.Add(new OccupancySegment(previous, instant, count));
            }

            count += delta;
            previous = instant;
        }

        return segments;
    }

    /// <summary>Períodos (fundidos quando contíguos) em que há pelo menos <paramref name="capacity"/> reservas.</summary>
    public static IReadOnlyList<TimePeriod> FullPeriods(IEnumerable<OccupancySegment> segments, int capacity)
    {
        var periods = new List<TimePeriod>();
        foreach (var segment in segments.Where(s => s.Count >= capacity))
        {
            if (periods.Count > 0 && periods[^1].EndUtc == segment.StartUtc)
                periods[^1] = periods[^1] with { EndUtc = segment.EndUtc };
            else
                periods.Add(new TimePeriod(segment.StartUtc, segment.EndUtc));
        }

        return periods;
    }
}
