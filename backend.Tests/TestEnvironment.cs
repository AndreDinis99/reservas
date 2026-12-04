using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Reservas.Api.Data;
using Reservas.Api.Models;
using Reservas.Api.Options;
using Reservas.Api.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace Reservas.Api.Tests;

public sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Base de dados SQLite em memória + serviços configurados com as opções por omissão.</summary>
public sealed class TestEnvironment : IDisposable
{
    // 1 de julho de 2027, 07:00 em Lisboa (UTC+1).
    public static readonly DateTimeOffset DefaultNow = new(2027, 7, 1, 6, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;

    public TestEnvironment(BookingOptions? options = null)
    {
        Options = options ?? new BookingOptions();
        Time = new FakeTimeProvider(DefaultNow);
        Hours = new OpeningHoursService(MsOptions.Create(Options));

        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        Db.Database.EnsureCreated();

        Service = new ReservationService(Db, Hours, MsOptions.Create(Options), Time);
    }

    public BookingOptions Options { get; }
    public FakeTimeProvider Time { get; }
    public OpeningHoursService Hours { get; }
    public AppDbContext Db { get; }
    public ReservationService Service { get; }

    /// <summary>Converte uma hora local (fuso configurado) para UTC.</summary>
    public DateTime Local(int year, int month, int day, int hour, int minute = 0) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, month, day, hour, minute, 0), Hours.Zone);

    public User AddUser(string username)
    {
        var user = new User { Username = username, PinHash = "x", CreatedAt = DefaultNow.UtcDateTime };
        Db.Users.Add(user);
        Db.SaveChanges();
        return user;
    }

    public Resource AddResource(string name, int capacity)
    {
        var resource = new Resource { Name = name, Capacity = capacity };
        Db.Resources.Add(resource);
        Db.SaveChanges();
        return resource;
    }

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }
}
