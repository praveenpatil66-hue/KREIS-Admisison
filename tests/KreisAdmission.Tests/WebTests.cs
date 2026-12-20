using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace KreisAdmission.Tests;

/// <summary>Runs the real website against a throw-away SQLite file.</summary>
public sealed class WebTests : IClassFixture<WebTests.Site>
{
    public sealed class Site : WebApplicationFactory<Program>
    {
        readonly string dbPath = Path.Combine(Path.GetTempPath(), $"kreis-web-{Guid.NewGuid():N}.db");
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:Admission", $"Data Source={dbPath}");
            builder.UseSetting("Bootstrap:AdminPassword", "TestAdmin2027x");
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(dbPath); } catch (IOException) { }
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
}
