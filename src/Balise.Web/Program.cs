using Balise.Core;
using Balise.Core.Git;
using Balise.Core.Issues;
using Balise.Core.Providers;
using Balise.Data;
using Balise.Web.Components;
using Balise.Web.Components.Shared;
using Balise.Web.Security;
using Balise.Web.Sync;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

var section = builder.Configuration.GetSection(BaliseOptions.SectionName);
var baliseOptions = section.Get<BaliseOptions>() ?? new BaliseOptions();
var dataDirectory = Path.GetFullPath(baliseOptions.DataDirectory, builder.Environment.ContentRootPath);
baliseOptions.DataDirectory = dataDirectory;
CreatePrivateDirectory(dataDirectory);
CreatePrivateDirectory(baliseOptions.KeysDirectory);

builder.Services.Configure<BaliseOptions>(section);
builder.Services.PostConfigure<BaliseOptions>(options => options.DataDirectory = dataDirectory);

// The application name keeps the former product name: stored tokens cannot be decrypted under another one.
builder.Services.AddDataProtection()
    .SetApplicationName("Shunt")
    .PersistKeysToFileSystem(new DirectoryInfo(baliseOptions.KeysDirectory));
builder.Services.AddSingleton<ITokenProtector, DataProtectionTokenProtector>();
builder.Services.AddSingleton<IGitClient, LibGit2GitClient>();
var providerClient = new HttpClient(new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    AutomaticDecompression = System.Net.DecompressionMethods.All,
    PooledConnectionLifetime = TimeSpan.FromMinutes(15),
})
{
    Timeout = TimeSpan.FromSeconds(60),
};
builder.Services.AddSingleton<IPullRequestProvider>(new BitbucketPullRequestProvider(providerClient));
builder.Services.AddSingleton<IPullRequestProvider>(new AzureDevOpsPullRequestProvider(providerClient));
builder.Services.AddSingleton<IJiraClient>(new JiraClient(providerClient));
builder.Services.AddBaliseData(baliseOptions.DatabasePath);
builder.Services.AddSingleton<SyncService>();
builder.Services.AddHostedService(services => services.GetRequiredService<SyncService>());

builder.Services.AddScoped<PeriodStorage>();
builder.Services.AddMudServices();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

await using (var context = await app.Services
    .GetRequiredService<IDbContextFactory<BaliseDbContext>>()
    .CreateDbContextAsync())
{
    await context.Database.MigrateAsync();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseRequestLocalization("en-US");
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

// The directory holds encryption keys, so only the account running Balise gets access.
static void CreatePrivateDirectory(string path)
{
    if (OperatingSystem.IsWindows())
    {
        Directory.CreateDirectory(path);
    }
    else
    {
        Directory.CreateDirectory(
            path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
