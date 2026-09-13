using Lms.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql.NameTranslation;

namespace Lms.Api.Data;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<LmsDbContext>
{
    public LmsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<LmsDbContext>().UseNpgsql(
            Environment.GetEnvironmentVariable("ConnectionStrings__Lms") ?? "Host=localhost;Database=lms;Username=lms",
            pg => {
                pg.SetPostgresVersion(15, 0);
                pg.MapEnum<Role>("Role", "public", LmsDbContext.EnumNames);
                pg.MapEnum<SubmissionStatus>("SubmissionStatus", "public", LmsDbContext.EnumNames);
            }).Options;
        return new LmsDbContext(options);
    }
}
