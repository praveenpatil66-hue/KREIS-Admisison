using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace KreisAdmission.Core.Data;

/// <summary>
/// Used only by "dotnet ef" to build the SQL Server migrations in Data/Migrations.
/// The connection string here is never used to connect.
/// </summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AdmissionDb>
{
    public AdmissionDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AdmissionDb>().UseSqlServer("Server=.;Database=KreisAdmission;Trusted_Connection=True;TrustServerCertificate=True").Options);
}
