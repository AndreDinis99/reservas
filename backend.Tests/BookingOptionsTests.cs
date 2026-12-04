using Reservas.Api.Options;

namespace Reservas.Api.Tests;

public class BookingOptionsTests
{
    [Fact]
    public void Defaults_AreValid()
    {
        Assert.True(new BookingOptions().IsValid());
    }

    [Fact]
    public void MaxEqualToOpenDay_IsValid()
    {
        Assert.True(new BookingOptions { MaxDurationMinutes = 12 * 60 }.IsValid());
    }

    [Theory]
    [InlineData(0, 240)]          // mínimo tem de ser > 0
    [InlineData(60, 30)]          // mínimo > máximo
    [InlineData(15, 12 * 60 + 1)] // máximo maior do que o dia aberto (08:00–20:00)
    public void InvalidDurations_AreInvalid(int min, int max)
    {
        Assert.False(new BookingOptions { MinDurationMinutes = min, MaxDurationMinutes = max }.IsValid());
    }

    [Fact]
    public void UnknownTimeZone_IsInvalid()
    {
        Assert.False(new BookingOptions { TimeZone = "Europa/Nenhures" }.IsValid());
    }

    [Fact]
    public void CloseBeforeOpen_IsInvalid()
    {
        Assert.False(new BookingOptions { OpenTime = new TimeOnly(20, 0), CloseTime = new TimeOnly(8, 0) }.IsValid());
    }
}
