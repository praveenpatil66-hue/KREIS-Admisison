using KreisAdmission.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

/// <summary>
/// A seat's number within its school (1 to the school's seat count), in seat matrix order.
/// <see cref="Domain.Seat.MatrixNo"/> is the serial number in the statewide matrix, so it is not shown to schools.
/// </summary>
public static class SeatNumbers
{
    public static async Task<Dictionary<int, int>> ForSchoolsAsync(AdmissionDb db, string year, ICollection<int> schoolCodes)
    {
        var seats = await db.Seats.Where(s => s.Year == year && schoolCodes.Contains(s.SchoolCode))
            .Select(s => new { s.Id, s.SchoolCode, s.MatrixNo }).ToListAsync();
        return Number(seats.Select(s => (s.Id, s.SchoolCode, s.MatrixNo)));
    }

    public static Dictionary<int, int> Number(IEnumerable<(int Id, int SchoolCode, int MatrixNo)> seats) =>
        seats.GroupBy(s => s.SchoolCode)
            .SelectMany(g => g.OrderBy(s => s.MatrixNo).ThenBy(s => s.Id).Select((s, i) => (s.Id, No: i + 1)))
            .ToDictionary(x => x.Id, x => x.No);
}
