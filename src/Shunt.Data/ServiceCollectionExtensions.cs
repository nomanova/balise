using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shunt.Data.Contributors;
using Shunt.Data.Metrics;
using Shunt.Data.Projects;
using Shunt.Data.Repositories;
using Shunt.Data.Sync;

namespace Shunt.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddShuntData(this IServiceCollection services, string databasePath)
    {
        services.AddDbContextFactory<ShuntDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
        services.AddSingleton<DatabaseWriter>();
        services.AddSingleton<RepositoryService>();
        services.AddSingleton<ProjectService>();
        services.AddSingleton<ContributorService>();
        services.AddSingleton<RepositorySynchronizer>();
        services.AddSingleton<ActivityService>();
        return services;
    }
}
