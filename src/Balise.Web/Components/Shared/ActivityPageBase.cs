using Balise.Core.Metrics;
using Balise.Data.Metrics;
using Microsoft.AspNetCore.Components;

namespace Balise.Web.Components.Shared;

/// <summary>
/// Loads the activity report for the period, project and repository in the page's query string. Without a period there,
/// the one remembered in the browser is used.
/// </summary>
public abstract class ActivityPageBase : ComponentBase
{
    [Inject]
    protected ActivityService Activity { get; set; } = null!;

    [Inject]
    protected PeriodStorage PeriodStorage { get; set; } = null!;

    [SupplyParameterFromQuery(Name = "period")]
    public string? PeriodKey { get; set; }

    [SupplyParameterFromQuery(Name = "repository")]
    public int? RepositoryFilter { get; set; }

    [SupplyParameterFromQuery(Name = "project")]
    public int? ProjectFilter { get; set; }

    protected ActivityReport? Report { get; private set; }

    protected Period Period { get; private set; } = Period.Default;

    /// <summary>Appended to links between pages, to keep the selected period.</summary>
    protected string PeriodQuery => $"?period={Period.Key}";

    protected virtual int? RepositoryId => RepositoryFilter;

    protected virtual int? ProjectId => ProjectFilter;

    protected virtual int? ContributorId => null;

    protected override async Task OnParametersSetAsync()
    {
        Period = Period.Find(PeriodKey) ?? await PeriodStorage.LoadAsync() ?? Period.Default;
        var (from, to) = Period.GetDates(DateOnly.FromDateTime(DateTime.Today));
        Report = await Activity.GetReportAsync(new ActivityFilter(from, to, RepositoryId, ContributorId, ProjectId));
    }
}
