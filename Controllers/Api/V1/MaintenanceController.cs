using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StayBook.Helpers.Authorization;
using StayBook.Helpers.Http;
using StayBook.Services;

namespace StayBook.Controllers.Api.V1;

/// <summary>Test-installation tools for admins; 404 unless <c>Maintenance__AllowWipe</c> is on.</summary>
public sealed class MaintenanceController(DataWipeService wipe) : ApiControllerBase
{
    [HttpPost("maintenance/wipe-bookings")]
    [RequireAbility(Abilities.ManageUsers)]
    [EnableRateLimiting(RateLimitPolicies.Writes)]
    public async Task<IActionResult> WipeBookings(CancellationToken cancellationToken) =>
        ApiResults.Ok(await wipe.WipeBookingsAsync(await InputAsync(), HttpContext.Actor(), cancellationToken), Saved);
}
