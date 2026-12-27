using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Shunt.Data;

/// <summary>Lets "dotnet ef" create migrations without starting the web application.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ShuntDbContext>
{
    public ShuntDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ShuntDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
