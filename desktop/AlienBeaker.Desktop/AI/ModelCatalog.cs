namespace AlienBeaker.Desktop.AI;

public sealed record BuiltInModelEntry(
    string Id,
    string DisplayName,
    string FileName,
    string SizeLabel,
    string RamHint,
    string SpeedHint,
    string DownloadUrl,
    string ExpectedSha256);

public static class ModelCatalog
{
    public const string PinnedReleaseBase = "https://github.com/arcticfoxweb/alien-browser/releases/download/";

    public static readonly IReadOnlyList<BuiltInModelEntry> BuiltInModels =
    [
        new(
            Id: "alien-coder-1.5b",
            DisplayName: "Alien Coder 1.5B (Fast Laptop)",
            FileName: "alien-coder-1.5b-q4_k_m.gguf",
            SizeLabel: "941 MB",
            RamHint: "~1.4 GB RAM",
            SpeedHint: "Fast on any laptop CPU (~25 tok/s)",
            DownloadUrl: PinnedReleaseBase + "v0.3.0/alien-coder-1.5b-q4_k_m.gguf",
            ExpectedSha256: "39d31a81698edc6e3d865304227f2a50ebf5d72ffb705b094ea438350f4626d5"
        ),
    ];

    public static BuiltInModelEntry GetById(string? id) =>
        BuiltInModels.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? BuiltInModels[0];

    public static string UserModelsDirectory
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlienBrowser", "models");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "alien-browser", "models");
        }
    }

    public static string ResolveModelFilePath(BuiltInModelEntry entry, string? repoRoot = null)
    {
        var userPath = Path.Combine(UserModelsDirectory, entry.FileName);
        if (File.Exists(userPath)) return userPath;

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            var devPath = Path.Combine(repoRoot, "build", "models", entry.FileName);
            if (File.Exists(devPath)) return devPath;
            var siblingPath = Path.Combine(repoRoot, "models", entry.FileName);
            if (File.Exists(siblingPath)) return siblingPath;
        }
        return userPath;
    }

    public static string? ResolveActiveGgufPath(AiSettings settings, string? repoRoot = null)
    {
        if (string.Equals(settings.BuiltInModelId, "custom", StringComparison.OrdinalIgnoreCase))
        {
            var p = settings.CustomGgufPath?.Trim();
            return (!string.IsNullOrEmpty(p) && File.Exists(p)) ? p : null;
        }

        var entry = GetById(settings.BuiltInModelId);
        var path = ResolveModelFilePath(entry, repoRoot);
        return File.Exists(path) ? path : null;
    }
}
