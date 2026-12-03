namespace StayBook.Models.Dtos;

/// <summary>
/// Guest feedback for bookings that start in the range (like the snapshot analytics): averages over the answers,
/// how many checked-out bookings answered, and the answers themselves, newest first. <c>WouldReturnCount</c> counts
/// "yes" among the <c>WouldReturnAnswers</c> guests who answered that optional question.
/// </summary>
public sealed record FeedbackSummaryDto(
    DateOnly Start,
    DateOnly End,
    int CheckedOutCount,
    int ResponseCount,
    double AverageOverall,
    double AverageCleanliness,
    double AverageService,
    double AverageFacility,
    int WouldReturnCount,
    int WouldReturnAnswers,
    IReadOnlyList<FeedbackItemDto> Items);
