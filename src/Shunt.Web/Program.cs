using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using Shunt.Core;
using Shunt.Core.Git;
using Shunt.Data;
using Shunt.Web.Components;
using Shunt.Web.Components.Shared;
using Shunt.Web.Security;
using Shunt.Web.Sync;

var builder = WebApplication.CreateBuilder(args);

var section = builder.Configuration.GetSection(ShuntOptions.SectionName);
var shuntOptions = section.Get<ShuntOptions>() ?? new ShuntOptions();
var dataDirectory = Path.GetFullPath(shuntOptions.DataDirectory, builder.Environment.ContentRootPath);
shuntOptions.DataDirectory = dataDirectory;
CreatePrivateDirectory(dataDirectory);
CreatePrivateDirectory(shuntOptions.KeysDirectory);

builder.Services.Configure<ShuntOptions>(section);
builder.Services.PostConfigure<ShuntOptions>(options => options.DataDirectory = dataDirectory);

builder.Services.AddDataProtection()
    .SetApplicationName("Shunt")
    .PersistKeysToFileSystem(new DirectoryInfo(shuntOptions.KeysDirectory));
builder.Services.AddSingleton<ITokenProtector, DataProtectionTokenProtector>();
builder.Services.AddSingleton<IGitClient, LibGit2GitClient>();
builder.Services.AddShuntData(shuntOptions.DatabasePath);
builder.Services.AddSingleton<SyncService>();
builder.Services.AddHostedService(services => services.GetRequiredService<SyncService>());

builder.Services.AddScoped<PeriodStorage>();
builder.Services.AddMudServices();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

await using (var context = await app.Services
    .GetRequiredService<IDbContextFactory<ShuntDbContext>>()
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

// The directory holds encryption keys, so only the account running Shunt gets access.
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
