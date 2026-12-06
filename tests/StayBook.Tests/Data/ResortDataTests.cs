using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using StayBook.Context;
using StayBook.Data.Seed;
using StayBook.Helpers.Http;
using StayBook.Helpers.Identity;
using StayBook.Helpers.Options;
using StayBook.Models.Entities;
using StayBook.Services;
using StayBook.Services.Errors;

namespace StayBook.Tests.Data;

/// <summary>
/// Business rules and queries run against a real database, once per provider (ported from the v1
/// <c>ResortServiceTest</c>, <c>SqliteRepositoryTest</c> and <c>MigrationParityTest</c>).
/// </summary>
public abstract class ResortDataTests(IDatabaseFactory factory)
{
    [Fact]
    public async Task MigrationsMatchTheModel()
    {
        await using var s = await TestServices.CreateAsync(factory);
        Assert.False(s.Db.Database.HasPendingModelChanges());
        Assert.Empty(await s.Db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task SeedCreatesAdminRoomsAndNoOverlap()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var rooms = await s.Queries.RoomsAsync();
        Assert.Equal(["1", "2", "3", "4", "5"], rooms.Select(r => r.Name));
        Assert.Equal(Roles.Admin, s.Admin.Role);
        Assert.False(await s.Stays.HasOverlapAsync(rooms[0].Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2), null, default));
    }

    [Fact]
    public async Task CompletedStayCannotBeCreatedWithoutCheckoutWorkflow()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        await Assert.ThrowsAsync<ValidationException>(() => s.Stays.SaveAsync(TestInputs.Stay(room.Id, ("status", 2L)), null, s.Admin, default));
    }

    [Fact]
    public async Task OverlappingStayIsRejectedButSameDayTurnoverIsAllowed()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        await s.Stays.SaveAsync(TestInputs.Stay(room.Id), null, s.Admin, default);

        var turnover = await s.Stays.SaveAsync(
            TestInputs.Stay(room.Id, ("guest_name", "ลูกค้า ถัดไป"), ("phone", "0899999999"), ("check_in_date", "2030-01-12"), ("check_out_date", "2030-01-13")),
            null, s.Admin, default);
        Assert.Equal(new DateOnly(2030, 1, 12), turnover.CheckInDate);

        var overlap = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.SaveAsync(
            TestInputs.Stay(room.Id, ("guest_name", "ลูกค้า ชนกัน"), ("phone", "0877777777"), ("check_in_date", "2030-01-11"), ("check_out_date", "2030-01-13")),
            null, s.Admin, default));
        Assert.Equal("ห้องนี้มี Booking ทับซ้อนในช่วงวันที่เลือก", overlap.Errors["room_id"]);
    }

    [Fact]
    public async Task ShortStaysTakeHoursOnOneDayAndCanBeExtended()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        await s.Stays.SaveAsync(TestInputs.Stay(room.Id), null, s.Admin, default);
        RequestInput Short(string day, string time, string phone, params (string Key, object? Value)[] more) =>
            TestInputs.Stay(room.Id, [("stay_mode", "short"), ("check_in_date", day), ("check_out_date", ""), ("start_time", time), ("phone", phone), .. more]);

        // The overnight stay covers all of 11 January; on its check-out day the room is free for a short stay.
        var covered = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.SaveAsync(Short("2030-01-11", "14:00", "0811111111"), null, s.Admin, default));
        Assert.Equal("ห้องนี้มี Booking ทับซ้อนในช่วงวันที่เลือก", covered.Errors["room_id"]);
        var first = await s.Stays.SaveAsync(Short("2030-01-12", "14:00", "0811111111", ("pet_count", 2L), ("pet_type", "สุนัข"), ("extra_bed", true)), null, s.Admin, default);
        Assert.Equal(StayModes.Short, first.StayMode);
        Assert.Equal(first.CheckInDate, first.CheckOutDate);
        Assert.Equal(("14:00", 2, 20_000L), (first.StartTime, first.DurationHours ?? 0, first.TotalAmountSatang));
        Assert.Equal((0, false), (first.PetCount, first.ExtraBed));

        var clash = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.SaveAsync(Short("2030-01-12", "15:00", "0822222222"), null, s.Admin, default));
        Assert.Equal("ห้องนี้มีการพักชั่วคราวทับซ้อนในช่วงเวลาที่เลือก", clash.Errors["start_time"]);
        var second = await s.Stays.SaveAsync(Short("2030-01-12", "16:00", "0822222222", ("short_price", "250")), null, s.Admin, default);
        Assert.Equal(25_000, second.TotalAmountSatang);
        var missing = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.SaveAsync(Short("2030-01-13", "", "0833333333"), null, s.Admin, default));
        Assert.Equal("กรุณาระบุเวลาเข้าพัก", missing.Errors["start_time"]);

        // Extending the first stay would run into the second; the second can be extended, with the charge added.
        var blocked = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.ExtendShortStayAsync(first.Id.ToString(), new RequestInput(new Dictionary<string, object?> { ["hours"] = 1L, ["fee"] = "100" }), s.Admin, default));
        Assert.Equal("ห้องนี้มีการพักชั่วคราวทับซ้อนในช่วงเวลาที่เลือก", blocked.Errors["hours"]);
        var extended = await s.Stays.ExtendShortStayAsync(second.Id.ToString(), new RequestInput(new Dictionary<string, object?> { ["hours"] = 1L, ["fee"] = "100.50" }), s.Admin, default);
        Assert.Equal((1, 10_050L, 35_050L), (extended.ExtensionHours, extended.ExtensionFeeSatang, extended.TotalAmountSatang));
        var edited = await s.Stays.SaveAsync(Short("2030-01-12", "16:00", "0822222222", ("discount_amount", "50")), second.Id.ToString(), s.Admin, default);
        Assert.Equal((1, 30_050L), (edited.ExtensionHours, edited.TotalAmountSatang));

        // One guest in the room at a time.
        await s.Stays.SaveAsync(Short("2030-01-12", "14:00", "0811111111", ("id_verified", true)), first.Id.ToString(), s.Admin, default);
        await s.Stays.SaveAsync(Short("2030-01-12", "16:00", "0822222222", ("id_verified", true), ("discount_amount", "50")), second.Id.ToString(), s.Admin, default);
        await s.Stays.CheckInAsync(first.Id.ToString(), s.Admin, default);
        var busy = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.CheckInAsync(second.Id.ToString(), s.Admin, default));
        Assert.Equal("ห้องนี้ยังมีผู้เข้าพักอยู่ กรุณาเช็กเอาต์ก่อน", busy.Errors["room_id"]);
        await s.Stays.CheckoutAsync(first.Id.ToString(), new RequestInput(new Dictionary<string, object?> { ["no_damage"] = true }), s.Admin, default);
        Assert.Equal(StayStatus.CheckedIn, (await s.Stays.CheckInAsync(second.Id.ToString(), s.Admin, default)).Status);
    }

    [Fact]
    public async Task BookingCompletesCreateCheckInCheckoutLifecycle()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        var created = await s.Stays.SaveAsync(TestInputs.Stay(room.Id, ("id_verified", true)), null, s.Admin, default);
        Assert.Equal(StayStatus.Booked, created.Status);
        Assert.Equal(100_000, created.PriceBreakdown.RoomTotalSatang);

        var checkedIn = await s.Stays.CheckInAsync(created.Id.ToString(), s.Admin, default);
        Assert.Equal(StayStatus.CheckedIn, checkedIn.Status);
        Assert.Equal(1, (await s.Queries.RoomAsync(room.Id))!.Status);

        var checkedOut = await s.Stays.CheckoutAsync(created.Id.ToString(), TestInputs.Input(("key_returned", true), ("room_clean", true), ("equipment_complete", true), ("no_damage", true), ("minibar_checked", true)), s.Admin, default);
        Assert.Equal(StayStatus.CheckedOut, checkedOut.Status);
        Assert.Equal(0, (await s.Queries.RoomAsync(room.Id))!.Status);

        // Staff no longer record feedback; rows already in the table (e.g. imported from v1) are still read.
        s.Db.Feedbacks.Add(new Feedback { Id = Guid.NewGuid(), StayId = created.Id, CleanlinessRating = 5, ServiceRating = 4, FacilityRating = 3, OverallRating = 5 });
        await s.Db.SaveChangesAsync();
        Assert.Equal(5, (await s.Queries.StayAsync(created.Id))!.FeedbackRating);

        var guest = (await s.Queries.GuestSummariesAsync()).Single();
        Assert.Equal(1, guest.CompletedStays);
        Assert.Equal(2, guest.TotalNights);

        var actions = await s.Db.AuditLogs.Select(a => a.Action).ToListAsync();
        Assert.Equal(["check_in", "check_out", "create"], actions.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task CheckoutWithDamageRequiresNote()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        var created = await s.Stays.SaveAsync(TestInputs.Stay(room.Id, ("id_verified", true), ("status", 1L)), null, s.Admin, default);
        var error = await Assert.ThrowsAsync<ValidationException>(() => s.Stays.CheckoutAsync(created.Id.ToString(), TestInputs.Input(("no_damage", false)), s.Admin, default));
        Assert.True(error.Errors.ContainsKey("inspection_note"));
    }

    [Fact]
    public async Task PendingBookingCanBeCancelled()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        var created = await s.Stays.SaveAsync(TestInputs.Stay(room.Id), null, s.Admin, default);
        Assert.NotNull(await s.Queries.StayAsync(created.Id));
        await s.Stays.DeleteAsync(created.Id.ToString(), s.Admin, default);
        Assert.Null(await s.Queries.StayAsync(created.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => s.Stays.DeleteAsync(created.Id.ToString(), s.Admin, default));
    }

    [Fact]
    public async Task SearchIsCaseInsensitiveAndMatchesThai()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        await s.Stays.SaveAsync(TestInputs.Stay(room.Id, ("guest_name", "ทดสอบ Baseline"), ("note", "Baseline NOTE")), null, s.Admin, default);

        Assert.Single(await s.Queries.SearchStaysAsync("baseline note", 0));
        Assert.Single(await s.Queries.SearchStaysAsync("ทดสอบ", null));
        Assert.Single(await s.Queries.SearchStaysAsync("อาคารหลัก", null));
        Assert.Empty(await s.Queries.SearchStaysAsync("ทดสอบ", 1));
        Assert.Empty(await s.Queries.SearchStaysAsync("ไม่มี", null));
    }

    [Fact]
    public async Task DuplicateRoomNameIsReportedAsDuplicate()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => s.Rooms.SaveAsync(
            TestInputs.Input(("name", "1"), ("zone", "Z"), ("type", "T"), ("price", 100L), ("base_guests", 1L), ("max_guests", 1L)), null, s.Admin, default));
        Assert.True(DbErrors.IsDuplicate(exception));
    }

    [Fact]
    public async Task SeedBuildsZoneAndTypeListsFromTheRooms()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var lists = await s.Categories.ListAsync(default);
        Assert.Equal(["อาคารหลัก", "โซน B"], lists.Zones.Select(z => z.Name));
        Assert.Equal([3, 2], lists.Zones.Select(z => z.RoomCount));
        Assert.Equal(["เตียงคู่", "เตียงเดี่ยว"], lists.Types.Select(t => t.Name));
        var twin = lists.Types[0];
        Assert.Equal((50_000L, 2, 3, 10_000L, false, 4), (twin.PriceSatang, twin.BaseGuests, twin.MaxGuests, twin.ExtraGuestFeeSatang, twin.IsPetFriendly, twin.RoomCount));
        Assert.Equal(0, await RoomCategorySync.AddMissingAsync(s.Db));
    }

    [Fact]
    public async Task RenamingAZoneRenamesItsRoomsAndAuditsThem()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var zone = (await s.Categories.ListAsync(default)).Zones[0];
        var saved = await s.Categories.SaveZoneAsync(TestInputs.Input(("name", "อาคาร A"), ("sort_order", 1L)), zone.Id.ToString(), s.Admin, default);
        Assert.Equal(3, saved.RoomCount);
        Assert.Equal(3, await s.Db.Rooms.CountAsync(r => r.Zone == "อาคาร A"));
        Assert.Equal(0, await s.Db.Rooms.CountAsync(r => r.Zone == "อาคารหลัก"));
        Assert.Equal(3, await s.Db.AuditLogs.CountAsync(a => a.EntityType == "room" && a.Action == "update"));
        Assert.Equal(1, await s.Db.AuditLogs.CountAsync(a => a.EntityType == "room_zone"));
    }

    [Fact]
    public async Task ACategoryInUseCannotBeDeleted()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var lists = await s.Categories.ListAsync(default);
        var zoneError = await Assert.ThrowsAsync<ValidationException>(() => s.Categories.DeleteZoneAsync(lists.Zones[0].Id.ToString(), s.Admin, default));
        Assert.Equal("มีห้องพักใช้โซนนี้อยู่ 3 ห้อง", zoneError.Errors["name"]);
        var typeError = await Assert.ThrowsAsync<ValidationException>(() => s.Categories.DeleteTypeAsync(lists.Types[1].Id.ToString(), s.Admin, default));
        Assert.Equal("มีห้องพักใช้ประเภทนี้อยู่ 1 ห้อง", typeError.Errors["name"]);

        var unused = await s.Categories.SaveZoneAsync(TestInputs.Input(("name", "ริมสระ")), null, s.Admin, default);
        await s.Categories.DeleteZoneAsync(unused.Id.ToString(), s.Admin, default);
        Assert.Equal(2, await s.Db.RoomZones.CountAsync());
        await Assert.ThrowsAsync<NotFoundException>(() => s.Categories.DeleteZoneAsync(unused.Id.ToString(), s.Admin, default));
    }

    [Fact]
    public async Task DuplicateTypeNameIsReportedAsDuplicate()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => s.Categories.SaveTypeAsync(
            TestInputs.Input(("name", "เตียงคู่"), ("price", 100L), ("base_guests", 1L), ("max_guests", 1L)), null, s.Admin, default));
        Assert.True(DbErrors.IsDuplicate(exception));
    }

    [Fact]
    public async Task SavingARoomWithNewNamesAddsThemToTheLists()
    {
        await using var s = await TestServices.CreateAsync(factory);
        await s.Rooms.SaveAsync(
            TestInputs.Input(("name", "V9"), ("zone", "ริมสระ"), ("type", "พูลวิลล่า"), ("price", 2500L), ("base_guests", 2L), ("max_guests", 4L), ("is_pet_friendly", true)),
            null, s.Admin, default);
        var lists = await s.Categories.ListAsync(default);
        Assert.Equal("ริมสระ", lists.Zones[^1].Name);
        var villa = lists.Types.Single(t => t.Name == "พูลวิลล่า");
        Assert.Equal((250_000L, 4, true, 1), (villa.PriceSatang, villa.MaxGuests, villa.IsPetFriendly, villa.RoomCount));
    }

    [Fact]
    public async Task SyncRebuildsListsFromTheRooms()
    {
        await using var s = await TestServices.CreateAsync(factory);
        await s.Db.RoomZones.ExecuteDeleteAsync();
        await s.Db.RoomTypes.ExecuteDeleteAsync();
        Assert.Equal(4, await RoomCategorySync.AddMissingAsync(s.Db));
        Assert.Equal(["อาคารหลัก", "โซน B"], await s.Db.RoomZones.OrderBy(z => z.SortOrder).Select(z => z.Name).ToListAsync());
    }

    [Fact]
    public async Task AdminsCreateAccountsWithoutStoringSecretsInTheAudit()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var user = await s.Users.CreateAsync(NewUser("นิดา ใจดี", "Nida@Resort.Test", Roles.FrontDesk), s.Admin, default);
        Assert.Equal(("nida@resort.test", Roles.FrontDesk, true), (user.Email, user.Role, user.Active));
        var stored = await s.Db.Users.SingleAsync(u => u.Id == user.Id);
        Assert.NotEqual(PasswordVerificationResult.Failed, new LegacyBcryptPasswordHasher().VerifyHashedPassword(stored, stored.PasswordHash, "correct horse battery"));
        var audit = await s.Db.AuditLogs.SingleAsync(a => a.EntityType == "user");
        Assert.DoesNotContain("password", audit.AfterJson!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stamp", audit.AfterJson!, StringComparison.OrdinalIgnoreCase);

        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => s.Users.CreateAsync(NewUser("อีกคน", "NIDA@resort.test", Roles.Housekeeping), s.Admin, default));
        Assert.True(DbErrors.IsDuplicate(duplicate));
        var weak = await Assert.ThrowsAsync<ValidationException>(() => s.Users.CreateAsync(TestInputs.Input(("name", "สั้น"), ("email", "x@y.z"), ("role", "admin"), ("password", "short"), ("confirm_password", "short")), s.Admin, default));
        Assert.Equal("รหัสผ่านต้องมีอย่างน้อย 10 ตัวอักษร", weak.Errors["password"]);
    }

    [Fact]
    public async Task AdminsCannotLockThemselvesOrTheResortOut()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var self = s.Admin.Id.ToString();
        var role = await Assert.ThrowsAsync<ValidationException>(() => s.Users.UpdateAsync(Update(s.Admin.Name, s.Admin.Email, Roles.FrontDesk, true), self, s.Admin, default));
        Assert.Equal("เปลี่ยนสิทธิ์ของบัญชีตัวเองไม่ได้", role.Errors["role"]);
        var status = await Assert.ThrowsAsync<ValidationException>(() => s.Users.UpdateAsync(Update(s.Admin.Name, s.Admin.Email, Roles.Admin, false), self, s.Admin, default));
        Assert.Equal("ปิดใช้งานบัญชีตัวเองไม่ได้", status.Errors["active"]);

        // Another account (acting as admin) still cannot demote the only active admin.
        var other = await s.Users.CreateAsync(NewUser("ผู้ช่วย", "helper@resort.test", Roles.FrontDesk), s.Admin, default);
        var helper = new Actor(other.Id, other.Name, other.Email, Roles.Admin, "127.0.0.1");
        var last = await Assert.ThrowsAsync<ValidationException>(() => s.Users.UpdateAsync(Update(s.Admin.Name, s.Admin.Email, Roles.FrontDesk, true), self, helper, default));
        Assert.Equal("ต้องมีผู้ดูแลระบบที่ใช้งานอยู่อย่างน้อย 1 คน", last.Errors["role"]);

        await s.Users.CreateAsync(NewUser("ผู้ดูแลคนที่สอง", "admin2@resort.test", Roles.Admin), s.Admin, default);
        var stampBefore = (await s.Db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Admin.Id)).SecurityStamp;
        var demoted = await s.Users.UpdateAsync(Update(s.Admin.Name, s.Admin.Email, Roles.FrontDesk, true), self, helper, default);
        Assert.Equal(Roles.FrontDesk, demoted.Role);
        Assert.NotEqual(stampBefore, (await s.Db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Admin.Id)).SecurityStamp);
    }

    [Fact]
    public async Task NewPasswordsEndOtherSessionsAndNeedTheCurrentOne()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var user = await s.Users.CreateAsync(NewUser("แม่บ้าน", "keeper@resort.test", Roles.Housekeeping), s.Admin, default);
        var entity = await s.Db.Users.SingleAsync(u => u.Id == user.Id);
        entity.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
        entity.AccessFailedCount = 5;
        var stamp = entity.SecurityStamp;
        await s.Db.SaveChangesAsync();
        Assert.NotNull((await s.Users.ListAsync(default)).Single(u => u.Id == user.Id).LockedUntil);

        await s.Users.SetPasswordAsync(TestInputs.Input(("password", "reset by admin 1"), ("confirm_password", "reset by admin 1")), user.Id.ToString(), s.Admin, default);
        await s.Db.Entry(entity).ReloadAsync();
        Assert.Equal((null, 0), (entity.LockoutEnd, entity.AccessFailedCount));
        Assert.NotEqual(stamp, entity.SecurityStamp);

        var keeper = new Actor(user.Id, user.Name, user.Email, user.Role, "127.0.0.1");
        var wrong = await Assert.ThrowsAsync<ValidationException>(() => s.Users.ChangeOwnPasswordAsync(TestInputs.Input(("current_password", "not it"), ("password", "my own secret 22"), ("confirm_password", "my own secret 22")), keeper, default));
        Assert.Equal("รหัสผ่านปัจจุบันไม่ถูกต้อง", wrong.Errors["current_password"]);
        var mismatch = await Assert.ThrowsAsync<ValidationException>(() => s.Users.ChangeOwnPasswordAsync(TestInputs.Input(("current_password", "reset by admin 1"), ("password", "my own secret 22"), ("confirm_password", "my own secret 23")), keeper, default));
        Assert.Equal("รหัสผ่านยืนยันไม่ตรงกัน", mismatch.Errors["confirm_password"]);

        var changed = await s.Users.ChangeOwnPasswordAsync(TestInputs.Input(("current_password", "reset by admin 1"), ("password", "my own secret 22"), ("confirm_password", "my own secret 22")), keeper, default);
        var hasher = new LegacyBcryptPasswordHasher();
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(changed, changed.PasswordHash, "reset by admin 1"));
        Assert.NotEqual(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(changed, changed.PasswordHash, "my own secret 22"));
        Assert.Equal(2, await s.Db.AuditLogs.CountAsync(a => a.EntityType == "user" && a.Action == "password"));
    }

    private static StayBook.Helpers.Http.RequestInput NewUser(string name, string email, string role) =>
        TestInputs.Input(("name", name), ("email", email), ("role", role), ("password", "correct horse battery"), ("confirm_password", "correct horse battery"));

    private static StayBook.Helpers.Http.RequestInput Update(string name, string email, string role, bool active) =>
        TestInputs.Input(("name", name), ("email", email), ("role", role), ("active", active));

    [Fact]
    public async Task IdPhotoIsStoredReplacedAndDeletedWithItsFile()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        var stay = await s.Stays.SaveAsync(TestInputs.Stay(room.Id), null, s.Admin, default);
        var id = stay.Id.ToString();

        var first = await s.IdPhotos.StoreAsync(id, Png(5_000), s.Admin, default);
        Assert.Null(first.DeleteAfter);
        var firstFile = Assert.Single(Directory.GetFiles(s.UploadsPath));
        Assert.StartsWith("id-", Path.GetFileName(firstFile), StringComparison.Ordinal);

        await s.IdPhotos.StoreAsync(id, Png(7_000), s.Admin, default);
        Assert.False(File.Exists(firstFile));
        Assert.Equal(7_000, (await s.Db.StayIdPhotos.SingleAsync()).SizeBytes);
        Assert.Single(Directory.GetFiles(s.UploadsPath));

        var pdf = await Assert.ThrowsAsync<ValidationException>(() => s.IdPhotos.StoreAsync(id, Upload([0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0, 0, 0, 0], 100), s.Admin, default));
        Assert.Equal("รูปบัตรต้องเป็นไฟล์ JPEG, PNG หรือ WebP", pdf.Errors["file"]);
        var big = await Assert.ThrowsAsync<ValidationException>(() => s.IdPhotos.StoreAsync(id, Png(2_097_153), s.Admin, default));
        Assert.Equal("รูปบัตรต้องเป็นไฟล์รูปขนาดไม่เกิน 2 MB", big.Errors["file"]);

        await s.IdPhotos.DeleteAsync(id, s.Admin, default);
        Assert.Empty(Directory.GetFiles(s.UploadsPath));
        Assert.Equal(["create", "delete", "update"], (await s.Db.AuditLogs.Where(a => a.EntityType == "stay_id_photo").Select(a => a.Action).ToListAsync()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task DeletingABookingOrRoomRemovesIdPhotoFiles()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var rooms = await s.Queries.RoomsAsync();
        var one = await s.Stays.SaveAsync(TestInputs.Stay(rooms[0].Id), null, s.Admin, default);
        var two = await s.Stays.SaveAsync(TestInputs.Stay(rooms[1].Id), null, s.Admin, default);
        await s.IdPhotos.StoreAsync(one.Id.ToString(), Png(1_000), s.Admin, default);
        await s.IdPhotos.StoreAsync(two.Id.ToString(), Png(1_000), s.Admin, default);

        await s.Stays.DeleteAsync(one.Id.ToString(), s.Admin, default);
        Assert.Single(Directory.GetFiles(s.UploadsPath));
        await s.Rooms.DeleteAsync(rooms[1].Id.ToString(), s.Admin, default);
        Assert.Empty(Directory.GetFiles(s.UploadsPath));
        Assert.Equal(0, await s.Db.StayIdPhotos.CountAsync());
    }

    [Fact]
    public async Task TestDataWipeRemovesBookingsAndGuestsButKeepsRoomsAndUsers()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var rooms = await s.Queries.RoomsAsync();
        var stay = await s.Stays.SaveAsync(TestInputs.Stay(rooms[0].Id, ("id_verified", true), ("status", 1L)), null, s.Admin, default);
        await s.IdPhotos.StoreAsync(stay.Id.ToString(), Png(1_000), s.Admin, default);
        s.Db.ChangeTracker.Clear();
        DataWipeService Wipe(bool allow) => new(s.Db, s.Storage, new AuditService(s.Db), Microsoft.Extensions.Options.Options.Create(new MaintenanceOptions { AllowWipe = allow }), NullLogger<DataWipeService>.Instance);

        // Switched off (the live site): as if the endpoint did not exist.
        await Assert.ThrowsAsync<NotFoundException>(() => Wipe(false).WipeBookingsAsync(TestInputs.Input(("confirm", DataWipeService.ConfirmPhrase)), s.Admin, default));
        var wrong = await Assert.ThrowsAsync<ValidationException>(() => Wipe(true).WipeBookingsAsync(TestInputs.Input(("confirm", "ok")), s.Admin, default));
        Assert.Equal("พิมพ์คำว่า ล้างข้อมูล เพื่อยืนยัน", wrong.Errors["confirm"]);
        Assert.Equal(1, await s.Db.Stays.CountAsync());

        var result = await Wipe(true).WipeBookingsAsync(TestInputs.Input(("confirm", " ล้างข้อมูล ")), s.Admin, default);
        Assert.Equal((1, 1, 1), (result.Stays, result.Guests, result.IdPhotos));
        Assert.Equal(0, await s.Db.Stays.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await s.Db.Guests.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await s.Db.StayIdPhotos.CountAsync());
        Assert.Empty(Directory.GetFiles(s.UploadsPath));
        Assert.Equal(rooms.Count, await s.Db.Rooms.CountAsync());
        Assert.Equal(0, await s.Db.Rooms.CountAsync(r => r.Status != 0));
        Assert.True(await s.Db.Users.AnyAsync());
        Assert.True(await s.Db.AuditLogs.AnyAsync(a => a.EntityType == "all_bookings" && a.Action == "delete"));
    }

    [Fact]
    public async Task IdPhotosArePurgedNinetyDaysAfterCheckout()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var rooms = await s.Queries.RoomsAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        async Task<Guid> CheckedOutAsync(Guid room, DateOnly checkOut)
        {
            var stay = await s.Stays.SaveAsync(TestInputs.Stay(room, ("check_in_date", checkOut.AddDays(-2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("check_out_date", checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("id_verified", true), ("status", 1L)), null, s.Admin, default);
            await s.Stays.CheckoutAsync(stay.Id.ToString(), TestInputs.Input(("no_damage", true)), s.Admin, default);
            await s.IdPhotos.StoreAsync(stay.Id.ToString(), Png(1_000), s.Admin, default);
            return stay.Id;
        }

        var old = await CheckedOutAsync(rooms[0].Id, today.AddDays(-92));
        var recent = await CheckedOutAsync(rooms[1].Id, today.AddDays(-30));
        var booked = await s.Stays.SaveAsync(TestInputs.Stay(rooms[2].Id), null, s.Admin, default);
        await s.IdPhotos.StoreAsync(booked.Id.ToString(), Png(1_000), s.Admin, default);

        Assert.Equal(1, await s.IdPhotos.PurgeExpiredAsync(default));
        Assert.Equal(new[] { recent, booked.Id }.Order(), (await s.Db.StayIdPhotos.Select(p => p.StayId).ToListAsync()).Order());
        Assert.Equal(2, Directory.GetFiles(s.UploadsPath).Length);
        var purge = await s.Db.AuditLogs.SingleAsync(a => a.Action == "purge");
        Assert.Equal((old, (Guid?)null, "system"), (purge.EntityId, purge.UserId, purge.IpAddress));
        Assert.Equal(recent, (await s.IdPhotos.ListAsync(default)).Single(p => p.DeleteAfter is not null).StayId);
    }

    private static Microsoft.AspNetCore.Http.FormFile Png(int size) => Upload([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0], size);

    private static Microsoft.AspNetCore.Http.FormFile Upload(byte[] header, int size)
    {
        var bytes = new byte[size];
        header.CopyTo(bytes, 0);
        return new Microsoft.AspNetCore.Http.FormFile(new MemoryStream(bytes), 0, size, "file", "id.png");
    }

    [Fact]
    public async Task DeletingRoomRemovesItsStays()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        var stay = await s.Stays.SaveAsync(TestInputs.Stay(room.Id, ("id_verified", true), ("status", 1L)), null, s.Admin, default);
        await s.Stays.CheckoutAsync(stay.Id.ToString(), TestInputs.Input(("no_damage", true)), s.Admin, default);
        await s.Rooms.DeleteAsync(room.Id.ToString(), s.Admin, default);
        Assert.Null(await s.Queries.RoomAsync(room.Id));
        Assert.Empty(await s.Queries.StaysAsync());
        Assert.Equal(0, await s.Db.CheckoutInspections.CountAsync());
    }

    [Fact]
    public async Task GuestUpdateKeepsSummaryInAudit()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        var stay = await s.Stays.SaveAsync(TestInputs.Stay(room.Id), null, s.Admin, default);
        var guest = await s.Guests.UpdateAsync(TestInputs.Input(("name", "คุณ ทดสอบ"), ("phone", "081-234-5678"), ("customer_type", "VIP"), ("is_regular", true), ("customer_note", " แพ้อาหารทะเล ")), stay.GuestId!.Value.ToString(), s.Admin, default);
        Assert.Equal("แพ้อาหารทะเล", guest.CustomerNote);
        Assert.True(guest.IsRegular);
        var audit = await s.Db.AuditLogs.SingleAsync(a => a.EntityType == "guest");
        Assert.Contains("\"stays\":[", audit.BeforeJson, StringComparison.Ordinal);
        Assert.Contains("\"customer_type\":\"VIP\"", audit.AfterJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SnapshotAnalyticsCountsBillableStays()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var room = (await s.Queries.RoomsAsync())[0];
        await s.Stays.SaveAsync(TestInputs.Stay(room.Id, ("id_verified", true), ("status", 1L), ("deposit_amount", 300L), ("deposit_paid", true)), null, s.Admin, default);
        var snapshot = await s.Snapshots.GetAsync("2030-01-01", "2030-01-31", default);
        Assert.Equal(1, snapshot.Analytics.BookingCount);
        Assert.Equal(2, snapshot.Analytics.OccupiedRoomNights);
        Assert.Equal(30_000, snapshot.Analytics.DepositReceivedSatang);
        Assert.Equal(31, snapshot.Analytics.Daily.Count);
        await Assert.ThrowsAsync<ValidationException>(() => s.Snapshots.GetAsync("2030-01-01", "2031-02-01", default));
    }

    [Fact]
    public async Task StaysCreatedInTheSameSecondKeepInsertionOrder()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var rooms = await s.Queries.RoomsAsync();
        var created = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var stay = await s.Stays.SaveAsync(TestInputs.Stay(rooms[i].Id, ("guest_name", $"ลูกค้า ลำดับ {i}")), null, s.Admin, default);
            created.Add(stay.Id);
        }

        // Timestamps have second precision (v1 format), so bookings can tie on check-in date and created_at;
        // v1 listed tied rows in insertion order.
        await s.Db.Database.ExecuteSqlRawAsync("UPDATE stays SET created_at = '2030-01-01T00:00:00+00:00'");

        Assert.Equal(created, (await s.Queries.StaysAsync()).Select(x => x.Id));
        Assert.Equal(created, (await s.Queries.SearchStaysAsync("ลำดับ", null)).Select(x => x.Id));
        Assert.Equal(created[0], (await s.Queries.GuestSummariesAsync()).Single().StayId);
    }
}
