namespace StayBook.Models.ViewModels;

/// <summary>
/// The receipt page (ใบเสร็จรับเงิน): starting values for the form. Opened from a booking it carries the guest,
/// room, dates and net amount; otherwise only today's date. Nothing on it is stored.
/// </summary>
public sealed record ReceiptViewModel
{
    public required DateOnly Today { get; init; }

    public string? StayId { get; init; }

    public string? GuestName { get; init; }

    public string? RoomName { get; init; }

    public int Nights { get; init; }

    public DateOnly? CheckInDate { get; init; }

    public DateOnly? CheckOutDate { get; init; }

    /// <summary>The booking's net amount (<c>total_amount_satang</c>).</summary>
    public long? AmountSatang { get; init; }
}
