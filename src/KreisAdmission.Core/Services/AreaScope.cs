using KreisAdmission.Core.Domain;

namespace KreisAdmission.Core.Services;

/// <summary>What part of the state a user may see. Every query for schools, seats or students goes through this.</summary>
public sealed record AreaScope(string Role, int? SchoolCode, string? District, string? Division, string UserName)
{
    public static AreaScope For(AppUser u) => new(u.Role, u.SchoolCode, u.District, u.Division, u.UserName ?? u.Id);

    public bool IsHeadOffice => Role == Roles.HeadOffice;
    public bool IsSchool => Role == Roles.School;

    public IQueryable<School> Schools(IQueryable<School> q) => Role switch
    {
        Roles.HeadOffice => q,
        Roles.Division => q.Where(s => s.Division == Division),
        Roles.District => q.Where(s => s.District == District),
        Roles.School => q.Where(s => s.Code == SchoolCode),
        _ => q.Where(_ => false),
    };

    public IQueryable<Seat> Seats(IQueryable<Seat> q) => Role switch
    {
        Roles.HeadOffice => q,
        Roles.Division => q.Where(s => s.School!.Division == Division),
        Roles.District => q.Where(s => s.School!.District == District),
        Roles.School => q.Where(s => s.SchoolCode == SchoolCode),
        _ => q.Where(_ => false),
    };

    public IQueryable<Allotment> Allotments(IQueryable<Allotment> q) => Role switch
    {
        Roles.HeadOffice => q,
        Roles.Division => q.Where(a => a.Seat!.School!.Division == Division),
        Roles.District => q.Where(a => a.Seat!.School!.District == District),
        Roles.School => q.Where(a => a.Seat!.SchoolCode == SchoolCode),
        _ => q.Where(_ => false),
    };

    public bool CanSee(School s) => Role switch
    {
        Roles.HeadOffice => true,
        Roles.Division => s.Division == Division,
        Roles.District => s.District == District,
        Roles.School => s.Code == SchoolCode,
        _ => false,
    };

    /// <summary>Parent mobile numbers are shown in full only to the school itself and head office.</summary>
    public bool SeesFullMobile => Role is Roles.HeadOffice or Roles.School;

    public static string MaskMobile(string? m) => string.IsNullOrEmpty(m) || m.Length < 4 ? "" : new string('•', m.Length - 4) + m[^4..];
}
