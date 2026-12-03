using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using QRCoder;
using StayBook.Context;
using StayBook.Helpers.Http;
using StayBook.Helpers.Options;
using StayBook.Models.Dtos;
using StayBook.Models.Entities;
using StayBook.Models.ViewModels;
using StayBook.Services.Errors;

namespace StayBook.Services;

/// <summary>
/// Guest feedback (D-30): staff hand a checked-out guest a link (or its QR code); the guest rates the stay without
/// signing in, as often as they like with no time limit (a new answer replaces the old one, so each booking still
/// counts once in the reports). The link carries the booking id sealed with
/// ASP.NET Core Data Protection, so nothing is stored for it and it cannot be guessed or altered. Answers go into the
/// v1 <c>feedbacks</c> table, which staff no longer write (D-24).
/// </summary>
public sealed class GuestFeedbackService(
    AppDbContext db,
    IDataProtectionProvider protection,
    AuditService audit,
    AppClock clock,
    IOptions<FeedbackOptions> options)
{
    public const string BookingNotFound = "ไม่พบ Booking";
    public const int CommentMaxLength = 1000;
    public const int NicknameMaxLength = 50;

    /// <summary>Rating fields in the order the form asks them.</summary>
    public static readonly IReadOnlyList<string> RatingKeys = ["overall_rating", "cleanliness_rating", "service_rating", "facility_rating"];

    private readonly IDataProtector protector = protection.CreateProtector("StayBook.GuestFeedback.v1");

    // Room QR codes (printed and left in each room) carry the room id under their own purpose, so a room token can
    // never be read as a booking token or the other way round.
    private readonly IDataProtector roomProtector = protection.CreateProtector("StayBook.RoomFeedback.v1");

    /// <summary>A link and QR code per room, for printing (rooms in board order).</summary>
    public async Task<IReadOnlyList<RoomFeedbackLinkDto>> RoomLinksAsync(string requestBase, CancellationToken cancellationToken)
    {
        var baseUrl = (string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl) ? requestBase : options.Value.PublicBaseUrl).TrimEnd('/');
        var rooms = await db.Rooms.AsNoTracking()
            .OrderBy(r => r.Zone).ThenBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.Zone })
            .ToListAsync(cancellationToken);
        return rooms.Select(r =>
        {
            var url = $"{baseUrl}/feedback/room/{roomProtector.Protect(r.Id.ToString("D"))}";
            return new RoomFeedbackLinkDto(r.Id, r.Name, r.Zone, url, QrPng(url));
        }).ToList();
    }

    /// <summary>The page for a room's QR code: the form for the guest staying there now, or why there is none.</summary>
    public async Task<GuestFeedbackViewModel> OpenRoomAsync(string token, bool again, CancellationToken cancellationToken)
    {
        var (room, stay, state) = await ResolveRoomAsync(token, cancellationToken);
        return again && stay?.Feedback is { } answer ? Prefilled(stay, answer) : RoomPage(room, stay, state);
    }

    /// <summary>Saves an answer sent from a room's QR code as the answer of the booking staying in that room.</summary>
    public async Task<GuestFeedbackViewModel> SubmitRoomAsync(string token, RequestInput input, string ip, CancellationToken cancellationToken)
    {
        var (room, stay, state) = await ResolveRoomAsync(token, cancellationToken);
        return stay is null || state is not (GuestFeedbackState.Open or GuestFeedbackState.Submitted)
            ? RoomPage(room, stay, state)
            : await AnswerAsync(stay, input, ip, cancellationToken);
    }

    /// <summary>The link and QR code for a checked-out booking; <paramref name="requestBase"/> is used without <c>Feedback__PublicBaseUrl</c>.</summary>
    public async Task<FeedbackLinkDto> LinkAsync(string id, string requestBase, CancellationToken cancellationToken)
    {
        var stay = Guid.TryParse(id, out var key)
            ? await db.Stays.AsNoTracking().Include(s => s.Feedback).FirstOrDefaultAsync(s => s.Id == key, cancellationToken)
            : null;
        if (stay is null)
        {
            throw new NotFoundException(BookingNotFound);
        }

        if (stay.Status != StayStatus.CheckedOut)
        {
            throw new ValidationException("status", "ส่งแบบประเมินให้ลูกค้าได้หลังเช็กเอาต์เท่านั้น");
        }

        var baseUrl = string.IsNullOrWhiteSpace(options.Value.PublicBaseUrl) ? requestBase : options.Value.PublicBaseUrl;
        var url = $"{baseUrl.TrimEnd('/')}/feedback/{protector.Protect(stay.Id.ToString("D"))}";
        return new FeedbackLinkDto(stay.Id, url, QrPng(url), stay.Feedback is not null);
    }

    /// <summary>The page for a link: the form, the thank-you page, or why there is none. <paramref name="again"/> opens the
    /// form once more after an answer, filled with that answer.</summary>
    public async Task<GuestFeedbackViewModel> OpenAsync(string token, bool again, CancellationToken cancellationToken)
    {
        var (stay, state) = await ResolveAsync(token, cancellationToken);
        return again && stay?.Feedback is { } answer ? Prefilled(stay, answer) : Page(stay, state);
    }

    /// <summary>Saves the guest's answer (replacing an earlier one), or returns the form with errors (field → resource key).</summary>
    public async Task<GuestFeedbackViewModel> SubmitAsync(string token, RequestInput input, string ip, CancellationToken cancellationToken)
    {
        var (stay, state) = await ResolveAsync(token, cancellationToken);
        return stay is null || state is not (GuestFeedbackState.Open or GuestFeedbackState.Submitted)
            ? Page(stay, state)
            : await AnswerAsync(stay, input, ip, cancellationToken);
    }

    /// <summary>Validates and stores the answer for <paramref name="stay"/> (from a booking link or a room QR code); an
    /// earlier answer of the same booking is replaced, so each booking keeps one answer.</summary>
    private async Task<GuestFeedbackViewModel> AnswerAsync(Stay stay, RequestInput input, string ip, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();
        var ratings = new Dictionary<string, int>();
        foreach (var field in RatingKeys)
        {
            var value = Coerce.ToInt(input.Get(field, 0L));
            if (value is >= 1 and <= 5)
            {
                ratings[field] = (int)value;
            }
            else
            {
                errors[field] = "ui.guest_feedback.error.rating";
            }
        }

        // Optional: left unanswered it stays null and is not counted in the "would stay again" share.
        bool? wouldReturn = input.Get("would_return", null) switch
        {
            bool answer => answer,
            string text when text.Trim().ToLowerInvariant() is "yes" or "1" or "true" => true,
            string text when text.Trim().ToLowerInvariant() is "no" or "0" or "false" => false,
            _ => null,
        };

        var comment = CleanComment(input.Get("comment", null));
        if (comment?.Length > CommentMaxLength)
        {
            errors["comment"] = "ui.guest_feedback.error.comment";
        }

        var nickname = CleanComment(input.Get("nickname", null))?.Replace('\n', ' ');
        if (nickname?.Length > NicknameMaxLength)
        {
            errors["nickname"] = "ui.guest_feedback.error.nickname";
        }

        if (errors.Count > 0)
        {
            return Page(stay, GuestFeedbackState.Open) with
            {
                Again = stay.Feedback is not null,
                Ratings = ratings,
                WouldReturn = wouldReturn,
                Comment = comment,
                Nickname = nickname,
                Errors = errors,
            };
        }

        var feedback = await db.Feedbacks.FirstOrDefaultAsync(f => f.StayId == stay.Id, cancellationToken);
        var before = feedback is null ? null : ToDto(feedback);
        if (feedback is null)
        {
            feedback = new Feedback { Id = Guid.NewGuid(), StayId = stay.Id };
            db.Feedbacks.Add(feedback);
        }

        feedback.OverallRating = ratings["overall_rating"];
        feedback.CleanlinessRating = ratings["cleanliness_rating"];
        feedback.ServiceRating = ratings["service_rating"];
        feedback.FacilityRating = ratings["facility_rating"];
        feedback.WouldReturn = wouldReturn;
        feedback.Comment = comment;
        feedback.Nickname = nickname;
        try
        {
            // AuditService saves the feedback row and its audit entry together.
            await audit.RecordGuestAsync("feedback", "stay", stay.Id, before, ToDto(feedback), ip, cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsDuplicate(exception))
        {
            // The first answer sent twice at the same moment (double tap): one of them is kept.
            db.ChangeTracker.Clear();
        }

        return Page(stay, GuestFeedbackState.Submitted);
    }

    /// <summary>Answers for bookings whose check-in date is in the range, newest answer first.</summary>
    public async Task<FeedbackSummaryDto> SummaryAsync(DateOnly start, DateOnly end, CancellationToken cancellationToken)
    {
        var checkedOut = await db.Stays.AsNoTracking()
            .CountAsync(s => s.CheckInDate >= start && s.CheckInDate <= end && s.Status == StayStatus.CheckedOut, cancellationToken);
        var items = (await db.Stays.AsNoTracking()
            .Where(s => s.CheckInDate >= start && s.CheckInDate <= end && s.Feedback != null)
            .Select(s => new FeedbackItemDto(
                s.Id, s.GuestName, s.Room!.Name, s.CheckInDate, s.CheckOutDate,
                s.Feedback!.CleanlinessRating, s.Feedback.ServiceRating, s.Feedback.FacilityRating, s.Feedback.OverallRating,
                s.Feedback.WouldReturn, s.Feedback.Comment, s.Feedback.CreatedAt, s.Feedback.Nickname))
            .ToListAsync(cancellationToken))
            .OrderByDescending(f => f.CreatedAt)
            .ToList();
        double Average(Func<FeedbackItemDto, int> rating) => items.Count > 0 ? items.Average(rating) : 0;
        return new FeedbackSummaryDto(
            start,
            end,
            checkedOut,
            items.Count,
            Average(f => f.OverallRating),
            Average(f => f.CleanlinessRating),
            Average(f => f.ServiceRating),
            Average(f => f.FacilityRating),
            items.Count(f => f.WouldReturn == true),
            items.Count(f => f.WouldReturn is not null),
            items);
    }

    public static FeedbackDto ToDto(Feedback f) => new(
        f.Id, f.StayId, f.CleanlinessRating, f.ServiceRating, f.FacilityRating, f.OverallRating, f.WouldReturn, f.Comment, f.CreatedAt, f.UpdatedAt, f.Nickname);

    private async Task<(Stay? Stay, GuestFeedbackState State)> ResolveAsync(string token, CancellationToken cancellationToken)
    {
        Guid? id = null;
        try
        {
            id = Guid.TryParse(protector.Unprotect(token), out var key) ? key : null;
        }
        catch (CryptographicException)
        {
            // Not one of our links (typo, truncated, or made up).
        }

        var stay = id is { } stayId
            ? await db.Stays.AsNoTracking().Include(s => s.Room).Include(s => s.Feedback).FirstOrDefaultAsync(s => s.Id == stayId, cancellationToken)
            : null;
        return stay switch
        {
            null => (null, GuestFeedbackState.NotFound),
            { Feedback: not null } => (stay, GuestFeedbackState.Submitted),
            { Status: not StayStatus.CheckedOut } => (stay, GuestFeedbackState.NotReady),
            _ => (stay, GuestFeedbackState.Open),
        };
    }

    private GuestFeedbackViewModel Page(Stay? stay, GuestFeedbackState state) => stay is null || state == GuestFeedbackState.NotFound
        ? new GuestFeedbackViewModel { State = GuestFeedbackState.NotFound }
        : new GuestFeedbackViewModel
        {
            State = state,
            RoomName = stay.Room?.Name,
            CheckInDate = stay.CheckInDate,
            CheckOutDate = stay.CheckOutDate,
        };

    /// <summary>The form again after an answer, filled with that answer.</summary>
    private GuestFeedbackViewModel Prefilled(Stay stay, Feedback answer) => Page(stay, GuestFeedbackState.Open) with
    {
        Again = true,
        Ratings = new Dictionary<string, int>
        {
            ["overall_rating"] = answer.OverallRating,
            ["cleanliness_rating"] = answer.CleanlinessRating,
            ["service_rating"] = answer.ServiceRating,
            ["facility_rating"] = answer.FacilityRating,
        },
        WouldReturn = answer.WouldReturn,
        Comment = answer.Comment,
        Nickname = answer.Nickname,
    };

    /// <summary>
    /// The booking a room's QR code answers for: the guest checked in there; else a booking whose dates cover today
    /// (arrived but not checked in yet in the system); else the latest one checked out within Feedback__LinkDays (answering
    /// after leaving; the booking's own link has no time limit).
    /// </summary>
    private async Task<(Room? Room, Stay? Stay, GuestFeedbackState State)> ResolveRoomAsync(string token, CancellationToken cancellationToken)
    {
        Guid? id = null;
        try
        {
            id = Guid.TryParse(roomProtector.Unprotect(token), out var key) ? key : null;
        }
        catch (CryptographicException)
        {
            // Not one of our room codes.
        }

        var room = id is { } roomId ? await db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, cancellationToken) : null;
        if (room is null)
        {
            return (null, null, GuestFeedbackState.NotFound);
        }

        var today = clock.Today;
        var stays = db.Stays.AsNoTracking().Include(s => s.Room).Include(s => s.Feedback).Where(s => s.RoomId == room.Id);
        var stay = await stays.Where(s => s.Status == StayStatus.CheckedIn).OrderByDescending(s => s.CheckInDate).FirstOrDefaultAsync(cancellationToken)
            ?? await stays.Where(s => s.Status == StayStatus.Booked && s.CheckInDate <= today && s.CheckOutDate >= today).OrderBy(s => s.CheckInDate).FirstOrDefaultAsync(cancellationToken)
            ?? await stays.Where(s => s.Status == StayStatus.CheckedOut && s.CheckOutDate >= today.AddDays(-options.Value.LinkDays) && s.CheckOutDate <= today).OrderByDescending(s => s.CheckOutDate).FirstOrDefaultAsync(cancellationToken);
        return stay switch
        {
            null => (room, null, GuestFeedbackState.NoStay),
            { Feedback: not null } => (room, stay, GuestFeedbackState.Submitted),
            _ => (room, stay, GuestFeedbackState.Open),
        };
    }

    private GuestFeedbackViewModel RoomPage(Room? room, Stay? stay, GuestFeedbackState state)
    {
        if (room is null)
        {
            return new GuestFeedbackViewModel { State = GuestFeedbackState.NotFound };
        }

        return stay is null ? new GuestFeedbackViewModel { State = state, RoomName = room.Name } : Page(stay, state);
    }

    private static string? CleanComment(object? value)
    {
        var text = value as string;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // Line breaks stay; other control characters (including \r) go.
        var cleaned = new string([.. Coerce.StripEmoji(text).Where(c => !char.IsControl(c) || c is '\n')]).Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static string QrPng(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        return $"data:image/png;base64,{Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(8))}";
    }
}
