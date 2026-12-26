namespace IntuiMetra.Server.Packages;

/// <summary>
/// Installs packages without IntuiMetra Central (§5.6, canned installs): the installer or support
/// puts a .impkg file in the drop folder (IntuiMetra:PackageDropFolder, default
/// C:\ProgramData\IF\IntuiMetra\Packages\Import). Every minute the server installs what it finds,
/// with nobody to ask: anything the site changed, or made itself under the same name, is kept and
/// reported, never overwritten, and an older version than the one installed is refused. New dashboards are published; new Explore views belong to the first
/// administrator. Each file then moves to Installed or Failed beside the folder, with a .log.txt
/// saying what happened. Works without a Central licence (§7.2).
/// </summary>
public sealed class PackageDropFolder(IConfiguration config, PackageService packages, ILogger<PackageDropFolder> log) : BackgroundService
{
    public const string DefaultFolder = @"C:\ProgramData\IF\IntuiMetra\Packages\Import";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var folder = Environment.ExpandEnvironmentVariables(config["IntuiMetra:PackageDropFolder"] ?? DefaultFolder);
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) { log.LogWarning(ex, "Packages: can't use the drop folder {Folder}", folder); return; }
        log.LogInformation("Packages: drop folder {Folder}", folder);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*" + PackageFile.Extension).OrderBy(f => f).ToList())
                {
                    if (stop.IsCancellationRequested) return;
                    InstallOne(folder, file);
                }
            }
            catch (Exception ex) { log.LogWarning(ex, "Packages: drop folder check failed"); }   // never stop the server
        } while (await timer.WaitForNextTickAsync(stop));
    }

    private void InstallOne(string folder, string file)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); }
        catch (IOException) { return; }   // still being copied: next minute
        string outcome, text;
        try
        {
            var p = PackageFile.Read(bytes);
            if (packages.InstalledVersionOf(p.Info.Id) is { } have && PackageFile.CompareVersions(p.Info.Version, have) < 0)
                throw new PackageException($"version {have} of {p.Info.Name} is installed; this is an older version ({p.Info.Version}). Install it from IntuiMetra Central if it’s wanted.");
            var r = packages.Install(p, null, null, packages.DefaultExploreOwners(), "drop folder", null);
            outcome = "Installed";
            text = $"{r.Name} {r.Version} installed {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n" + string.Join("\r\n", r.Lines);
            log.LogInformation("Packages: drop folder installed {File}", Path.GetFileName(file));
        }
        // The database isn't up yet (the PC is starting): the package is fine, so try again next minute.
        catch (Exception ex) when (Hosting.DatabaseDown.Is(ex)) { log.LogWarning("Packages: {File} waits for the database: {Reason}", Path.GetFileName(file), ex.Message); return; }
        catch (Exception ex)
        {
            outcome = "Failed";
            text = $"Not installed {DateTime.Now:yyyy-MM-dd HH:mm:ss}: {ex.Message}";
            log.LogWarning("Packages: drop folder couldn't install {File}: {Reason}", Path.GetFileName(file), ex.Message);
        }
        try
        {
            var target = Path.Combine(Path.GetDirectoryName(folder)!, outcome);
            Directory.CreateDirectory(target);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dest = Path.Combine(target, $"{Path.GetFileNameWithoutExtension(file)} {stamp}{PackageFile.Extension}");
            File.Move(file, dest);
            File.WriteAllText(Path.ChangeExtension(dest, ".log.txt"), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left in Import, it would be installed again next minute: say so loudly.
            log.LogError(ex, "Packages: couldn't move {File} out of the drop folder after: {Outcome}", Path.GetFileName(file), text);
        }
    }
}
