namespace StayBook.Helpers.Options;

/// <summary>Maintenance switches (<c>Maintenance__*</c>), meant for test installations only.</summary>
public sealed class MaintenanceOptions
{
    /// <summary>
    /// Shows admins the "ล้างข้อมูล Booking และลูกค้า" button on the staff accounts page and enables
    /// <c>POST /api/v1/maintenance/wipe-bookings</c>. Off by default; leave it off on the live installation.
    /// </summary>
    public bool AllowWipe { get; set; }
}
