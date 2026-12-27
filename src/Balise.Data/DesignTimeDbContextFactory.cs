using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Balise.Data;

/// <summary>Lets "dotnet ef" create migrations without starting the web application.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<BaliseDbContext>
{
    public BaliseDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BaliseDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
