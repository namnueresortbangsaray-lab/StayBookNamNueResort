namespace StayBook.Models.Entities;

public sealed class Feedback : ICreatedAt, IUpdatedAt
{
    public Guid Id { get; set; }
    public Guid StayId { get; set; }
    public int CleanlinessRating { get; set; }
    public int ServiceRating { get; set; }
    public int FacilityRating { get; set; }
    public int OverallRating { get; set; }
    /// <summary>Whether the guest would stay again; null when they left it unanswered (optional since 2026-12-03).</summary>
    public bool? WouldReturn { get; set; }
    public string? Comment { get; set; }

    /// <summary>What the guest wants to be called (optional, typed by the guest; added after v1).</summary>
    public string? Nickname { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
