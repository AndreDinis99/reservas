using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Reservas.Api.Models;

namespace Reservas.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // O SQLite não guarda o "Kind" das datas: todas as datas são UTC, por isso
        // normalizamos ao escrever e marcamos como UTC ao ler.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.Property(u => u.Username).HasMaxLength(50).IsRequired();
            e.HasIndex(u => u.Username).IsUnique();
            e.Property(u => u.PinHash).IsRequired();
            // Carimbo das sessões: 32 carateres hexadecimais; obrigatório, porque um carimbo vazio não pode validar cookies.
            e.Property(u => u.SessionStamp).HasMaxLength(64).IsRequired();
        });

        modelBuilder.Entity<Resource>(e =>
        {
            e.Property(r => r.Name).HasMaxLength(100).IsRequired();
            e.Property(r => r.Description).HasMaxLength(500);
            e.Property(r => r.Location).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("CK_Resources_Capacity", "\"Capacity\" >= 1"));
        });

        modelBuilder.Entity<Reservation>(e =>
        {
            e.HasOne(r => r.Resource)
                .WithMany(r => r.Reservations)
                .HasForeignKey(r => r.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.User)
                .WithMany(u => u.Reservations)
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(r => new { r.ResourceId, r.StartUtc, r.EndUtc });
            e.HasIndex(r => new { r.UserId, r.StartUtc });
            e.ToTable(t => t.HasCheckConstraint("CK_Reservations_Range", "\"EndUtc\" > \"StartUtc\""));
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v.Value : v.Value.ToUniversalTime()) : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
