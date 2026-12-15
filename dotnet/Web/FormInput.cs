using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace Chirper.Web;

/// <summary>
/// A request's form or JSON fields with their JSON types kept, so validation can tell a missing field from a
/// number. Strings get Laravel's TrimStrings and ConvertEmptyStringsToNull treatment.
/// </summary>
public sealed class FormInput(Dictionary<string, object?> values)
{
    private static readonly HashSet<string> Untrimmed = ["password", "password_confirmation"];

    public static async Task<FormInput?> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct);
            return new(form.ToDictionary(pair => pair.Key, pair => (object?)pair.Value.ToString()));
        }

        if (!request.HasJsonContentType())
            return new([]);

        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            var fields = new Dictionary<string, object?>();
            foreach (var field in document.RootElement.EnumerateObject())
            {
                fields[field.Name] = field.Value.ValueKind switch
                {
                    JsonValueKind.String => field.Value.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number => field.Value.TryGetInt64(out var whole) ? whole : field.Value.GetDouble(),
                    JsonValueKind.Null => null,
                    _ => field.Value.Clone(),
                };
            }
            return new(fields);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public object? this[string key] => values.GetValueOrDefault(key) switch
    {
        string text when Untrimmed.Contains(key) => text.Length == 0 ? null : text,
        string text => text.Trim() is { Length: > 0 } trimmed ? trimmed : null,
        JsonElement { ValueKind: JsonValueKind.Array } list when list.GetArrayLength() == 0 => null,
        var value => value,
    };
}

/// <summary>Laravel's validation rules and default English messages, for the fields Chirper uses.</summary>
public static class Rules
{
    /// <summary>required|string|max:{max} (characters, as Laravel counts them with mb_strlen).</summary>
    public static string? RequiredString(object? value, string field, out string text, int? max = null)
    {
        text = value as string ?? "";
        if (value is null)
            return $"The {field} field is required.";
        if (value is not string)
            return $"The {field} field must be a string.";
        if (max is { } limit && text.EnumerateRunes().Count() > limit)
            return $"The {field} field must not be greater than {limit} characters.";
        return null;
    }

    /// <summary>
    /// The email, lowercased before validation as the Laravel apps do (Laravel's <c>$request->string()</c>
    /// turns a number into its digits), then required|email.
    /// </summary>
    public static string? RequiredEmail(object? value, out string email)
    {
        email = (value switch
        {
            string text => text,
            long or double or bool => Convert.ToString(value, CultureInfo.InvariantCulture)!.ToLowerInvariant(),
            _ => "",
        }).ToLowerInvariant();
        if (email.Length == 0)
            return "The email field is required.";
        if (!IsEmail(email))
            return "The email field must be a valid email address.";
        return null;
    }

    /// <summary>
    /// Laravel's default <c>email</c> rule is RFC 5322 validation. <see cref="MailAddress"/> parses the same
    /// grammar; rejecting display names and anything it rewrites keeps only a bare address.
    /// </summary>
    public static bool IsEmail(string email) =>
        !email.Any(char.IsWhiteSpace)
        && MailAddress.TryCreate(email, out var address)
        && address.Address == email
        && string.IsNullOrEmpty(address.DisplayName);

    /// <summary>Laravel's boolean rule: true, false, 1, 0, "1", "0", plus the "true" and "false" a checkbox posts.</summary>
    public static bool TryBoolean(object? value, out bool result)
    {
        switch (value)
        {
            case null:
                result = false;
                return true;
            case bool flag:
                result = flag;
                return true;
            case long number and (0 or 1):
                result = number == 1;
                return true;
            case "1" or "0":
                result = (string)value == "1";
                return true;
            case string text when bool.TryParse(text, out var parsed):
                result = parsed;
                return true;
            default:
                result = false;
                return false;
        }
    }
}

public sealed class LoginAttempts(IMemoryCache cache)
{
    private readonly Lock gate = new();

    public bool IsLimited(string key)
    {
        lock (gate)
            return cache.TryGetValue(key, out Attempts attempts) && attempts.Count >= 5;
    }

    public void Failed(string key)
    {
        lock (gate)
        {
            if (!cache.TryGetValue(key, out Attempts attempts))
                attempts = new(0, DateTimeOffset.UtcNow.AddMinutes(1));
            cache.Set(key, attempts with { Count = attempts.Count + 1 }, attempts.Expires);
        }
    }

    public void Clear(string key)
    {
        lock (gate)
            cache.Remove(key);
    }

    private readonly record struct Attempts(int Count, DateTimeOffset Expires);
}
