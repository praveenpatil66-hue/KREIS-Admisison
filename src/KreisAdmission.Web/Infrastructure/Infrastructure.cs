using System.Security.Claims;
using System.Security.Cryptography;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace KreisAdmission.Web.Infrastructure;

public static class Policies
{
    public const string HeadOffice = "HeadOffice";
    public const string School = "School";
    public const string Officer = "Officer";
}

public static class AppClaims
{
    public const string Role = "kreis:role";
    public const string MustChangePassword = "kreis:mustchange";
}

/// <summary>Puts the user's role into the login cookie.</summary>
public sealed class AppClaimsFactory(UserManager<AppUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var id = await base.GenerateClaimsAsync(user);
        id.AddClaim(new Claim(AppClaims.Role, user.Role));
        if (user.MustChangePassword) id.AddClaim(new Claim(AppClaims.MustChangePassword, "1"));
        return id;
    }
}

/// <summary>Sends users who still have a temporary password to the change-password page.</summary>
public sealed class MustChangePasswordFilter : IAsyncPageFilter
{
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext ctx, PageHandlerExecutionDelegate next)
    {
        var path = ctx.HttpContext.Request.Path;
        if (ctx.HttpContext.User.HasClaim(AppClaims.MustChangePassword, "1") && !path.StartsWithSegments("/Account"))
        {
            ctx.Result = new RedirectToPageResult("/Account/ChangePassword");
            return;
        }
        await next();
    }
}

/// <summary>The signed-in user, their area and the admission year being worked on.</summary>
public sealed class CurrentUser(IHttpContextAccessor http, UserManager<AppUser> users)
{
    private AppUser? _user;

    public async Task<AppUser> GetAsync()
    {
        if (_user is not null) return _user;
        var principal = http.HttpContext?.User ?? throw new InvalidOperationException("No request.");
        _user = await users.GetUserAsync(principal) ?? throw new InvalidOperationException("Signed-in user not found.");
        if (_user.Disabled) throw new UnauthorizedAccessException("This login has been disabled.");
        return _user;
    }

    public async Task<AreaScope> ScopeAsync() => AreaScope.For(await GetAsync());
}

public sealed class YearSetting(AdmissionDb db, IConfiguration config)
{
    public const string Key = "CurrentYear";

    public async Task<string> GetAsync() =>
        (await db.Settings.FindAsync(Key))?.Value ?? config["Admission:DefaultYear"] ?? "2027-28";

    public async Task SetAsync(string year)
    {
        var s = await db.Settings.FindAsync(Key);
        if (s is null) db.Settings.Add(new Setting { Key = Key, Value = year });
        else s.Value = year;
        await db.SaveChangesAsync();
    }

    public static bool IsValid(string? y) =>
        y is { Length: 7 } && int.TryParse(y[..4], out var a) && y[4] == '-' && int.TryParse(y[5..], out var b) && (a + 1) % 100 == b;
}

public static class Passwords
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";

    /// <summary>A temporary password that meets the password rules and avoids look-alike characters.</summary>
    public static string Temporary()
    {
        var all = Upper + Lower + Digits;
        var chars = new List<char>
        {
            Upper[RandomNumberGenerator.GetInt32(Upper.Length)],
            Lower[RandomNumberGenerator.GetInt32(Lower.Length)],
            Digits[RandomNumberGenerator.GetInt32(Digits.Length)],
        };
        while (chars.Count < 12) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        return new string(chars.OrderBy(_ => RandomNumberGenerator.GetInt32(1000)).ToArray());
    }
}

public static class Startup
{
    /// <summary>
    /// Creates or updates the database. If there is no head office login yet and
    /// Bootstrap:AdminPassword is set, creates the "admin" login with that temporary password.
    /// </summary>
    public static async Task InitialiseAsync(IServiceProvider services, IConfiguration config, ILogger log)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdmissionDb>();
        // SQL Server (the KREIS server) is created and updated by the migrations in Core/Data/Migrations,
        // so later versions can add columns without losing data. SQLite (testing) is created directly.
        if (db.Database.IsSqlServer()) await db.Database.MigrateAsync();
        else await db.Database.EnsureCreatedAsync();

        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await db.Users.AnyAsync(u => u.Role == Roles.HeadOffice)) return;
        var password = config["Bootstrap:AdminPassword"];
        if (string.IsNullOrEmpty(password))
        {
            log.LogWarning("No head office login exists. Set Bootstrap:AdminPassword (for example as an environment variable) and restart to create the 'admin' login.");
            return;
        }
        var admin = new AppUser { UserName = "admin", DisplayName = "Head office administrator", Role = Roles.HeadOffice, MustChangePassword = true };
        var result = await users.CreateAsync(admin, password);
        if (result.Succeeded) log.LogInformation("Created the 'admin' head office login. It must change its password at first sign-in.");
        else log.LogError("Could not create the admin login: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}

/// <summary>Base for pages: one-off messages shown at the top of the next page.</summary>
public abstract class AppPage : PageModel
{
    /// <summary>A success message shown after the next redirect.</summary>
    protected void Notice(string message) => TempData["Notice"] = message;

    /// <summary>An error shown after the next redirect.</summary>
    protected void Problem(string message) => TempData["Problem"] = message;

    /// <summary>An error shown on this page (no redirect).</summary>
    protected void ProblemNow(string message) => ViewData["Problem"] = message;
}
