namespace StayBook.Models.Dtos;

/// <summary>A <c>suggestions</c> row with the sender's name.</summary>
public sealed record SuggestionDto(
    Guid Id,
    string Kind,
    string Message,
    string Status,
    Guid UserId,
    string UserName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
