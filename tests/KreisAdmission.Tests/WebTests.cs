using System.Net;
using System.Text.RegularExpressions;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace KreisAdmission.Tests;

/// <summary>Runs the real website against a throw-away SQLite file.</summary>
public sealed class WebTests : IClassFixture<WebTests.Site>
{
    public sealed class Site : WebApplicationFactory<Program>
    {
        readonly string dbPath = Path.Combine(Path.GetTempPath(), $"kreis-web-{Guid.NewGuid():N}.db");
        public readonly string Uploads = Path.Combine(Path.GetTempPath(), $"kreis-web-up-{Guid.NewGuid():N}");
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:Admission", $"Data Source={dbPath}");
            builder.UseSetting("Bootstrap:AdminPassword", "TestAdmin2027x");
            builder.UseSetting("Uploads:Folder", Uploads);
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(dbPath); } catch (IOException) { }
            try { if (Directory.Exists(Uploads)) Directory.Delete(Uploads, true); } catch (IOException) { }
        }
    }

    readonly Site site;
    public WebTests(Site site) => this.site = site;

    HttpClient Client() => site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    static string Token(string html, string formAction)
    {
        var form = Regex.Match(html, $"<form[^>]*action=\"{Regex.Escape(formAction)}\"[^>]*>(.*?)</form>", RegexOptions.Singleline);
        Assert.True(form.Success, $"No form posting to {formAction}");
        var token = Regex.Match(form.Groups[1].Value, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(token.Success, $"The form posting to {formAction} has no anti-forgery token, so the server will refuse it.");
        return token.Groups[1].Value;
    }

    [Fact]
    public async Task Pages_need_sign_in()
    {
        var c = Client();
        foreach (var path in new[] { "/", "/School", "/Dashboard", "/Admin", "/Reports/Special" })
        {
            var r = await c.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.StartsWith("/Account/Login", r.Headers.Location!.OriginalString.Replace("http://localhost", ""));
        }
    }

    [Fact]
    public async Task Language_button_switches_to_Kannada()
    {
        var c = Client();
        var html = await c.GetStringAsync("/Account/Login");
        var token = Token(html, "/Account/Language");
        var r = await c.PostAsync("/Account/Language", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["lang"] = "kn", ["returnUrl"] = "/Account/Login",
        }));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var kannada = await c.GetStringAsync("/Account/Login");
        Assert.Contains("English", kannada);   // the button now offers to switch back
    }

    [Fact]
    public async Task Head_office_signs_in_must_change_password_and_can_sign_out()
    {
        var c = Client();
        var html = await c.GetStringAsync("/Account/Login");
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["UserName"] = "admin", ["Password"] = "TestAdmin2027x",
        }));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        r = await c.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/Account/ChangePassword", r.Headers.Location!.OriginalString);

        var page = await c.GetStringAsync("/Account/ChangePassword");
        var logout = Token(page, "/Account/Logout");
        r = await c.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = logout }));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        r = await c.GetAsync("/Admin");
        Assert.Contains("/Account/Login", r.Headers.Location!.OriginalString);
    }

    static readonly SemaphoreSlim seedLock = new(1, 1);
    static int seededId;

    /// <summary>Schools 901 and 902 with a login each; one admitted student with a photo at 901.</summary>
    async Task<int> SeedSchoolsAsync()
    {
        await seedLock.WaitAsync();
        try
        {
            if (seededId != 0) return seededId;
            using var scope = site.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AdmissionDb>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var year = await scope.ServiceProvider.GetRequiredService<KreisAdmission.Web.Infrastructure.YearSetting>().GetAsync();
            foreach (var code in new[] { 901, 902 })
            {
                db.Schools.Add(new School { Code = code, Name = $"TEST SCHOOL {code}", District = "BAGALKOTE", Division = "BELAGAVI", Taluk = "T", Type = "CO-EDU" });
                await users.CreateAsync(new AppUser { UserName = $"s{code}", Role = Roles.School, SchoolCode = code, MustChangePassword = false }, "SchoolPass2027");
            }
            var seat = new Seat { Year = year, SchoolCode = 901, MatrixNo = 9159, Category = "GM", Gender = 'M', Locality = 'L' };
            var round = new Round { Year = year, Number = 1, Name = "Round 1", OpensOn = DateOnly.FromDateTime(DateTime.Today), ClosesOn = DateOnly.FromDateTime(DateTime.Today).AddDays(7), ImportedBy = "t" };
            var a = new Allotment { Year = year, AllotmentNo = "W1", StudentName = "TEST STUDENT", Gender = 'M', Seat = seat, Round = round,
                Status = AllotmentStatus.Admitted, AdmittedOn = DateOnly.FromDateTime(DateTime.Today), SatsId = "123456789", ParentMobile = "9845012345" };
            db.Allotments.Add(a);
            await db.SaveChangesAsync();
            var files = scope.ServiceProvider.GetRequiredService<StudentFiles>();
            var jpeg = new byte[800]; jpeg[0] = 0xFF; jpeg[1] = 0xD8; jpeg[2] = 0xFF;
            await files.SaveAsync(a.Id, FileKind.Photo, new MemoryStream(jpeg), "p.jpg", new AreaScope(Roles.HeadOffice, null, null, null, "ho"));
            return seededId = a.Id;
        }
        finally { seedLock.Release(); }
    }

    async Task<HttpResponseMessage> SignInAsync(HttpClient c, string user, string password)
    {
        var html = await c.GetStringAsync("/Account/Login");
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        return await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["UserName"] = user, ["Password"] = password,
        }));
    }

    [Fact]
    public async Task School_login_opens_in_Kannada()
    {
        await SeedSchoolsAsync();
        var c = Client();
        var r = await SignInAsync(c, "s901", "SchoolPass2027");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains(r.Headers.GetValues("Set-Cookie"), v => v.Contains("Culture") && v.Contains("kn-IN"));
    }

    [Fact]
    public async Task School_prints_its_own_sheets_and_opens_its_own_files_only()
    {
        var id = await SeedSchoolsAsync();
        var own = Client();
        await SignInAsync(own, "s901", "SchoolPass2027");
        foreach (var path in new[] { "/School", "/School/Reports", "/School/Seats", "/School/Print/List", "/School/Print/Vacancies",
                     "/School/Print/Register", "/School/Print/Slip", $"/School/Print/Slip/{id}", $"/School/Student/{id}" })
        {
            var r = await own.GetAsync(path);
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{path}: {r.StatusCode}");
        }
        var slip = await own.GetStringAsync($"/School/Print/Slip/{id}");
        Assert.Contains("TEST STUDENT", slip);
        // The seat's number in the school ("Seat 1 of 1"; the page is in Kannada), not its statewide serial (9159).
        var seatNo = WebUtility.HtmlDecode(Regex.Match(slip, "class=\"slip-seat-no\">([^<]*)<").Groups[1].Value);
        Assert.Equal("1 ರಲ್ಲಿ ಸೀಟು 1", seatNo);
        var photo = await own.GetAsync($"/School/File/{id}/Photo");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(800, (await photo.Content.ReadAsByteArrayAsync()).Length);
        var excel = await own.GetAsync("/School/Print/List?handler=Excel");
        Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
        Assert.Contains("spreadsheet", excel.Content.Headers.ContentType!.MediaType);

        var other = Client();
        await SignInAsync(other, "s902", "SchoolPass2027");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/School/Print/Slip/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/School/File/{id}/Photo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/School/Student/{id}")).StatusCode);
        Assert.DoesNotContain("TEST STUDENT", await other.GetStringAsync("/School/Print/List"));
    }
}
