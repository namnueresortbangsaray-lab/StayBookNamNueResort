using Microsoft.EntityFrameworkCore;
using StayBook.Context;
using StayBook.Models.ViewModels;

namespace StayBook.Services;

/// <summary>
/// Starting values for the printable receipt (ใบเสร็จรับเงิน) that front desk staff write for company guests. The
/// receipt is filled in and printed in the browser; nothing is stored, so there is nothing to audit.
/// </summary>
public sealed class ReceiptService(AppDbContext db, AppClock clock)
{
    /// <summary>A blank receipt, or one filled from the booking <paramref name="stayId"/> when it exists.</summary>
    public async Task<ReceiptViewModel> DraftAsync(string? stayId, CancellationToken cancellationToken)
    {
        var today = clock.Today;
        if (!Guid.TryParse(stayId, out var key))
        {
            return new ReceiptViewModel { Today = today };
        }

        var stay = await db.Stays.AsNoTracking()
            .Where(s => s.Id == key)
            .Select(s => new { s.Id, s.GuestName, RoomName = s.Room!.Name, s.CheckInDate, s.CheckOutDate, s.TotalAmountSatang })
            .FirstOrDefaultAsync(cancellationToken);
        if (stay is null)
        {
            return new ReceiptViewModel { Today = today };
        }

        return new ReceiptViewModel
        {
            Today = today,
            StayId = stay.Id.ToString(),
            GuestName = stay.GuestName,
            RoomName = stay.RoomName,
            Nights = Math.Max(1, stay.CheckOutDate.DayNumber - stay.CheckInDate.DayNumber),
            CheckInDate = stay.CheckInDate,
            CheckOutDate = stay.CheckOutDate,
            AmountSatang = stay.TotalAmountSatang,
        };
    }
}
