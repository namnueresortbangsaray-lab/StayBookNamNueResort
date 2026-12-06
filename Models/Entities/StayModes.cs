namespace StayBook.Models.Entities;

/// <summary>
/// Values stored in <c>stays.stay_mode</c>: an overnight booking (v1, check-out after check-in) or a short stay
/// ("พักชั่วคราว": a few hours on one day, check-in date = check-out date, priced per stay, extended by the hour).
/// </summary>
public static class StayModes
{
    public const string Overnight = "overnight";
    public const string Short = "short";

    public static readonly IReadOnlyList<string> All = [Overnight, Short];
}
