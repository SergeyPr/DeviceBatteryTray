using System.Reflection;

namespace DeviceBatteryTray.Services;

/// <summary>
/// Version and source commit baked into the exe at build time (the .NET SDK appends "+&lt;commit&gt;"
/// to the informational version when building from a git checkout), so a binary can be traced
/// back to the exact source it was built from. Builds of main also carry their build tag.
/// </summary>
internal static class AppVersion
{
    public static string Informational { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>The Build workflow's tag, e.g. "2026.11.30_01"; null for local and pull request builds.</summary>
    public static string? BuildTag { get; } = typeof(AppVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "BuildTag")?.Value;

    /// <summary>e.g. "1.2.0 (2026.11.30_01)", or "1.2.0 (3f2a9c1)" without a build tag.</summary>
    public static string Display => Format(Informational, BuildTag);

    internal static string Format(string informational, string? buildTag = null)
    {
        int plus = informational.IndexOf('+');
        string version = plus < 0 ? informational : informational[..plus];
        if (!string.IsNullOrWhiteSpace(buildTag))
        {
            return $"{version} ({buildTag})";
        }

        if (plus < 0)
        {
            return informational;
        }

        string commit = informational[(plus + 1)..];
        return $"{version} ({(commit.Length > 7 ? commit[..7] : commit)})";
    }
}
