using HireFlow.Infrastructure.Admin;
using HireFlow.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace HireFlow.API.Configuration;

internal static class DemoSeedStartup
{
    public static async Task SeedDemoDataAsync(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() || !app.Services.GetRequiredService<IOptions<SeedOptions>>().Value.Enabled)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<IOptions<StorageOptions>>().Value;
        if (storage.Provider != StorageOptions.LocalPrivate)
        {
            throw new InvalidOperationException("Demo credentials require private local storage.");
        }

        var root = Path.GetFullPath(storage.Root, app.Environment.ContentRootPath);
        if (app.Environment.WebRootPath is { Length: > 0 } webRoot && IsInside(webRoot, root))
        {
            throw new InvalidOperationException("Demo credential storage must be outside the web root.");
        }

        var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();
        var result = await seeder.RunAsync(root, app.Lifetime.ApplicationStopping);
        if (result.CredentialsPath is not null)
        {
            app.Logger.LogInformation("Created {Count} demo accounts. Credentials are in {DemoCredentialsPath}.",
                result.AccountsCreated, result.CredentialsPath);
        }
        else
        {
            app.Logger.LogInformation("Demo data checked. Existing accounts and credentials were preserved.");
        }
    }

    private static bool IsInside(string directory, string path)
    {
        var relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
