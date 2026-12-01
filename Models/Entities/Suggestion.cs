namespace StayBook.Models.Entities;

/// <summary>
/// A message from a staff member to the administrators ("บอกเราหน่อย"): an idea for the app or a problem found.
/// Not guest feedback (that is <see cref="Feedback"/>, written by guests only).
/// </summary>
public sealed class Suggestion : ICreatedAt, IUpdatedAt
{
    public const string KindIdea = "idea";
    public const string KindBug = "bug";
    public const string StatusNew = "new";
    public const string StatusRead = "read";
    public const string StatusDone = "done";

    public static readonly IReadOnlyList<string> Kinds = [KindIdea, KindBug];
    public static readonly IReadOnlyList<string> Statuses = [StatusNew, StatusRead, StatusDone];

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Kind { get; set; } = KindIdea;
    public string Message { get; set; } = string.Empty;
    public string Status { get; set; } = StatusNew;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
