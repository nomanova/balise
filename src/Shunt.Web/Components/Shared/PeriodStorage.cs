using Microsoft.JSInterop;

namespace Shunt.Web.Components.Shared;

/// <summary>Remembers the selected period in the browser's local storage, for all pages and tabs.</summary>
public sealed class PeriodStorage(IJSRuntime js)
{
    private const string StorageKey = "shunt.period";

    /// <summary>Returns the remembered period, or null when there is none.</summary>
    public async ValueTask<Period?> LoadAsync()
    {
        try
        {
            return Period.Find(await js.InvokeAsync<string?>("localStorage.getItem", StorageKey));
        }
        catch (JSException)
        {
            // The browser can block local storage. The period is then only kept in the URL.
            return null;
        }
    }

    public async ValueTask SaveAsync(Period period)
    {
        try
        {
            await js.InvokeVoidAsync("localStorage.setItem", StorageKey, period.Key);
        }
        catch (JSException)
        {
            // See LoadAsync.
        }
    }
}
