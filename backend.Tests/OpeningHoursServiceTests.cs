using Reservas.Api.Options;
using Reservas.Api.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace Reservas.Api.Tests;

public class OpeningHoursServiceTests
{
    private readonly OpeningHoursService _hours = new(MsOptions.Create(new BookingOptions()));

    private static DateTime Utc(int y, int m, int d, int h, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(2027, 1, 15, 8, 20)]   // inverno: UTC = hora local
    [InlineData(2027, 7, 2, 7, 19)]    // verão: UTC = hora local - 1
    [InlineData(2027, 3, 28, 7, 19)]   // dia de entrada na hora de verão (01:00 UTC)
    [InlineData(2027, 10, 31, 8, 20)]  // dia de saída da hora de verão (01:00 UTC)
    public void GetOpeningHours_ConvertsLocalHoursToUtc(int y, int m, int d, int openUtcHour, int closeUtcHour)
    {
        var hours = _hours.GetOpeningHours(new DateOnly(y, m, d));

        Assert.Equal(Utc(y, m, d, openUtcHour), hours.OpenUtc);
        Assert.Equal(Utc(y, m, d, closeUtcHour), hours.CloseUtc);
        Assert.Equal(DateTimeKind.Utc, hours.OpenUtc.Kind);
    }

    [Fact]
    public void GetOpeningHours_OpenTimeInDstGap_MovesToFirstValidMinute()
    {
        // Em Lisboa, a 28/03/2027 as 01:00 passam a 02:00: 01:30 não existe.
        var hours = new OpeningHoursService(MsOptions.Create(new BookingOptions { OpenTime = new TimeOnly(1, 30) }));

        var day = hours.GetOpeningHours(new DateOnly(2027, 3, 28));

        Assert.Equal(Utc(2027, 3, 28, 1), day.OpenUtc); // 02:00 local (hora de verão)
    }

    [Theory]
    [InlineData(9, 10, 10, 47)]  // minutos arbitrários
    [InlineData(8, 0, 12, 0)]    // começa à abertura
    [InlineData(16, 0, 20, 0)]   // acaba ao fecho
    public void ValidateWithinOpeningHours_InsideHours_ReturnsNull(int sh, int sm, int eh, int em)
    {
        Assert.Null(_hours.ValidateWithinOpeningHours(Utc(2027, 1, 15, sh, sm), Utc(2027, 1, 15, eh, em)));
    }

    [Theory]
    [InlineData(7, 50, 8, 30)]   // começa antes da abertura
    [InlineData(19, 30, 20, 10)] // acaba depois do fecho
    [InlineData(7, 0, 7, 59)]    // todo antes da abertura
    public void ValidateWithinOpeningHours_OutsideHours_ReturnsError(int sh, int sm, int eh, int em)
    {
        Assert.NotNull(_hours.ValidateWithinOpeningHours(Utc(2027, 1, 15, sh, sm), Utc(2027, 1, 15, eh, em)));
    }

    [Fact]
    public void ValidateWithinOpeningHours_AcrossMidnight_ReturnsError()
    {
        Assert.NotNull(_hours.ValidateWithinOpeningHours(Utc(2027, 1, 15, 19), Utc(2027, 1, 16, 9)));
    }

    [Fact]
    public void ValidateWithinOpeningHours_Summer_UsesSummerOffset()
    {
        // 08:00–09:00 local em julho = 07:00–08:00 UTC; 08:00 UTC = 09:00 local.
        Assert.Null(_hours.ValidateWithinOpeningHours(Utc(2027, 7, 2, 7), Utc(2027, 7, 2, 8)));
        Assert.NotNull(_hours.ValidateWithinOpeningHours(Utc(2027, 7, 2, 6, 59), Utc(2027, 7, 2, 8)));
        Assert.NotNull(_hours.ValidateWithinOpeningHours(Utc(2027, 7, 2, 18), Utc(2027, 7, 2, 19, 1)));
    }
}
