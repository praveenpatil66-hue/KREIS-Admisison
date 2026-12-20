using KreisAdmission.Core.Domain;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace KreisAdmission.Web.Pages;

/// <summary>Sends each user to their own start page.</summary>
public class IndexModel : PageModel
{
    public IActionResult OnGet() => User.FindFirst(AppClaims.Role)?.Value switch
    {
        Roles.School => RedirectToPage("/School/Index"),
        Roles.HeadOffice or Roles.Division or Roles.District => RedirectToPage("/Dashboard/Index"),
        _ => RedirectToPage("/Account/Login"),
    };
}
