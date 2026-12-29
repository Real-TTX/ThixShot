using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ThixShot.Integration;

public static class UpdateService
{
    private sealed record Package(string File, string Sha256);
    private sealed record Manifest(string Version, string Channel, long BuildNumber, Dictionary<string, Package> Packages);
    private static readonly Assembly Assembly = typeof(UpdateService).Assembly;
    public static string Channel { get; } = Metadata("ThixShotChannel") ?? "local";
    private static readonly long Build = long.TryParse(Metadata("ThixShotBuildNumber"), out var build) ? build : 0;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly string OptInFile = Path.Combine(UserFiles.DirectoryPath, "automatic-updates");
    private static readonly string LastAttempt = Path.Combine(UserFiles.DirectoryPath, "update-attempt");
    private static int _installing;

    public static string DisplayVersion { get; } = Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "local";
    public static bool CanUpdate => Channel is "release" or "nightly" && PackageInstaller.IsInstalled && !LauncherLink.IsManaged;
    public static bool AutoUpdate
    {
        get => File.Exists(OptInFile);
        set
        {
            if (value) UserFiles.Write(OptInFile, "enabled");
            else if (File.Exists(OptInFile)) File.Delete(OptInFile);
        }
    }
    public static bool ShouldCheckAutomatically => AutoUpdate && CanUpdate &&
        (!File.Exists(LastAttempt) || DateTime.UtcNow - File.GetLastWriteTimeUtc(LastAttempt) > TimeSpan.FromHours(6));

    /// <summary>
    /// Whether this version may be installed without asking: ThixShot can replace itself, and this version was not tried before. Its installation failed when an older ThixShot runs again: it would
    /// else be downloaded and tried anew every six hours.
    /// </summary>
    internal static bool MayInstallAutomatically(string version) => PackageInstaller.CanReplaceApp && !WasAttempted(LastAttempt, version);

    internal static bool WasAttempted(string file, string version)
    {
        try { return File.Exists(file) && File.ReadAllText(file).Trim() == version; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    private static Uri ReleaseRoot => new($"https://github.com/Real-TTX/ThixShot/releases/download/{Channel}-channel/");
    private static string Platform => (OperatingSystem.IsMacOS() ? "osx-" : OperatingSystem.IsLinux() ? "linux-" : "win-") +
        (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64");

    public static async Task<string?> CheckAsync(CancellationToken ct = default) => (await ReadManifestAsync(ct))?.Version;

    public static async Task InstallAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _installing, 1) != 0)
            throw new InvalidOperationException(T("Ein Update wird bereits installiert.", "An update is already being installed."));
        string? staging = null;
        try
        {
            var manifest = await ReadManifestAsync(ct) ?? throw new InvalidOperationException(T("ThixShot ist bereits aktuell.", "ThixShot is already up to date."));
            if (!PackageInstaller.CanReplaceApp)
                throw new IOException(T("ThixShot darf sich hier nicht ersetzen: die neue Version von GitHub laden und in „Programme“ ziehen.", "ThixShot can’t replace itself here: download the new version from GitHub and drag it to Applications."));
            var package = manifest.Packages[Platform];
            staging = Path.Combine(UserFiles.DirectoryPath, "Updates", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            var path = Path.Combine(staging, package.File);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromMinutes(30));
            using (var response = await Http.GetAsync(new Uri(ReleaseRoot, package.File), HttpCompletionOption.ResponseHeadersRead, deadline.Token))
            {
                response.EnsureSuccessStatusCode();
                await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await response.Content.CopyToAsync(target, deadline.Token);
            }
            await using (var file = File.OpenRead(path))
            {
                var hash = await SHA256.HashDataAsync(file, deadline.Token);
                if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(package.Sha256)))
                    throw new InvalidDataException(T("Die SHA-256-Prüfsumme des Installationspakets ist falsch.", "The SHA-256 checksum of the installation package is wrong."));
            }
            UserFiles.Write(LastAttempt, manifest.Version);
            await PackageInstaller.ScheduleAsync(path, ct);
            staging = null; // The installer cleans up after ThixShot exits.
        }
        catch
        {
            Interlocked.Exchange(ref _installing, 0);
            throw;
        }
        finally
        {
            if (staging is not null && Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static async Task<Manifest?> ReadManifestAsync(CancellationToken ct)
    {
        if (!CanUpdate)
            throw new InvalidOperationException(T("OTA-Updates stehen in einer installierten Release- oder Nightly-Version bereit.", "OTA updates are available in an installed release or nightly version."));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(ReleaseRoot, "thixshot-update.json"));
        request.Headers.UserAgent.ParseAdd("ThixShot/" + DisplayVersion);
        using var response = await Http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException(T("Für diesen Update-Kanal wurde noch kein Manifest veröffentlicht.", "No manifest has been published for this update channel yet."));
        response.EnsureSuccessStatusCode();
        var manifest = await response.Content.ReadFromJsonAsync<Manifest>(ct);
        if (manifest is null || manifest.Channel != Channel || string.IsNullOrWhiteSpace(manifest.Version) || manifest.BuildNumber <= 0)
            throw new InvalidDataException(T("Das Update-Manifest ist ungültig.", "The update manifest is invalid."));
        if (manifest.BuildNumber <= Build) return null;
        var expectedName = "ThixShot-" + Platform + (OperatingSystem.IsMacOS() ? ".zip" : OperatingSystem.IsLinux() ? ".tar.gz" : ".msi");
        if (manifest.Packages is null || !manifest.Packages.TryGetValue(Platform, out var package) || package is null ||
            package.File != expectedName || package.Sha256 is not { Length: 64 } || !package.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException(F("Kein gültiges Update-Paket für {0} gefunden.", "No valid update package found for {0}.", Platform));
        return manifest;
    }

    private static string? Metadata(string key) =>
        Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(value => value.Key == key)?.Value;
}
