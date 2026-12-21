using System.ComponentModel.DataAnnotations;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace KreisAdmission.Web.Pages.Account;

public class LoginModel(SignInManager<AppUser> signIn, UserManager<AppUser> users, AdmissionDb db, Text t) : AppPage
{
    [BindProperty, Required] public string UserName { get; set; } = "";
    [BindProperty, Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) { ProblemNow(t["Enter your login name and password."]); return Page(); }
        var user = await users.FindByNameAsync(UserName.Trim());
        if (user is null || user.Disabled)
        {
            ProblemNow(t["The login name or password is wrong."]);
            return Page();
        }
        var result = await signIn.PasswordSignInAsync(user, Password, isPersistent: false, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            ProblemNow(t["Too many wrong passwords. This login is locked for 15 minutes."]);
            return Page();
        }
        if (!result.Succeeded)
        {
            ProblemNow(t["The login name or password is wrong."]);
            return Page();
        }
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user.UserName!, Action = "SignedIn", Entity = "User", EntityId = user.UserName, SchoolCode = user.SchoolCode });
        await db.SaveChangesAsync();
        // Schools work in Kannada unless they have chosen a language before on this computer.
        if (user.Role == Roles.School && !Request.Cookies.ContainsKey(CookieRequestCultureProvider.DefaultCookieName))
            LanguageModel.SetCulture(Response, "kn-IN");
        if (user.MustChangePassword) return RedirectToPage("/Account/ChangePassword");
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
    }
}

[Authorize]
public class ChangePasswordModel(SignInManager<AppUser> signIn, UserManager<AppUser> users, AdmissionDb db, Text t) : AppPage
{
    [BindProperty, DataType(DataType.Password)] public string Current { get; set; } = "";
    [BindProperty, DataType(DataType.Password)] public string New { get; set; } = "";
    [BindProperty, DataType(DataType.Password)] public string Confirm { get; set; } = "";
    public bool MustChange { get; private set; }

    public async Task OnGetAsync() => MustChange = (await users.GetUserAsync(User))?.MustChangePassword == true;

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return RedirectToPage("/Account/Login");
        MustChange = user.MustChangePassword;
        if (New != Confirm) { ProblemNow(t["The two new passwords are not the same."]); return Page(); }
        if (New == Current) { ProblemNow(t["The new password must be different from the old one."]); return Page(); }
        var result = await users.ChangePasswordAsync(user, Current, New);
        if (!result.Succeeded)
        {
            ProblemNow(result.Errors.Any(e => e.Code == "PasswordMismatch")
                ? t["The current password is wrong."]
                : t["The new password must have at least 10 characters, with a capital letter, a small letter and a number."]);
            return Page();
        }
        user.MustChangePassword = false;
        await users.UpdateAsync(user);
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user.UserName!, Action = "PasswordChanged", Entity = "User", EntityId = user.UserName, SchoolCode = user.SchoolCode });
        await db.SaveChangesAsync();
        await signIn.RefreshSignInAsync(user);
        Notice(t["Your password has been changed."]);
        return Redirect("/");
    }
}

public class LogoutModel(SignInManager<AppUser> signIn) : AppPage
{
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync()
    {
        await signIn.SignOutAsync();
        return RedirectToPage("/Account/Login");
    }
}

public class LanguageModel : AppPage
{
    public IActionResult OnPost(string lang, string? returnUrl)
    {
        SetCulture(Response, lang == "kn" ? "kn-IN" : "en-IN");
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }

    public static void SetCulture(HttpResponse response, string culture) =>
        response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax, HttpOnly = true });
}

public class DeniedModel : AppPage
{
    public void OnGet() { }
}
