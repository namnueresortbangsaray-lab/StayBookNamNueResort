using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using StayBook.Helpers.Identity;
using StayBook.Models.Entities;

namespace StayBook.Tests.Integration;

[Collection(WebCollection.Name)]
public sealed class WebTests : IClassFixture<StayBookFactory>
{
    private readonly StayBookFactory app;

    public WebTests(StayBookFactory app) => this.app = app;

    [Fact]
    public async Task LoginPageAnswersGetAndHeadInThai()
    {
        using var client = app.CreateBrowser();
        var get = await client.GetAsync("/login");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var login = await get.Content.ReadAsStringAsync();
        Assert.Contains("<title>เข้าสู่ระบบ · Stay Book · น้ำเหนือรีสอร์ท</title>", login, StringComparison.Ordinal);
        // Staff pages follow the theme switch; only the guest feedback page locks the light theme.
        Assert.Contains("data-theme-lock=\"false\"", login, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/login"))).StatusCode);
    }

    [Fact]
    public async Task SecurityHeadersAreSet()
    {
        using var client = app.CreateBrowser();
        var response = await client.GetAsync("/login");
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("script-src 'self' 'nonce-", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnonymousUsersAreRedirectedOrGet401Json()
    {
        using var client = app.CreateBrowser();
        var page = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal("/login", page.Headers.Location?.OriginalString);

        var api = await client.GetAsync("/api/v1/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        var body = await Browser.EnvelopeAsync(api);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal("กรุณาเข้าสู่ระบบ", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task UnknownPathsAre404ForEveryone()
    {
        using var client = app.CreateBrowser();
        var html = await client.GetAsync("/does-not-exist.html");
        Assert.Equal(HttpStatusCode.NotFound, html.StatusCode);
        Assert.Contains("ไม่พบหน้าที่ต้องการ", await html.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var api = await client.GetAsync("/api/v1/nope");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Equal("ไม่พบหน้าที่ต้องการ", (await Browser.EnvelopeAsync(api)).GetProperty("message").GetString());
    }

    [Fact]
    public async Task PostWithoutCsrfTokenIs419()
    {
        using var client = app.CreateBrowser();
        var login = await Browser.PostLoginAsync(client, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword, withToken: false);
        Assert.Equal((HttpStatusCode)419, login.StatusCode);

        await Browser.SignInAsync(client, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var api = await Browser.SendJsonAsync(client, HttpMethod.Post, "/api/v1/rooms", new { }, token: null);
        Assert.Equal((HttpStatusCode)419, api.StatusCode);
        Assert.Equal("เซสชันหมดอายุ กรุณาลองใหม่", (await Browser.EnvelopeAsync(api)).GetProperty("message").GetString());
    }

    [Fact]
    public async Task WrongPasswordShowsErrorOnLoginPage()
    {
        using var client = app.CreateBrowser();
        var response = await Browser.PostLoginAsync(client, "nobody@staybook.local", "wrong");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("อีเมลหรือรหัสผ่านไม่ถูกต้อง", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HousekeepingCanCheckOutButNotBook()
    {
        await app.AddUserAsync("keeper@staybook.local", Roles.Housekeeping, "Housekeeping123!");
        using var client = app.CreateBrowser();
        var token = await Browser.SignInAsync(client, "keeper@staybook.local", "Housekeeping123!");

        var forbidden = await Browser.SendJsonAsync(client, HttpMethod.Post, "/api/v1/stays", new { }, token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("ไม่มีสิทธิ์ดำเนินการ", (await Browser.EnvelopeAsync(forbidden)).GetProperty("message").GetString());

        var allowed = await Browser.SendJsonAsync(client, HttpMethod.Post, $"/api/v1/stays/{Guid.NewGuid()}/checkout", new { no_damage = true }, token);
        Assert.Equal(HttpStatusCode.NotFound, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/snapshot")).StatusCode);
    }

    [Fact]
    public async Task AdminsManageAccountsAndDeactivationEndsSessions()
    {
        await app.AddUserAsync("desk-users@staybook.local", Roles.FrontDesk, "FrontDesk12345!");
        using var desk = app.CreateBrowser();
        await Browser.SignInAsync(desk, "desk-users@staybook.local", "FrontDesk12345!");
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.GetAsync("/api/v1/users")).StatusCode);

        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/users",
            new { name = "พนักงานใหม่", email = "new-staff@staybook.local", role = Roles.Housekeeping, password = "first password 1", confirm_password = "first password 1" }, token);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var data = (await Browser.EnvelopeAsync(created)).GetProperty("data");
        Assert.False(data.TryGetProperty("password_hash", out _));
        var id = data.GetProperty("id").GetString();

        using var staff = app.CreateBrowser();
        await Browser.SignInAsync(staff, "new-staff@staybook.local", "first password 1");
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/v1/snapshot")).StatusCode);

        var deactivated = await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/users/{id}",
            new { name = "พนักงานใหม่", email = "new-staff@staybook.local", role = Roles.Housekeeping, active = false }, token);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync("/api/v1/snapshot")).StatusCode);
        var again = await Browser.PostLoginAsync(app.CreateBrowser(), "new-staff@staybook.local", "first password 1");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task ChangingOwnPasswordKeepsThisSessionAndRetiresTheOldPassword()
    {
        await app.AddUserAsync("self-change@staybook.local", Roles.FrontDesk, "OldPassword123!");
        using var client = app.CreateBrowser();
        var token = await Browser.SignInAsync(client, "self-change@staybook.local", "OldPassword123!");

        var wrong = await Browser.SendJsonAsync(client, HttpMethod.Post, "/api/v1/account/password",
            new { current_password = "nope", password = "NewPassword123!", confirm_password = "NewPassword123!" }, token);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal("รหัสผ่านปัจจุบันไม่ถูกต้อง", (await Browser.EnvelopeAsync(wrong)).GetProperty("errors").GetProperty("current_password").GetString());

        var changed = await Browser.SendJsonAsync(client, HttpMethod.Post, "/api/v1/account/password",
            new { current_password = "OldPassword123!", password = "NewPassword123!", confirm_password = "NewPassword123!" }, token);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/snapshot")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Browser.PostLoginAsync(app.CreateBrowser(), "self-change@staybook.local", "OldPassword123!")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Browser.PostLoginAsync(app.CreateBrowser(), "self-change@staybook.local", "NewPassword123!")).StatusCode);
    }

    [Fact]
    public async Task BookingChannelIsOptionalValidatedAndKeptWhenNotSent()
    {
        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var roomId = await app.QueryAsync(db => db.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Id).Skip(2).FirstAsync());
        object Body(object? channel) => channel is null
            ? new { guest_name = "ทดสอบ ช่องทาง", phone = "0833333333", room_id = roomId, check_in_date = "2031-06-01", check_out_date = "2031-06-03", guests = 1 }
            : new { guest_name = "ทดสอบ ช่องทาง", phone = "0833333333", room_id = roomId, check_in_date = "2031-06-01", check_out_date = "2031-06-03", guests = 1, booking_channel = channel };
        async Task<string?> ChannelOf(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var channel = (await Browser.EnvelopeAsync(response)).GetProperty("data").GetProperty("booking_channel");
            return channel.ValueKind == System.Text.Json.JsonValueKind.Null ? null : channel.GetString();
        }

        var invalid = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", Body("tiktok"), token);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Equal("กรุณาเลือกช่องทางการจองที่ถูกต้อง", (await Browser.EnvelopeAsync(invalid)).GetProperty("errors").GetProperty("booking_channel").GetString());

        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", Body("line"), token);
        var stayId = (await Browser.EnvelopeAsync(created)).GetProperty("data").GetProperty("id").GetString();
        Assert.Equal("line", await ChannelOf(await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/stays/{stayId}", Body(null), token)));
        Assert.Null(await ChannelOf(await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/stays/{stayId}", Body(""), token)));
        Assert.Equal("page_chat", await ChannelOf(await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/stays/{stayId}", Body("page_chat"), token)));
        Assert.Equal("page_chat", await app.QueryAsync(db => db.Stays.Where(x => x.Id == Guid.Parse(stayId!)).Select(x => x.BookingChannel).SingleAsync()));
    }

    [Fact]
    public async Task IdPhotosAreUploadedByBookingStaffAndViewedBySignedInStaffOnly()
    {
        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var roomId = await app.QueryAsync(db => db.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Id).Skip(1).FirstAsync());
        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", new
        {
            guest_name = "ทดสอบ รูปบัตร",
            phone = "0822222222",
            room_id = roomId,
            check_in_date = "2031-05-01",
            check_out_date = "2031-05-02",
            guests = 1,
            id_verified = true,
        }, token);
        var stayId = (await Browser.EnvelopeAsync(created)).GetProperty("data").GetProperty("id").GetString();
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Baseline", "fixtures", "logo_square.webp"));

        async Task<HttpResponseMessage> PostAsync(HttpClient client, string csrf, byte[] content, string name)
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/stays/{stayId}/id-photo") { Content = form };
            request.Headers.Add("X-CSRF-Token", csrf);
            return await client.SendAsync(request);
        }

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(admin, token, "%PDF-1.4 test"u8.ToArray(), "id.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(admin, token, bytes, "id.webp")).StatusCode);

        var list = (await Browser.EnvelopeAsync(await admin.GetAsync("/api/v1/id-photos"))).GetProperty("data");
        Assert.Contains(list.EnumerateArray(), p => p.GetProperty("stay_id").GetString() == stayId);
        var shown = await admin.GetAsync($"/files/id-photo/{stayId}");
        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
        Assert.True(shown.Headers.CacheControl?.NoStore);
        Assert.Equal(bytes, await shown.Content.ReadAsByteArrayAsync());

        await app.AddUserAsync("keeper-photos@staybook.local", Roles.Housekeeping, "Housekeeping123!");
        using var keeper = app.CreateBrowser();
        var keeperToken = await Browser.SignInAsync(keeper, "keeper-photos@staybook.local", "Housekeeping123!");
        Assert.Equal(HttpStatusCode.OK, (await keeper.GetAsync($"/files/id-photo/{stayId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(keeper, keeperToken, bytes, "id.webp")).StatusCode);

        using var anonymous = app.CreateBrowser();
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync($"/files/id-photo/{stayId}")).StatusCode);
    }

    [Fact]
    public async Task RoomCategoriesAreReadableByStaffAndManagedOnlyWithRoomAbility()
    {
        await app.AddUserAsync("keeper-categories@staybook.local", Roles.Housekeeping, "Housekeeping123!");
        using var keeper = app.CreateBrowser();
        var keeperToken = await Browser.SignInAsync(keeper, "keeper-categories@staybook.local", "Housekeeping123!");

        var list = await keeper.GetAsync("/api/v1/room-categories");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var data = (await Browser.EnvelopeAsync(list)).GetProperty("data");
        Assert.Equal("อาคารหลัก", data.GetProperty("zones")[0].GetProperty("name").GetString());
        Assert.Equal(50_000, data.GetProperty("types")[0].GetProperty("price_satang").GetInt64());

        var forbidden = await Browser.SendJsonAsync(keeper, HttpMethod.Post, "/api/v1/room-zones", new { name = "ริมสระ" }, keeperToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var admin = app.CreateBrowser();
        var adminToken = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var invalid = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/room-types", new { name = "", price = 0 }, adminToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Equal("กรุณากรอกชื่อประเภทห้อง", (await Browser.EnvelopeAsync(invalid)).GetProperty("errors").GetProperty("name").GetString());
    }

    [Fact]
    public async Task LegacyBcryptPasswordStillWorksAndIsUpgraded()
    {
        var legacyHash = BCrypt.Net.BCrypt.HashPassword("LegacyPassword123!", 10).Replace("$2a$", "$2y$", StringComparison.Ordinal);
        var user = await app.AddUserAsync("legacy-user@staybook.local", Roles.FrontDesk, passwordHash: legacyHash);
        using var client = app.CreateBrowser();
        await Browser.SignInAsync(client, "legacy-user@staybook.local", "LegacyPassword123!");
        var stored = await app.QueryAsync(db => db.Users.Where(u => u.Id == user.Id).Select(u => u.PasswordHash).SingleAsync());
        Assert.False(LegacyBcryptPasswordHasher.IsBcrypt(stored));

        using var again = app.CreateBrowser();
        await Browser.SignInAsync(again, "legacy-user@staybook.local", "LegacyPassword123!");
    }

    [Fact]
    public async Task UploadIsSniffedStoredPrivatelyAndDownloadedAfterAuthorization()
    {
        using var client = app.CreateBrowser();
        var token = await Browser.SignInAsync(client, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var roomId = await app.QueryAsync(db => db.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Id).FirstAsync());
        var created = await Browser.SendJsonAsync(client, HttpMethod.Post, "/api/v1/stays", new
        {
            guest_name = "ทดสอบ อัปโหลด",
            phone = "0811111111",
            room_id = roomId,
            check_in_date = "2031-03-01",
            check_out_date = "2031-03-02",
            guests = 1,
        }, token);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var stayId = (await Browser.EnvelopeAsync(created)).GetProperty("data").GetProperty("id").GetString();

        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Baseline", "fixtures", "logo_square.webp"));
        using var image = new MultipartFormDataContent { { new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }, "file", "รูป บัตร.webp" } };
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/stays/{stayId}/attachments") { Content = image };
        upload.Headers.Add("X-CSRF-Token", token);
        var uploaded = await client.SendAsync(upload);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var data = (await Browser.EnvelopeAsync(uploaded)).GetProperty("data");
        Assert.Equal("image/webp", data.GetProperty("mime_type").GetString());
        var storedName = data.GetProperty("stored_name").GetString()!;
        Assert.Matches("^[0-9a-f]{48}\\.webp$", storedName);
        Assert.True(File.Exists(Path.Combine(app.Root, "uploads", storedName)));

        var download = await client.GetAsync($"/files/{data.GetProperty("id").GetString()}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/webp", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());

        using var anonymous = app.CreateBrowser();
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync($"/files/{data.GetProperty("id").GetString()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/uploads/{storedName}")).StatusCode);

        using var text = new MultipartFormDataContent { { new StringContent("not an image"), "file", "fake.png" } };
        using var bad = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/stays/{stayId}/attachments") { Content = text };
        bad.Headers.Add("X-CSRF-Token", token);
        var rejected = await client.SendAsync(bad);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        Assert.Equal("ประเภทไฟล์ไม่ได้รับอนุญาต", (await Browser.EnvelopeAsync(rejected)).GetProperty("errors").GetProperty("file").GetString());
    }

    [Fact]
    public async Task CsvExportHasBomAndThaiHeader()
    {
        using var client = app.CreateBrowser();
        await Browser.SignInAsync(client, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var response = await client.GetAsync("/api/v1/reports/bookings.csv");
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.StartsWith("\"Booking ID\",ชื่อลูกค้า", System.Text.Encoding.UTF8.GetString(bytes[3..]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LogoutEndsTheSession()
    {
        using var client = app.CreateBrowser();
        var token = await Browser.SignInAsync(client, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var logout = await client.PostAsync("/logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = token }));
        Assert.Equal("/login", logout.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/snapshot")).StatusCode);
    }

    [Fact]
    public async Task HealthReportsOk()
    {
        using var client = app.CreateBrowser();
        Assert.Equal("ok\n", await client.GetStringAsync("/health"));
    }

    [Fact]
    public async Task GuestsAnswerFeedbackThroughTheirLinkWithoutSigningIn()
    {
        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var roomId = await app.QueryAsync(db => db.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Id).Skip(2).FirstAsync());
        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", new
        {
            guest_name = "ทดสอบ แบบประเมิน",
            phone = "0833333333",
            room_id = roomId,
            check_in_date = "2031-07-01",
            check_out_date = "2031-07-03",
            guests = 1,
            id_verified = true,
        }, token);
        var stayId = (await Browser.EnvelopeAsync(created)).GetProperty("data").GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.GetAsync($"/api/v1/stays/{stayId}/feedback-link")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Browser.SendJsonAsync(admin, HttpMethod.Post, $"/api/v1/stays/{stayId}/check-in", new { }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Browser.SendJsonAsync(admin, HttpMethod.Post, $"/api/v1/stays/{stayId}/checkout", new { no_damage = true }, token)).StatusCode);

        var link = (await Browser.EnvelopeAsync(await admin.GetAsync($"/api/v1/stays/{stayId}/feedback-link"))).GetProperty("data");
        var path = new Uri(link.GetProperty("url").GetString()!).AbsolutePath;
        Assert.StartsWith("/feedback/", path, StringComparison.Ordinal);

        using var guest = app.CreateBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser.SendJsonAsync(guest, HttpMethod.Get, $"/api/v1/stays/{stayId}/feedback-link", new { }, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/feedback/made-up")).StatusCode);

        var page = await guest.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        var form = await page.Content.ReadAsStringAsync();
        Assert.Contains("ความพึงพอใจโดยรวม", form, StringComparison.Ordinal);
        Assert.Contains("data-theme-lock=\"true\"", form, StringComparison.Ordinal);

        var answer = new Dictionary<string, string>
        {
            ["overall_rating"] = "4",
            ["cleanliness_rating"] = "5",
            ["service_rating"] = "4",
            ["facility_rating"] = "3",
            ["would_return"] = "yes",
            ["comment"] = "วิวสวย",
        };
        Assert.Equal((HttpStatusCode)419, (await guest.PostAsync(path, new FormUrlEncodedContent(answer))).StatusCode);

        var csrf = await Browser.TokenAsync(guest, path);
        var incomplete = await guest.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["_token"] = csrf, ["overall_rating"] = "4" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incomplete.StatusCode);
        Assert.Contains("กรุณาเลือกคะแนน 1–5", await incomplete.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var sent = await guest.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>(answer) { ["_token"] = csrf }));
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.Equal(path, sent.Headers.Location?.OriginalString);
        Assert.Contains("ขอบคุณสำหรับคำแนะนำ", await guest.GetStringAsync(path), StringComparison.Ordinal);
        Assert.Contains("Thank you for your feedback", await guest.GetStringAsync($"{path}?culture=en"), StringComparison.Ordinal);

        var summary = (await Browser.EnvelopeAsync(await admin.GetAsync("/api/v1/feedback?start=2031-07-01&end=2031-07-31"))).GetProperty("data");
        Assert.Equal(1, summary.GetProperty("response_count").GetInt32());
        Assert.Equal("วิวสวย", summary.GetProperty("items")[0].GetProperty("comment").GetString());
        Assert.True((await Browser.EnvelopeAsync(await admin.GetAsync($"/api/v1/stays/{stayId}/feedback-link"))).GetProperty("data").GetProperty("submitted").GetBoolean());
    }

    [Fact]
    public async Task ReceiptPageIsFilledFromTheBookingForStaffWhoBook()
    {
        using var anonymous = app.CreateBrowser();
        var redirect = await anonymous.GetAsync("/receipt");
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.StartsWith("/login", redirect.Headers.Location?.OriginalString, StringComparison.Ordinal);

        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var roomId = await app.QueryAsync(db => db.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Id).Skip(3).FirstAsync());
        var roomName = await app.QueryAsync(db => db.Rooms.Where(r => r.Id == roomId).Select(r => r.Name).FirstAsync());
        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", new
        {
            guest_name = "บริษัท ใบเสร็จ จำกัด",
            phone = "0844444444",
            room_id = roomId,
            check_in_date = "2031-08-01",
            check_out_date = "2031-08-04",
            guests = 1,
        }, token);
        var stay = (await Browser.EnvelopeAsync(created)).GetProperty("data");
        var stayId = stay.GetProperty("id").GetString();
        var amount = (stay.GetProperty("total_amount_satang").GetInt64() / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        var page = await admin.GetAsync($"/receipt?stay={stayId}");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        var html = await page.Content.ReadAsStringAsync();
        // "ได้รับเงินจาก" is left empty for staff to write the payer (usually a company).
        Assert.Contains("name=\"received_from\" maxlength=\"120\" aria-describedby", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"ค่าห้องพัก ห้อง {roomName} จำนวน 3 คืน\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"from\" value=\"2031-08-01\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"to\" value=\"2031-08-04\"", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{amount}\"", html, StringComparison.Ordinal);
        Assert.Contains("192/1 หมู่ 3 ต. บางเสร่ อ. สัตหีบ จ.ชลบุรี 20250", html, StringComparison.Ordinal);

        // An unknown or malformed booking id gives a blank receipt rather than an error.
        var blank = await (await admin.GetAsync("/receipt?stay=not-a-booking")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("บริษัท ใบเสร็จ จำกัด", blank, StringComparison.Ordinal);

        await app.AddUserAsync("keeper-receipt@staybook.local", Roles.Housekeeping, "Housekeeping123!");
        using var keeper = app.CreateBrowser();
        await Browser.SignInAsync(keeper, "keeper-receipt@staybook.local", "Housekeeping123!");
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.GetAsync($"/receipt?stay={stayId}")).StatusCode);
    }

    [Fact]
    public async Task StaffTellAdminsWhatTheyNeedAndOnlyAdminsMarkTheMessages()
    {
        await app.AddUserAsync("desk-suggest@staybook.local", Roles.FrontDesk, "FrontDesk12345!");
        using var desk = app.CreateBrowser();
        var deskToken = await Browser.SignInAsync(desk, "desk-suggest@staybook.local", "FrontDesk12345!");

        var invalid = await Browser.SendJsonAsync(desk, HttpMethod.Post, "/api/v1/suggestions", new { kind = "other", message = "  " }, deskToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        var errors = (await Browser.EnvelopeAsync(invalid)).GetProperty("errors");
        Assert.Equal("กรุณาเลือกประเภทข้อความ", errors.GetProperty("kind").GetString());
        Assert.Equal("กรุณาพิมพ์ข้อความ", errors.GetProperty("message").GetString());

        var sent = await Browser.SendJsonAsync(desk, HttpMethod.Post, "/api/v1/suggestions", new { kind = "bug", message = "กดบันทึก Booking แล้วหน้าค้าง" }, deskToken);
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var data = (await Browser.EnvelopeAsync(sent)).GetProperty("data");
        Assert.Equal("new", data.GetProperty("status").GetString());
        var id = data.GetProperty("id").GetString();
        var deskId = data.GetProperty("user_id").GetString();

        var mine = (await Browser.EnvelopeAsync(await desk.GetAsync("/api/v1/suggestions"))).GetProperty("data");
        Assert.All(mine.EnumerateArray(), x => Assert.Equal(deskId, x.GetProperty("user_id").GetString()));
        Assert.Contains(mine.EnumerateArray(), x => x.GetProperty("id").GetString() == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await Browser.SendJsonAsync(desk, HttpMethod.Put, $"/api/v1/suggestions/{id}", new { status = "done" }, deskToken)).StatusCode);

        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var inbox = (await Browser.EnvelopeAsync(await admin.GetAsync("/api/v1/suggestions"))).GetProperty("data");
        Assert.Contains(inbox.EnumerateArray(), x => x.GetProperty("id").GetString() == id && x.GetProperty("user_name").GetString() == Roles.FrontDesk);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/suggestions/{id}", new { status = "later" }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/suggestions/{Guid.NewGuid()}", new { status = "done" }, token)).StatusCode);
        var done = await Browser.SendJsonAsync(admin, HttpMethod.Put, $"/api/v1/suggestions/{id}", new { status = "done" }, token);
        Assert.Equal("done", (await Browser.EnvelopeAsync(done)).GetProperty("data").GetProperty("status").GetString());

        var key = Guid.Parse(id!);
        Assert.Equal(2, await app.QueryAsync(db => db.AuditLogs.CountAsync(a => a.EntityType == "suggestion" && a.EntityId == key)));
    }

    [Fact]
    public async Task GuestsAnswerFromTheRoomQrCodeForTheBookingStayingThere()
    {
        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        // A room of its own, so no other test has a guest in it today.
        var newRoom = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/rooms", new { name = "QR1", zone = "ทดสอบ QR", type = "เตียงคู่", price = 500, base_guests = 2, max_guests = 2 }, token);
        var room = new { Id = Guid.Parse((await Browser.EnvelopeAsync(newRoom)).GetProperty("data").GetProperty("id").GetString()!), Name = "QR1" };
        var sheet = await admin.GetStringAsync("/feedback-qr");
        Assert.Contains("data:image/png;base64,", sheet, StringComparison.Ordinal);
        var card = sheet[sheet.IndexOf($"aria-label=\"ห้อง {room.Name}\"", StringComparison.Ordinal)..];
        var path = new Uri(System.Text.RegularExpressions.Regex.Match(card, "href=\"([^\"]+/feedback/room/[^\"]+)\"").Groups[1].Value).AbsolutePath;

        using var guest = app.CreateBrowser();
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/feedback/room/made-up")).StatusCode);
        // A room code is not a booking link.
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(path.Replace("/room/", "/", StringComparison.Ordinal))).StatusCode);
        Assert.Contains("ยังไม่มีการเข้าพักในระบบ", await guest.GetStringAsync(path), StringComparison.Ordinal);

        var today = (await Browser.EnvelopeAsync(await admin.GetAsync("/api/v1/snapshot"))).GetProperty("data").GetProperty("today").GetString()!;
        var checkOut = DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture).AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", new
        {
            guest_name = "ทดสอบ คิวอาร์ห้อง",
            phone = "0855555555",
            room_id = room.Id,
            check_in_date = today,
            check_out_date = checkOut,
            guests = 1,
            id_verified = true,
        }, token);
        var stayId = Guid.Parse((await Browser.EnvelopeAsync(created)).GetProperty("data").GetProperty("id").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await Browser.SendJsonAsync(admin, HttpMethod.Post, $"/api/v1/stays/{stayId}/check-in", new { }, token)).StatusCode);

        var form = await guest.GetStringAsync(path);
        Assert.Contains("name=\"overall_rating\"", form, StringComparison.Ordinal);
        Assert.DoesNotContain("คิวอาร์ห้อง", form, StringComparison.Ordinal);
        var csrf = await Browser.TokenAsync(guest, path);
        var sent = await guest.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_token"] = csrf,
            ["overall_rating"] = "5",
            ["cleanliness_rating"] = "5",
            ["service_rating"] = "4",
            ["facility_rating"] = "4",
            ["would_return"] = "yes",
            ["nickname"] = "น้องเอ 😊",
            ["comment"] = "สะอาดมาก 👍",
        }));
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.Contains("ขอบคุณสำหรับคำแนะนำ", await guest.GetStringAsync(path), StringComparison.Ordinal);
        var saved = await app.QueryAsync(db => db.Feedbacks.Where(f => f.StayId == stayId).Select(f => new { f.OverallRating, f.Nickname, f.Comment }).SingleAsync());
        Assert.Equal(5, saved.OverallRating);
        Assert.Equal("น้องเอ", saved.Nickname);
        Assert.Equal("สะอาดมาก", saved.Comment);

        Assert.Equal(HttpStatusCode.OK, (await Browser.SendJsonAsync(admin, HttpMethod.Delete, $"/api/v1/stays/{stayId}", new { }, token)).StatusCode);
    }
    [Fact]
    public async Task DepositIsMarkedReceivedInOneStep()
    {
        using var admin = app.CreateBrowser();
        var token = await Browser.SignInAsync(admin, StayBookFactory.AdminEmail, StayBookFactory.AdminPassword);
        var roomId = await app.QueryAsync(db => db.Rooms.OrderBy(r => r.SortOrder).Select(r => r.Id).Skip(1).FirstAsync());
        var created = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", new
        {
            guest_name = "ทดสอบ มัดจำ",
            phone = "0866666666",
            room_id = roomId,
            check_in_date = "2031-09-01",
            check_out_date = "2031-09-03",
            guests = 1,
            deposit_amount = 300,
            deposit_paid = false,
        }, token);
        var stay = (await Browser.EnvelopeAsync(created)).GetProperty("data");
        var id = stay.GetProperty("id").GetString();
        Assert.False(stay.GetProperty("deposit_paid").GetBoolean());

        var paid = await Browser.SendJsonAsync(admin, HttpMethod.Post, $"/api/v1/stays/{id}/deposit-paid", new { }, token);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.True((await Browser.EnvelopeAsync(paid)).GetProperty("data").GetProperty("deposit_paid").GetBoolean());
        var key = Guid.Parse(id!);
        Assert.Equal(1, await app.QueryAsync(db => db.AuditLogs.CountAsync(a => a.EntityType == "stay" && a.EntityId == key && a.Action == "update")));

        var noDeposit = await Browser.SendJsonAsync(admin, HttpMethod.Post, "/api/v1/stays", new { guest_name = "ไม่มี มัดจำ", phone = "0867777777", room_id = roomId, check_in_date = "2031-09-05", check_out_date = "2031-09-06", guests = 1 }, token);
        var other = (await Browser.EnvelopeAsync(noDeposit)).GetProperty("data").GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Browser.SendJsonAsync(admin, HttpMethod.Post, $"/api/v1/stays/{other}/deposit-paid", new { }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser.SendJsonAsync(admin, HttpMethod.Post, $"/api/v1/stays/{Guid.NewGuid()}/deposit-paid", new { }, token)).StatusCode);
    }
}
