namespace StayBook.Models.Entities;

public sealed class Stay : ICreatedAt, IUpdatedAt, ISoftDeletable
{
    public Guid Id { get; set; }
    public Guid? GuestId { get; set; }
    public Guid RoomId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public DateOnly CheckInDate { get; set; }
    public DateOnly CheckOutDate { get; set; }
    public int Guests { get; set; }
    public bool ExtraBed { get; set; }
    public long TotalAmountSatang { get; set; }
    public int Status { get; set; }
    public string? Note { get; set; }
    public long DepositAmountSatang { get; set; }
    public bool DepositPaid { get; set; }
    public bool IdVerified { get; set; }
    public string? PetType { get; set; }
    public int PetCount { get; set; }
    public long PetFeeSatang { get; set; }
    public long DiscountAmountSatang { get; set; }
    public string? BookingChannel { get; set; }

    /// <summary><see cref="StayModes"/>: overnight (v1) or a short stay of a few hours on one day.</summary>
    public string StayMode { get; set; } = StayModes.Overnight;

    /// <summary>Short stays: arrival time on the check-in date, Bangkok time <c>HH:mm</c>.</summary>
    public string? StartTime { get; set; }

    /// <summary>Short stays: hours included in the price (<c>ShortStay__Hours</c> when booked).</summary>
    public int? DurationHours { get; set; }

    /// <summary>Short stays: hours added by extensions ("ต่อเวลา").</summary>
    public int ExtensionHours { get; set; }

    /// <summary>Short stays: the price of the stay itself, before extensions and discount.</summary>
    public long? ShortPriceSatang { get; set; }

    /// <summary>Short stays: sum of the amounts charged for extensions.</summary>
    public long ExtensionFeeSatang { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Room? Room { get; set; }
    public Guest? Guest { get; set; }
    public Feedback? Feedback { get; set; }
}
