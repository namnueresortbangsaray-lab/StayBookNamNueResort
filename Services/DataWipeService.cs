using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StayBook.Context;
using StayBook.Helpers.Http;
using StayBook.Helpers.Options;
using StayBook.Helpers.Storage;
using StayBook.Models.Dtos;
using StayBook.Services.Errors;

namespace StayBook.Services;

/// <summary>
/// Clears test data (only when <c>Maintenance__AllowWipe</c> is on): every booking and guest with their check-out
/// inspections, feedback, attachments and ID card photos (rows and files). Rooms, zones, room types, staff accounts,
/// "บอกเราหน่อย" messages and the audit log stay; rooms are set back to vacant. The wipe itself is audited.
/// </summary>
public sealed class DataWipeService(AppDbContext db, IFileStorage storage, AuditService audit, IOptions<MaintenanceOptions> options, ILogger<DataWipeService> logger)
{
    /// <summary>What the admin has to type to confirm.</summary>
    public const string ConfirmPhrase = "ล้างข้อมูล";

    public async Task<DataWipeResultDto> WipeBookingsAsync(RequestInput input, Actor actor, CancellationToken cancellationToken)
    {
        if (!options.Value.AllowWipe)
        {
            // Switched off (the live installation): the endpoint behaves as if it did not exist.
            throw new NotFoundException("ไม่พบหน้าที่ต้องการ");
        }

        if (Coerce.TrimStr(input.Get("confirm", null)) != ConfirmPhrase)
        {
            throw new ValidationException("confirm", $"พิมพ์คำว่า {ConfirmPhrase} เพื่อยืนยัน");
        }

        var stays = db.Stays.IgnoreQueryFilters();
        var files = await db.Attachments.Select(a => a.StoredName)
            .Concat(db.StayIdPhotos.Select(p => p.StoredName))
            .ToListAsync(cancellationToken);
        DataWipeResultDto result;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var feedbacks = await db.Feedbacks.ExecuteDeleteAsync(cancellationToken);
            await db.CheckoutInspections.ExecuteDeleteAsync(cancellationToken);
            var attachments = await db.Attachments.ExecuteDeleteAsync(cancellationToken);
            var photos = await db.StayIdPhotos.ExecuteDeleteAsync(cancellationToken);
            var stayCount = await stays.ExecuteDeleteAsync(cancellationToken);
            var guests = await db.Guests.IgnoreQueryFilters().ExecuteDeleteAsync(cancellationToken);
            await db.Rooms.IgnoreQueryFilters().Where(r => r.Status != 0).ExecuteUpdateAsync(r => r.SetProperty(x => x.Status, 0), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            result = new DataWipeResultDto(stayCount, guests, feedbacks, attachments, photos);
        }

        // Files go after the rows are gone, so a failed wipe never leaves rows pointing at missing files.
        foreach (var name in files)
        {
            try
            {
                await storage.DeleteAsync(name, CancellationToken.None);
            }
            catch (IOException exception)
            {
                logger.LogWarning(exception, "Could not delete a stored file during the test-data wipe");
            }
        }

        db.ChangeTracker.Clear();
        await audit.RecordAsync("delete", "all_bookings", Guid.Empty, result, null, actor, cancellationToken);
        return result;
    }
}
