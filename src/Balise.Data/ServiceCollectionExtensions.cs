using Balise.Data.Contributors;
using Balise.Data.Issues;
using Balise.Data.Metrics;
using Balise.Data.Projects;
using Balise.Data.PullRequests;
using Balise.Data.Repositories;
using Balise.Data.Sync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Balise.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBaliseData(this IServiceCollection services, string databasePath)
    {
        services.AddDbContextFactory<BaliseDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
        services.AddSingleton<DatabaseWriter>();
        services.AddSingleton<RepositoryService>();
        services.AddSingleton<ProjectService>();
        services.AddSingleton<ContributorService>();
        services.AddSingleton<RepositorySynchronizer>();
        services.AddSingleton<PullRequestSynchronizer>();
        services.AddSingleton<ProviderAccountService>();
        services.AddSingleton<JiraService>();
        services.AddSingleton<IssueSynchronizer>();
        services.AddSingleton<ActivityService>();
        services.AddSingleton<CycleTimeService>();
        return services;
    }
}
