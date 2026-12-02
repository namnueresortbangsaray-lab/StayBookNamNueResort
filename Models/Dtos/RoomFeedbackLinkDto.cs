namespace StayBook.Models.Dtos;

/// <summary>A room's guest feedback link and its QR code (PNG data URI), for printing and leaving in the room.</summary>
public sealed record RoomFeedbackLinkDto(Guid RoomId, string RoomName, string Zone, string Url, string QrPng);
