using Balise.Web.Components.Shared;
using Microsoft.JSInterop;

namespace Balise.Tests;

public class PeriodStorageTests
{
    [Fact]
    public async Task Remembers_the_saved_period()
    {
        var browser = new FakeBrowser();

        Assert.Null(await new PeriodStorage(browser).LoadAsync());
        await new PeriodStorage(browser).SaveAsync(Period.Parse("12m"));

        Assert.Equal("12m", (await new PeriodStorage(browser).LoadAsync())?.Key);
    }

    [Fact]
    public async Task Ignores_an_unknown_stored_value()
    {
        var browser = new FakeBrowser();
        browser.Items["balise.period"] = "5y";

        Assert.Null(await new PeriodStorage(browser).LoadAsync());
    }

    [Fact]
    public async Task Works_without_local_storage()
    {
        var storage = new PeriodStorage(new FakeBrowser { IsBlocked = true });

        await storage.SaveAsync(Period.Default);

        Assert.Null(await storage.LoadAsync());
    }

    private sealed class FakeBrowser : IJSRuntime
    {
        public Dictionary<string, string> Items { get; } = [];

        public bool IsBlocked { get; init; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (IsBlocked)
            {
                throw new JSException("Access is denied.");
            }

            var key = (string)args![0]!;
            if (identifier == "localStorage.setItem")
            {
                Items[key] = (string)args[1]!;
                return default;
            }

            return ValueTask.FromResult((TValue)(object?)Items.GetValueOrDefault(key)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }
}
