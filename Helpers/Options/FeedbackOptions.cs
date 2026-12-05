namespace StayBook.Helpers.Options;

/// <summary>Guest feedback links (<c>Feedback__*</c>, deviation D-30).</summary>
public sealed class FeedbackOptions
{
    /// <summary>
    /// Days after check-out a room QR code still finds the booking, and the staff page lists it as waiting for an
    /// answer. Booking links themselves never expire (D-36).
    /// </summary>
    public int LinkDays { get; set; } = 3;

    /// <summary>
    /// Address guests open the link with, e.g. <c>https://staybook.example.com</c>. Empty: the address staff use, which
    /// only works for guests on the same network when the app runs on the resort LAN.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>The resort's Facebook page, offered to guests after they answer (hidden when empty).</summary>
    public string? FacebookUrl { get; set; }

    /// <summary>The resort's TikTok account, offered to guests after they answer (hidden when empty).</summary>
    public string? TikTokUrl { get; set; }
}
