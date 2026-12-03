namespace StayBook.Models.ViewModels;

/// <summary>What the guest feedback page shows for a link.</summary>
public enum GuestFeedbackState
{
    /// <summary>Unknown or damaged link, or the booking was deleted (404).</summary>
    NotFound,

    /// <summary>The booking is not checked out yet.</summary>
    NotReady,

    /// <summary>The form.</summary>
    Open,

    /// <summary>Answered: the thank-you message, with a way to answer again.</summary>
    Submitted,

    /// <summary>A room's QR code while no guest is staying in that room (nothing to attach an answer to).</summary>
    NoStay,
}
