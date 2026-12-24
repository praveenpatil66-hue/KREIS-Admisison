using System.Globalization;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Database: SQL Server on the KREIS server; SQLite for development and tests.
builder.Services.AddDbContext<AdmissionDb>(o =>
{
    var provider = config["Database:Provider"] ?? "Sqlite";
    var cs = config.GetConnectionString("Admission") ?? "Data Source=kreis-admission.db";
    if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase)) o.UseSqlServer(cs);
    else o.UseSqlite(cs);
});

builder.Services.AddIdentityCore<AppUser>(o =>
    {
        o.Password.RequiredLength = 10;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireUppercase = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireDigit = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.Lockout.AllowedForNewUsers = true;
        o.User.RequireUniqueEmail = false;
        o.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._";
    })
    .AddSignInManager()
    .AddEntityFrameworkStores<AdmissionDb>()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies(c => c.ApplicationCookie!.Configure(o =>
    {
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/Denied";
        o.ExpireTimeSpan = TimeSpan.FromMinutes(30);
        o.SlidingExpiration = true;
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.Cookie.Name = "kreis.auth";
    }));

builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(Policies.HeadOffice, p => p.RequireAuthenticatedUser().RequireClaim(AppClaims.Role, Roles.HeadOffice));
    o.AddPolicy(Policies.School, p => p.RequireAuthenticatedUser().RequireClaim(AppClaims.Role, Roles.School, Roles.HeadOffice));
    o.AddPolicy(Policies.Officer, p => p.RequireAuthenticatedUser().RequireClaim(AppClaims.Role, Roles.HeadOffice, Roles.Division, Roles.District));
    o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});
builder.Services.AddScoped<IUserClaimsPrincipalFactory<AppUser>, AppClaimsFactory>();

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/Admin", Policies.HeadOffice);
    o.Conventions.AuthorizeFolder("/School", Policies.School);
    o.Conventions.AuthorizeFolder("/Dashboard", Policies.Officer);
    o.Conventions.AuthorizeFolder("/Reports", Policies.Officer);
    o.Conventions.AllowAnonymousToFolder("/Account");
    o.Conventions.AllowAnonymousToPage("/Error");
}).AddMvcOptions(o =>
{
    o.Filters.Add<MustChangePasswordFilter>();
    o.ModelBinderProviders.Insert(0, new DateBinderProvider());
});

// Keep the keys that protect sign-in cookies and forms on disk, so an IIS app-pool recycle
// does not sign everyone out. The IIS app pool needs Modify rights on this folder.
var keysFolder = builder.Configuration["DataProtection:KeysFolder"] is { Length: > 0 } k
    ? k : Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
Directory.CreateDirectory(keysFolder);
var protection = builder.Services.AddDataProtection()
    .SetApplicationName("KreisAdmission")
    .PersistKeysToFileSystem(new DirectoryInfo(keysFolder));
if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi(protectToLocalMachine: true);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AdmissionService>();
builder.Services.AddScoped<KreisAdmission.Core.Allotting.AllotmentRunner>();
builder.Services.AddScoped<KreisAdmission.Core.Allotting.GoConversion>();
builder.Services.AddScoped<KreisAdmission.Core.Allotting.ExtraSeats>();

// SMS for admission OTPs: KREIS's provider when "Sms:Url" is set, otherwise OTPs are written to the log.
var smsOptions = builder.Configuration.GetSection("Sms").Get<SmsOptions>() ?? new SmsOptions();
builder.Services.AddSingleton(smsOptions);
if (!string.IsNullOrWhiteSpace(smsOptions.Url))
    builder.Services.AddHttpClient<ISmsSender, HttpSmsSender>(c => c.Timeout = TimeSpan.FromSeconds(20));
else
    builder.Services.AddSingleton<ISmsSender, LogSmsSender>();

// Photos and scans: on disk, outside wwwroot. The IIS app pool needs Modify rights on this folder.
var uploads = builder.Configuration["Uploads:Folder"] is { Length: > 0 } uf
    ? uf : Path.Combine(builder.Environment.ContentRootPath, "App_Data", "uploads");
Directory.CreateDirectory(uploads);
builder.Services.AddSingleton(new FileStoreOptions { Folder = uploads });
builder.Services.AddScoped<StudentFiles>();
builder.Services.AddScoped<Reports>();
builder.Services.AddScoped<AllotmentBySchool>();
builder.Services.AddScoped<AdmissionProgress>();
builder.Services.AddScoped<ParentMessages>();
// Sends SMS to parents from the queue. "Sms:Worker" = false turns the sender off (for example on a second server).
if (builder.Configuration.GetValue("Sms:Worker", true))
    builder.Services.AddHostedService<KreisAdmission.Web.Infrastructure.ParentSmsWorker>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<YearSetting>();
builder.Services.AddSingleton<Text>();
builder.Services.AddHttpContextAccessor();

builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    var cultures = new[] { new CultureInfo("en-IN"), new CultureInfo("kn-IN") };
    o.DefaultRequestCulture = new RequestCulture("en-IN");
    o.SupportedCultures = cultures;
    o.SupportedUICultures = cultures;
    o.RequestCultureProviders = [new CookieRequestCultureProvider()];
});

// Uploaded seat matrices are a few MB.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 20 * 1024 * 1024);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; frame-ancestors 'none'; form-action 'self'";
    // Pages with student data must not be kept in shared browser caches.
    if (ctx.Request.Path.StartsWithSegments("/School") || ctx.Request.Path.StartsWithSegments("/Admin") || ctx.Request.Path.StartsWithSegments("/Dashboard"))
        h["Cache-Control"] = "no-store";
    await next();
});

app.UseStaticFiles();
app.UseRequestLocalization();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

await Startup.InitialiseAsync(app.Services, config, app.Logger);
app.Run();

public partial class Program;
