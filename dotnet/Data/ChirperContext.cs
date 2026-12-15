using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Chirper.Data;

/// <summary>
/// Chirper's EF Core model. It maps to the tables, columns and indexes of the Laravel migrations: on Postgres
/// with the types Laravel for Go creates (bigserial ids, varchar(255), timestamp(6)), on SQLite with EF's defaults.
/// </summary>
public sealed class ChirperContext(DbContextOptions<ChirperContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Chirp> Chirps => Set<Chirp>();
    public DbSet<Session> Sessions => Set<Session>();

    // EF indexes every foreign key by convention. Laravel's foreignId()->constrained() adds no index, so
    // chirps.user_id has none; only the indexes declared below exist, as in the migrations.
    protected override void ConfigureConventions(ModelConfigurationBuilder conventions) =>
        conventions.Conventions.Remove<ForeignKeyIndexConvention>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var postgres = Database.IsNpgsql();
        if (postgres)
            model.UseSerialColumns();

        model.Entity<User>(user =>
        {
            user.ToTable("users");
            user.HasKey(u => u.Id).HasName("users_pkey");
            user.Property(u => u.Name).HasMaxLength(255);
            user.Property(u => u.Email).HasMaxLength(255);
            user.HasIndex(u => u.Email).IsUnique().HasDatabaseName("users_email_unique");
            user.Property(u => u.Password).HasMaxLength(255);
            user.Property(u => u.RememberToken).HasMaxLength(100);
            user.HasMany(u => u.Chirps).WithOne(c => c.User).HasForeignKey(c => c.UserId)
                .HasConstraintName("chirps_user_id_foreign").OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<Chirp>(chirp =>
        {
            chirp.ToTable("chirps");
            chirp.HasKey(c => c.Id).HasName("chirps_pkey");
            chirp.Property(c => c.Message).HasMaxLength(255);
        });

        model.Entity<Session>(session =>
        {
            session.ToTable("sessions");
            session.HasKey(s => s.Id).HasName("sessions_pkey");
            session.Property(s => s.Id).HasMaxLength(255).ValueGeneratedNever();
            session.Property(s => s.IpAddress).HasMaxLength(45);
            session.HasIndex(s => s.UserId).HasDatabaseName("sessions_user_id_index");
            session.HasIndex(s => s.LastActivity).HasDatabaseName("sessions_last_activity_index");
        });

        // Laravel's column names, snake_case, and its timestamp type on Postgres.
        foreach (var property in model.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
        {
            property.SetColumnName(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
            if (postgres && (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?)))
                property.SetColumnType("timestamp(6) without time zone");
        }
    }

    /// <summary>Fills created_at and updated_at like Eloquent's timestamps.</summary>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var now = Timestamps.Now();
        foreach (var entry in ChangeTracker.Entries<ITimestamped>())
        {
            if (entry.State == EntityState.Added)
                entry.Entity.CreatedAt ??= now;
            if (entry.State is EntityState.Added or EntityState.Modified)
                entry.Entity.UpdatedAt = now;
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
