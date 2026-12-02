namespace StayBook.Helpers.Options;

/// <summary>Guest feedback links (<c>Feedback__*</c>, deviation D-30).</summary>
public sealed class FeedbackOptions
{
    /// <summary>A guest can answer until this many days after the booking's check-out date.</summary>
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
