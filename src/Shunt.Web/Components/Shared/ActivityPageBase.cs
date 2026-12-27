using Microsoft.AspNetCore.Components;
using Shunt.Core.Metrics;
using Shunt.Data.Metrics;

namespace Shunt.Web.Components.Shared;

/// <summary>Loads the activity report for the period and repository in the page's query string.</summary>
public abstract class ActivityPageBase : ComponentBase
{
    [Inject]
    protected ActivityService Activity { get; set; } = null!;

    [SupplyParameterFromQuery(Name = "period")]
    public string? PeriodKey { get; set; }

    [SupplyParameterFromQuery(Name = "repository")]
    public int? RepositoryFilter { get; set; }

    protected ActivityReport? Report { get; private set; }

    protected Period Period => Period.Parse(PeriodKey);

    /// <summary>Appended to links between pages, to keep the selected period.</summary>
    protected string PeriodQuery => $"?period={Period.Key}";

    protected virtual int? RepositoryId => RepositoryFilter;

    protected virtual int? ContributorId => null;

    protected override async Task OnParametersSetAsync()
    {
        var (from, to) = Period.GetDates(DateOnly.FromDateTime(DateTime.Today));
        Report = await Activity.GetReportAsync(new ActivityFilter(from, to, RepositoryId, ContributorId));
    }
}
