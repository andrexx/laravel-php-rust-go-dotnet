using System.Globalization;
using System.Text.Json.Serialization;

namespace Chirper.Data;

/// <summary>An entity with Laravel's created_at and updated_at, which <see cref="ChirperContext"/> fills on save.</summary>
public interface ITimestamped
{
    DateTime? CreatedAt { get; set; }
    DateTime? UpdatedAt { get; set; }
}

public sealed class User : ITimestamped
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
    public DateTime? EmailVerifiedAt { get; set; }
    public required string Password { get; set; }
    public string? RememberToken { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public List<Chirp> Chirps { get; } = [];
}

public sealed class Chirp : ITimestamped
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public required string Message { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

/// <summary>A row of Laravel's sessions table.</summary>
public sealed class Session
{
    public required string Id { get; set; }
    public long? UserId { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public required string Payload { get; set; }
    public DateTime LastActivity { get; set; }
}

/// <summary>The logged-in user's shared <c>user</c> prop: every column but the password and remember token.</summary>
public sealed record PublicUser(long Id, string Name, string Email,
    [property: JsonPropertyName("email_verified_at")] string? EmailVerifiedAt, string? CreatedAt, string? UpdatedAt)
{
    public static PublicUser From(User user) => new(user.Id, user.Name, user.Email,
        Timestamps.Iso(user.EmailVerifiedAt), Timestamps.Iso(user.CreatedAt), Timestamps.Iso(user.UpdatedAt));
}

public sealed record Author(long Id, string Name);

/// <summary>What the feed shows for each chirp: the message and its author's id and name, never the email.</summary>
public sealed record FeedChirp(long Id, string Message, string? CreatedAt, string? UpdatedAt, Author Author)
{
    public static FeedChirp From(Chirp chirp) => new(chirp.Id, chirp.Message,
        Timestamps.Iso(chirp.CreatedAt), Timestamps.Iso(chirp.UpdatedAt), new Author(chirp.User.Id, chirp.User.Name));
}

public static class Timestamps
{
    /// <summary>
    /// The current UTC time at the columns' microsecond precision. The kind is unspecified because the
    /// columns are <c>timestamp without time zone</c>, which Npgsql refuses to fill from a UTC <see cref="DateTime"/>.
    /// </summary>
    public static DateTime Now()
    {
        var now = DateTime.UtcNow;
        return DateTime.SpecifyKind(now.AddTicks(-(now.Ticks % 10)), DateTimeKind.Unspecified);
    }

    /// <summary>RFC 3339 in UTC with microseconds, like Laravel for Go.</summary>
    public static string? Iso(DateTime? value) =>
        value?.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
}
