namespace StayBook.Models.Dtos;

/// <summary>How many rows a test-data wipe removed.</summary>
public sealed record DataWipeResultDto(int Stays, int Guests, int Feedbacks, int Attachments, int IdPhotos);
