using Microsoft.AspNetCore.Components;

namespace Balise.Web.Components.Shared;

/// <summary>
/// Loads figures for the period, project and repository in the page's query string. Without a period there,
/// the one remembered in the browser is used.
/// </summary>
public abstract class FilteredPageBase : ComponentBase
{
    [Inject]
    protected PeriodStorage PeriodStorage { get; set; } = null!;

    [SupplyParameterFromQuery(Name = "period")]
    public string? PeriodKey { get; set; }

    [SupplyParameterFromQuery(Name = "repository")]
    public int? RepositoryFilter { get; set; }

    [SupplyParameterFromQuery(Name = "project")]
    public int? ProjectFilter { get; set; }

    protected Period Period { get; private set; } = Period.Default;

    /// <summary>Appended to links between pages, to keep the selected period.</summary>
    protected string PeriodQuery => $"?period={Period.Key}";

    protected abstract Task LoadAsync(DateOnly? from, DateOnly to);

    protected override async Task OnParametersSetAsync()
    {
        Period = Period.Find(PeriodKey) ?? await PeriodStorage.LoadAsync() ?? Period.Default;
        var (from, to) = Period.GetDates(DateOnly.FromDateTime(DateTime.Today));
        await LoadAsync(from, to);
    }
}
