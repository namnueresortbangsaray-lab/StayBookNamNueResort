using Microsoft.AspNetCore.Mvc;
using StayBook.Helpers.Authorization;
using StayBook.Services;

namespace StayBook.Controllers;

/// <summary>Printable guest feedback QR codes, one per room, to leave in the rooms (staff only).</summary>
public sealed class FeedbackQrController(GuestFeedbackService feedback) : Controller
{
    [HttpGet("/feedback-qr")]
    [RequireAbility(Abilities.Checkout)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(await feedback.RoomLinksAsync($"{Request.Scheme}://{Request.Host}{Request.PathBase}", cancellationToken));
}
