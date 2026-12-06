using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StayBook.Context;
using StayBook.Helpers.Http;
using StayBook.Helpers.Options;
using StayBook.Models.Dtos;
using StayBook.Models.Entities;
using StayBook.Services.Errors;
using StayBook.Services.Validation;

namespace StayBook.Services;

/// <summary>Booking lifecycle: create/edit, check-in, checkout with inspection, delete.</summary>
public sealed class StayService(AppDbContext db, ResortQueries queries, AuditService audit, AppClock clock, IdPhotoService idPhotos, IOptions<ShortStayOptions> shortStay)
{
    private const string BookingNotFound = "ไม่พบ Booking";
    private const string ShortClash = "ห้องนี้มีการพักชั่วคราวทับซ้อนในช่วงเวลาที่เลือก";

    public async Task<StayWithPriceDto> SaveAsync(RequestInput input, string? id, Actor actor, CancellationToken cancellationToken)
    {
        var data = StayRequest.Validate(input);
        Stay? stay = null;
        StayDto? before = null;
        if (id is not null)
        {
            stay = await FindAsync(id, cancellationToken);
            before = stay is null ? null : await queries.StayAsync(stay.Id, cancellationToken);
            if (stay is null || before is null)
            {
                throw new ValidationException("id", BookingNotFound);
            }
        }

        var status = data.Status;
        if (stay is null && status == StayStatus.CheckedOut)
        {
            throw new ValidationException("status", "ต้องเช็กอินและตรวจห้องก่อนเช็กเอาต์");
        }

        if (stay is not null)
        {
            if (stay.Status == StayStatus.CheckedOut)
            {
                throw new ValidationException("status", "Booking ที่เช็กเอาต์แล้วไม่สามารถแก้ไขได้");
            }

            if (stay.Status == StayStatus.CheckedIn && !string.Equals(data.RoomId, stay.RoomId.ToString(), StringComparison.Ordinal))
            {
                throw new ValidationException("room_id", "ไม่สามารถย้ายห้องระหว่างเข้าพักได้ กรุณาเช็กเอาต์ก่อน");
            }

            if (stay.Status == StayStatus.CheckedIn && stay.StayMode != data.StayMode)
            {
                throw new ValidationException("stay_mode", "ไม่สามารถเปลี่ยนโหมดการจองระหว่างเข้าพักได้");
            }

            status = stay.Status;
        }

        var room = Guid.TryParse(data.RoomId, out var roomId)
            ? await db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId, cancellationToken)
            : null;
        if (room is null)
        {
            throw new ValidationException("room_id", "ไม่พบห้องพัก");
        }

        if (data.Guests > room.MaxGuests)
        {
            throw new ValidationException("guests", "จำนวนผู้เข้าพักเกินความจุห้อง");
        }

        if (data.PetCount > 0 && !room.IsPetFriendly)
        {
            throw new ValidationException("room_id", "ห้องนี้ไม่รองรับสัตว์เลี้ยง");
        }

        // Overnight stays use v1's date rule. A short stay on day D (from = to = D) meets the same query: it clashes with
        // overnight stays that cover the whole day (check-in before D, check-out after D), and other short stays are
        // compared by time.
        if (await HasOverlapAsync(room.Id, data.CheckInDate, data.CheckOutDate, stay?.Id, cancellationToken))
        {
            throw new ValidationException("room_id", "ห้องนี้มี Booking ทับซ้อนในช่วงวันที่เลือก");
        }

        var wasShort = stay?.StayMode == StayModes.Short;
        var durationHours = data.IsShort ? (wasShort ? stay!.DurationHours ?? Settings.Hours : Settings.Hours) : (int?)null;
        var extensionHours = data.IsShort && wasShort ? stay!.ExtensionHours : 0;
        var extensionFee = data.IsShort && wasShort ? stay!.ExtensionFeeSatang : 0;
        var shortPrice = data.IsShort ? data.ShortPriceSatang ?? (wasShort ? stay!.ShortPriceSatang : null) ?? DefaultShortPrice : (long?)null;
        if (data.IsShort && await HasShortClashAsync(room.Id, data.CheckInDate, data.StartTime!, durationHours!.Value + extensionHours, stay?.Id, cancellationToken))
        {
            throw new ValidationException("start_time", ShortClash);
        }

        var guest = await FindOrCreateGuestAsync(data, cancellationToken);
        var price = data.IsShort
            ? PriceCalculator.CalculateShort(shortPrice!.Value, extensionFee, data.DiscountAmountSatang)
            : PriceCalculator.Calculate(room, data.Guests, data.CheckInDate, data.CheckOutDate, data.ExtraBed, data.PetCount, data.DiscountAmountSatang, data.DepositAmountSatang, data.DepositPaid);

        if (stay is null)
        {
            stay = new Stay { Id = Guid.NewGuid() };
            db.Stays.Add(stay);
        }

        stay.GuestId = guest.Id;
        stay.RoomId = room.Id;
        stay.GuestName = data.GuestName;
        stay.Phone = data.Phone;
        stay.CheckInDate = data.CheckInDate;
        stay.CheckOutDate = data.CheckOutDate;
        stay.Guests = data.Guests;
        stay.ExtraBed = data.ExtraBed;
        stay.TotalAmountSatang = price.TotalAmountSatang;
        stay.Status = status;
        stay.Note = data.Note;
        stay.DepositAmountSatang = data.DepositAmountSatang;
        stay.DepositPaid = data.DepositPaid;
        stay.IdVerified = data.IdVerified;
        stay.PetType = data.PetType;
        stay.PetCount = data.PetCount;
        stay.PetFeeSatang = price.PetTotalSatang;
        stay.DiscountAmountSatang = data.DiscountAmountSatang;
        if (data.BookingChannel is not null)
        {
            stay.BookingChannel = data.BookingChannel.Length == 0 ? null : data.BookingChannel;
        }

        stay.StayMode = data.StayMode;
        stay.StartTime = data.IsShort ? data.StartTime : null;
        stay.DurationHours = durationHours;
        stay.ExtensionHours = extensionHours;
        stay.ShortPriceSatang = shortPrice;
        stay.ExtensionFeeSatang = extensionFee;

        if (status == StayStatus.CheckedIn)
        {
            room.Status = 1;
        }

        await db.SaveChangesAsync(cancellationToken);

        var saved = await queries.StayAsync(stay.Id, cancellationToken) ?? throw new InvalidOperationException("Stay not found after save.");
        var after = WithPrice(saved, price);
        await audit.RecordAsync(id is null ? "create" : "update", "stay", stay.Id, before, after, actor, cancellationToken);
        return after;
    }

    /// <summary>
    /// "รับมัดจำแล้ว": marks the deposit of a booking as received in one step (the booking form is not needed). Audited as
    /// an update; a booking without a deposit amount cannot be marked.
    /// </summary>
    public async Task<StayDto> MarkDepositPaidAsync(string id, Actor actor, CancellationToken cancellationToken)
    {
        var (stay, before) = await LoadAsync(id, cancellationToken);
        if (stay.DepositAmountSatang <= 0)
        {
            throw new ValidationException("deposit_amount", "Booking นี้ยังไม่ได้กำหนดเงินมัดจำ");
        }

        if (stay.DepositPaid)
        {
            return before;
        }

        stay.DepositPaid = true;
        await db.SaveChangesAsync(cancellationToken);
        var after = await queries.StayAsync(stay.Id, cancellationToken) ?? throw new InvalidOperationException("Stay not found after update.");
        await audit.RecordAsync("update", "stay", stay.Id, before, after, actor, cancellationToken);
        return after;
    }

    /// <summary>
    /// "ต่อเวลา": adds hours to a short stay that is booked or checked in, with the amount charged for them (may be 0).
    /// The new end must not run into another short stay of the room. Audited as an update.
    /// </summary>
    public async Task<StayDto> ExtendShortStayAsync(string id, RequestInput input, Actor actor, CancellationToken cancellationToken)
    {
        var (stay, before) = await LoadAsync(id, cancellationToken);
        if (stay.StayMode != StayModes.Short)
        {
            throw new ValidationException("stay_mode", "ต่อเวลาได้เฉพาะการพักชั่วคราว");
        }

        if (stay.Status == StayStatus.CheckedOut)
        {
            throw new ValidationException("status", "Booking ที่เช็กเอาต์แล้วไม่สามารถแก้ไขได้");
        }

        var errors = new Dictionary<string, string>();
        var hours = Coerce.ToInt(input.Get("hours", 1L));
        if (hours is < 1 or > 24)
        {
            errors["hours"] = "จำนวนชั่วโมงที่ต่อต้องอยู่ระหว่าง 1–24";
        }

        if (!RoomRequest.ValidMoney(input.Get("fee", 0L)))
        {
            errors["fee"] = "ค่าต่อเวลาต้องเป็นตัวเลขที่ไม่ติดลบ";
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors);
        }

        var totalHours = (stay.DurationHours ?? Settings.Hours) + stay.ExtensionHours + (int)hours;
        if (await HasShortClashAsync(stay.RoomId, stay.CheckInDate, stay.StartTime ?? "00:00", totalHours, stay.Id, cancellationToken))
        {
            throw new ValidationException("hours", ShortClash);
        }

        stay.ExtensionHours += (int)hours;
        stay.ExtensionFeeSatang += RoomRequest.Money(input.Get("fee", 0L));
        stay.TotalAmountSatang = PriceCalculator.CalculateShort(stay.ShortPriceSatang ?? DefaultShortPrice, stay.ExtensionFeeSatang, stay.DiscountAmountSatang).TotalAmountSatang;
        await db.SaveChangesAsync(cancellationToken);
        var after = await queries.StayAsync(stay.Id, cancellationToken) ?? throw new InvalidOperationException("Stay not found after update.");
        await audit.RecordAsync("update", "stay", stay.Id, before, after, actor, cancellationToken);
        return after;
    }

    public async Task<StayDto> CheckInAsync(string id, Actor actor, CancellationToken cancellationToken)
    {
        var (stay, before) = await LoadAsync(id, cancellationToken);
        if (stay.Status != StayStatus.Booked)
        {
            throw new ValidationException("status", "Booking นี้ไม่อยู่ในสถานะรอเช็กอิน");
        }

        if (!stay.IdVerified)
        {
            throw new ValidationException("id_verified", "ต้องตรวจสอบบัตรประชาชนก่อนเช็กอิน");
        }

        if (await HasOverlapAsync(stay.RoomId, stay.CheckInDate, stay.CheckOutDate, stay.Id, cancellationToken))
        {
            throw new ValidationException("room_id", "ห้องมีรายการเข้าพักอื่นทับซ้อน");
        }

        // Short stays share a day with other bookings, so nobody checks in while the other guest is still in the room.
        var isShort = stay.StayMode == StayModes.Short;
        if (await db.Stays.AnyAsync(s => s.RoomId == stay.RoomId && s.Id != stay.Id && s.Status == StayStatus.CheckedIn && (isShort || s.StayMode == StayModes.Short), cancellationToken))
        {
            throw new ValidationException("room_id", "ห้องนี้ยังมีผู้เข้าพักอยู่ กรุณาเช็กเอาต์ก่อน");
        }

        var after = await SetStatusAsync(stay, StayStatus.CheckedIn, null, cancellationToken);
        await audit.RecordAsync("check_in", "stay", stay.Id, before, after, actor, cancellationToken);
        return after;
    }

    public async Task<StayDto> CheckoutAsync(string id, RequestInput input, Actor actor, CancellationToken cancellationToken)
    {
        var (stay, before) = await LoadAsync(id, cancellationToken);
        if (stay.Status != StayStatus.CheckedIn)
        {
            throw new ValidationException("status", "Booking นี้ยังไม่ได้เช็กอิน");
        }

        var inspection = new CheckoutInspection
        {
            Id = Guid.NewGuid(),
            StayId = stay.Id,
            KeyReturned = Coerce.ToBool(input.Get("key_returned", false)),
            RoomClean = Coerce.ToBool(input.Get("room_clean", false)),
            EquipmentComplete = Coerce.ToBool(input.Get("equipment_complete", false)),
            NoDamage = Coerce.ToBool(input.Get("no_damage", false)),
            MinibarChecked = Coerce.ToBool(input.Get("minibar_checked", false)),
            InspectionNote = Coerce.Clean(input["inspection_note"]),
            InspectedBy = actor.Id,
            InspectedAt = TruncatedNow(),
        };
        if (!inspection.NoDamage && inspection.InspectionNote is null)
        {
            throw new ValidationException("inspection_note", "กรุณาระบุรายละเอียดความเสียหาย");
        }

        var after = await SetStatusAsync(stay, StayStatus.CheckedOut, inspection, cancellationToken);
        await audit.RecordAsync("check_out", "stay", stay.Id, before, after, actor, cancellationToken);
        return after;
    }

    /// <summary>Hard delete with feedback, inspection, attachment and ID photo rows (and the ID photo file); frees the room if the guest was checked in.</summary>
    public async Task DeleteAsync(string id, Actor actor, CancellationToken cancellationToken)
    {
        var (stay, before) = await LoadAsync(id, cancellationToken);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.Feedbacks.Where(f => f.StayId == stay.Id).ExecuteDeleteAsync(cancellationToken);
            await db.CheckoutInspections.Where(i => i.StayId == stay.Id).ExecuteDeleteAsync(cancellationToken);
            await db.Attachments.Where(a => a.StayId == stay.Id).ExecuteDeleteAsync(cancellationToken);
            await idPhotos.DeleteFilesForStaysAsync(new[] { stay.Id }.AsQueryable(), cancellationToken);
            await db.StayIdPhotos.Where(p => p.StayId == stay.Id).ExecuteDeleteAsync(cancellationToken);
            await db.Stays.IgnoreQueryFilters().Where(s => s.Id == stay.Id).ExecuteDeleteAsync(cancellationToken);
            if (stay.Status == StayStatus.CheckedIn)
            {
                var room = await db.Rooms.IgnoreQueryFilters().FirstAsync(r => r.Id == stay.RoomId, cancellationToken);
                room.Status = 0;
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        db.Entry(stay).State = EntityState.Detached;
        await audit.RecordAsync("delete", "stay", stay.Id, before, null, actor, cancellationToken);
    }

    /// <summary>Half-open range overlap with booked/checked-in stays of the room: same-day turnover is allowed.</summary>
    public Task<bool> HasOverlapAsync(Guid roomId, DateOnly from, DateOnly to, Guid? except, CancellationToken cancellationToken) =>
        db.Stays.AnyAsync(
            s => s.RoomId == roomId
                && (s.Status == StayStatus.Booked || s.Status == StayStatus.CheckedIn)
                && s.CheckInDate < to
                && s.CheckOutDate > from
                && (except == null || s.Id != except),
            cancellationToken);

    /// <summary>Whether another booked or checked-in short stay of the room on <paramref name="day"/> overlaps the time window.</summary>
    private async Task<bool> HasShortClashAsync(Guid roomId, DateOnly day, string startTime, int hours, Guid? except, CancellationToken cancellationToken)
    {
        var others = await db.Stays
            .Where(s => s.RoomId == roomId
                && s.StayMode == StayModes.Short
                && s.CheckInDate == day
                && (s.Status == StayStatus.Booked || s.Status == StayStatus.CheckedIn)
                && (except == null || s.Id != except))
            .Select(s => new { s.StartTime, s.DurationHours, s.ExtensionHours })
            .ToListAsync(cancellationToken);
        var start = Minutes(startTime);
        var end = start + (hours * 60);
        return others.Any(o =>
        {
            var otherStart = Minutes(o.StartTime ?? "00:00");
            var otherEnd = otherStart + (((o.DurationHours ?? Settings.Hours) + o.ExtensionHours) * 60);
            return start < otherEnd && otherStart < end;
        });
    }

    private static int Minutes(string time) => (int.Parse(time[..2], System.Globalization.CultureInfo.InvariantCulture) * 60) + int.Parse(time[3..5], System.Globalization.CultureInfo.InvariantCulture);

    private ShortStayOptions Settings => shortStay.Value;

    private long DefaultShortPrice => (long)Math.Round(Math.Max(0, Settings.PriceBaht) * 100);

    private async Task<StayDto> SetStatusAsync(Stay stay, int status, CheckoutInspection? inspection, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.IgnoreQueryFilters().FirstAsync(r => r.Id == stay.RoomId, cancellationToken);
        stay.Status = status;
        room.Status = status == StayStatus.CheckedIn ? 1 : 0;
        if (inspection is not null)
        {
            db.CheckoutInspections.RemoveRange(await db.CheckoutInspections.Where(i => i.StayId == stay.Id).ToListAsync(cancellationToken));
            db.CheckoutInspections.Add(inspection);
        }

        await db.SaveChangesAsync(cancellationToken);
        return await queries.StayAsync(stay.Id, cancellationToken) ?? throw new InvalidOperationException("Stay not found after update.");
    }

    private async Task<Guest> FindOrCreateGuestAsync(StayInput data, CancellationToken cancellationToken)
    {
        var normalized = Coerce.Digits(data.Phone);
        var guest = await db.Guests.FirstOrDefaultAsync(g => g.NormalizedPhone == normalized, cancellationToken);
        if (guest is not null)
        {
            return guest;
        }

        guest = new Guest
        {
            Id = Guid.NewGuid(),
            Name = data.GuestName,
            Phone = data.Phone,
            NormalizedPhone = normalized,
            CustomerType = Guest.DefaultCustomerType,
            IsRegular = false,
        };
        db.Guests.Add(guest);
        await db.SaveChangesAsync(cancellationToken);
        return guest;
    }

    private async Task<(Stay Stay, StayDto Before)> LoadAsync(string id, CancellationToken cancellationToken)
    {
        var stay = await FindAsync(id, cancellationToken);
        var before = stay is null ? null : await queries.StayAsync(stay.Id, cancellationToken);
        return stay is null || before is null ? throw new NotFoundException(BookingNotFound) : (stay, before);
    }

    private Task<Stay?> FindAsync(string id, CancellationToken cancellationToken) =>
        Guid.TryParse(id, out var key) ? db.Stays.FirstOrDefaultAsync(s => s.Id == key, cancellationToken) : Task.FromResult<Stay?>(null);

    private DateTimeOffset TruncatedNow()
    {
        var now = clock.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    private static StayWithPriceDto WithPrice(StayDto s, PriceBreakdown price) => new()
    {
        Id = s.Id,
        GuestId = s.GuestId,
        RoomId = s.RoomId,
        GuestName = s.GuestName,
        Phone = s.Phone,
        CheckInDate = s.CheckInDate,
        CheckOutDate = s.CheckOutDate,
        Guests = s.Guests,
        ExtraBed = s.ExtraBed,
        TotalAmountSatang = s.TotalAmountSatang,
        Status = s.Status,
        Note = s.Note,
        DepositAmountSatang = s.DepositAmountSatang,
        DepositPaid = s.DepositPaid,
        IdVerified = s.IdVerified,
        PetType = s.PetType,
        PetCount = s.PetCount,
        PetFeeSatang = s.PetFeeSatang,
        DiscountAmountSatang = s.DiscountAmountSatang,
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt,
        DeletedAt = s.DeletedAt,
        RoomName = s.RoomName,
        Zone = s.Zone,
        RoomType = s.RoomType,
        RoomRateSatang = s.RoomRateSatang,
        BaseGuests = s.BaseGuests,
        MaxGuests = s.MaxGuests,
        ExtraGuestFeeSatang = s.ExtraGuestFeeSatang,
        IsPetFriendly = s.IsPetFriendly,
        CustomerType = s.CustomerType,
        IsRegular = s.IsRegular,
        FeedbackRating = s.FeedbackRating,
        BookingChannel = s.BookingChannel,
        StayMode = s.StayMode,
        StartTime = s.StartTime,
        DurationHours = s.DurationHours,
        ExtensionHours = s.ExtensionHours,
        ShortPriceSatang = s.ShortPriceSatang,
        ExtensionFeeSatang = s.ExtensionFeeSatang,
        PriceBreakdown = price,
    };
}
