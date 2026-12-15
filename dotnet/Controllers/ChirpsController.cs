using Chirper.Data;
using Chirper.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Chirper.Controllers;

[Authorize]
[AutoValidateAntiforgeryToken]
[Route("chirps")]
public sealed class ChirpsController(ChirperContext database, FrontendAssets assets, IAntiforgery antiforgery)
    : ChirperController(assets, antiforgery)
{
    // Every chirp with its author, newest first: Laravel's Chirp::with('user')->latest()->latest('id')->get().
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var chirps = await database.Chirps
            .AsNoTracking()
            .Include(c => c.User)
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);
        return Page("Chirps/Index", "chirps", chirps.Select(FeedChirp.From).ToList());
    }

    [HttpPost]
    public async Task<IActionResult> Store(CancellationToken ct)
    {
        var form = await FormInput.ReadAsync(Request, ct);
        if (form is null)
            return BadRequest();

        if (Rules.RequiredString(form["message"], "message", out var message, max: 255) is { } error)
            return Invalid("/chirps", new() { ["message"] = error });

        database.Chirps.Add(new Chirp { UserId = CurrentUser!.Id, Message = message });
        await database.SaveChangesAsync(ct);
        return AfterMutation("/chirps");
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, CancellationToken ct)
    {
        // Like Laravel, find the chirp (route model binding) and run the policy before validating.
        if (await database.Chirps.FindAsync([id], ct) is not { } chirp)
            return NotFound();
        if (chirp.UserId != CurrentUser!.Id)
            return StatusCode(StatusCodes.Status403Forbidden);

        var form = await FormInput.ReadAsync(Request, ct);
        if (form is null)
            return BadRequest();

        if (Rules.RequiredString(form["message"], "message", out var message, max: 255) is { } error)
            return Invalid("/chirps", new() { ["message"] = error });

        chirp.Message = message;
        await database.SaveChangesAsync(ct);
        return AfterMutation("/chirps");
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Destroy(long id, CancellationToken ct)
    {
        if (await database.Chirps.FindAsync([id], ct) is not { } chirp)
            return NotFound();
        if (chirp.UserId != CurrentUser!.Id)
            return StatusCode(StatusCodes.Status403Forbidden);

        database.Chirps.Remove(chirp);
        await database.SaveChangesAsync(ct);
        return AfterMutation("/chirps");
    }
}
