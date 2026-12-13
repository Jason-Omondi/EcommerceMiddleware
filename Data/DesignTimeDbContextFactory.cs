using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

/// <summary>
/// Used only by 'dotnet ef migrations add'. It never connects anywhere; the real connection
/// string comes from configuration at runtime.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<EcommerceDbContext>
{
    public EcommerceDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<EcommerceDbContext>().UseNpgsql("Host=design-time-only").Options);
}
