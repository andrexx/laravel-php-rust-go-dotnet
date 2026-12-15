using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

namespace Chirper.Data;

/// <summary>
/// Laravel's database session driver for cookie authentication. Program.cs renews the cookie on every
/// authenticated request, so like Laravel each request reads its row and writes it back. Laravel's handler
/// uses the query builder rather than Eloquent, so the write is a single ExecuteUpdate.
/// </summary>
public sealed class DatabaseTickets(IDbContextFactory<ChirperContext> contexts, IHttpContextAccessor http) : ITicketStore
{
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var (user, ip, agent) = Client(ticket);
        var session = new Session
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)),
            UserId = user,
            IpAddress = ip,
            UserAgent = agent,
            Payload = Encode(ticket),
            LastActivity = Timestamps.Now(),
        };
        await using var database = await contexts.CreateDbContextAsync();
        database.Sessions.Add(session);
        await database.SaveChangesAsync();
        return session.Id;
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        await using var database = await contexts.CreateDbContextAsync();
        var payload = await database.Sessions.AsNoTracking()
            .Where(s => s.Id == key)
            .Select(s => s.Payload)
            .FirstOrDefaultAsync();
        if (payload is null)
            return null;

        var ticket = TicketSerializer.Default.Deserialize(Convert.FromBase64String(payload));
        if (ticket?.Properties.ExpiresUtc < DateTimeOffset.UtcNow)
        {
            await RemoveAsync(key);
            return null;
        }
        return ticket;
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var (user, ip, agent) = Client(ticket);
        var payload = Encode(ticket);
        var now = Timestamps.Now();
        await using var database = await contexts.CreateDbContextAsync();
        await database.Sessions.Where(s => s.Id == key).ExecuteUpdateAsync(session => session
            .SetProperty(s => s.UserId, user)
            .SetProperty(s => s.IpAddress, ip)
            .SetProperty(s => s.UserAgent, agent)
            .SetProperty(s => s.Payload, payload)
            .SetProperty(s => s.LastActivity, now));
    }

    public async Task RemoveAsync(string key)
    {
        await using var database = await contexts.CreateDbContextAsync();
        await database.Sessions.Where(s => s.Id == key).ExecuteDeleteAsync();
    }

    private static string Encode(AuthenticationTicket ticket) =>
        Convert.ToBase64String(TicketSerializer.Default.Serialize(ticket));

    private (long? User, string? Ip, string? Agent) Client(AuthenticationTicket ticket)
    {
        var context = http.HttpContext;
        long? user = long.TryParse(ticket.Principal.FindFirstValue(ClaimTypes.Name), NumberStyles.None,
            CultureInfo.InvariantCulture, out var id) ? id : null;
        var agent = context?.Request.Headers.UserAgent.ToString();
        return (user, context?.Connection.RemoteIpAddress?.ToString(), string.IsNullOrEmpty(agent) ? null : agent);
    }
}
