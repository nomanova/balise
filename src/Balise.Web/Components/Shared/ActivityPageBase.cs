using Balise.Core.Metrics;
using Balise.Data.Metrics;
using Microsoft.AspNetCore.Components;

namespace Balise.Web.Components.Shared;

/// <summary>Loads the activity report for the filters of the page.</summary>
public abstract class ActivityPageBase : FilteredPageBase
{
    [Inject]
    protected ActivityService Activity { get; set; } = null!;

    protected ActivityReport? Report { get; private set; }

    protected virtual int? RepositoryId => RepositoryFilter;

    protected virtual int? ProjectId => ProjectFilter;

    protected virtual int? ContributorId => null;

    protected override async Task LoadAsync(DateOnly? from, DateOnly to) =>
        Report = await Activity.GetReportAsync(new ActivityFilter(from, to, RepositoryId, ContributorId, ProjectId));
}
