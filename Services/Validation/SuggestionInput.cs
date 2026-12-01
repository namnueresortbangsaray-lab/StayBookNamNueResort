namespace StayBook.Services.Validation;

/// <summary>A validated staff message: <c>idea</c> or <c>bug</c> and the text.</summary>
public sealed record SuggestionInput(string Kind, string Message);
