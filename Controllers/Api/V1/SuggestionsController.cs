using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StayBook.Helpers.Authorization;
using StayBook.Helpers.Http;
using StayBook.Services;

namespace StayBook.Controllers.Api.V1;

/// <summary>"บอกเราหน่อย": every signed-in user sends and reads their own messages; admins read all and set the status.</summary>
public sealed class SuggestionsController(SuggestionService suggestions) : ApiControllerBase
{
    [HttpGet("suggestions")]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        ApiResults.Ok(await suggestions.ListAsync(HttpContext.Actor(), cancellationToken), "โหลดรายการแล้ว");

    [HttpPost("suggestions")]
    [EnableRateLimiting(RateLimitPolicies.Writes)]
    public async Task<IActionResult> Create(CancellationToken cancellationToken) =>
        ApiResults.Ok(await suggestions.CreateAsync(await InputAsync(), HttpContext.Actor(), cancellationToken), Saved);

    [HttpPut("suggestions/{id}")]
    [RequireAbility(Abilities.ManageUsers)]
    [EnableRateLimiting(RateLimitPolicies.Writes)]
    public async Task<IActionResult> SetStatus(string id, CancellationToken cancellationToken) =>
        ApiResults.Ok(await suggestions.SetStatusAsync(id, await InputAsync(), HttpContext.Actor(), cancellationToken), Saved);
}
