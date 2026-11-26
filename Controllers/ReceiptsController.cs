using Microsoft.AspNetCore.Mvc;
using StayBook.Helpers.Authorization;
using StayBook.Services;

namespace StayBook.Controllers;

/// <summary>The receipt page (ใบเสร็จรับเงิน, half an A4 sheet) for company guests: filled in and printed in the browser.</summary>
public sealed class ReceiptsController(ReceiptService receipts) : Controller
{
    [HttpGet("/receipt")]
    [RequireAbility(Abilities.Booking)]
    public async Task<IActionResult> Index([FromQuery] string? stay, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return View(await receipts.DraftAsync(stay, cancellationToken));
    }
}
