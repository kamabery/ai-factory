using System.Text.Json;

namespace Factory.Store;

/// <summary>
/// Where the factory host lives (contract, "Host"): <c>%LOCALAPPDATA%\ai-factory\host</c>, its <c>app</c> folder and
/// <c>host.json</c>, and the environment a CLI or server running from <c>app</c> takes from it.
/// </summary>
public static class HostFiles
{
    public const string ServiceName = "ai-factory";
    public const string DisplayName = "AI Factory";
    public const int DefaultPort = 41317;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static string Folder(string localAppData) => Path.Combine(localAppData, "ai-factory", "host");

    public static string SettingsPath(string localAppData) => Path.Combine(Folder(localAppData), "host.json");

    public static string AppDir(string localAppData) => Path.Combine(Folder(localAppData), "app");

    /// <summary>host.json's settings, or null when there is none or it is not JSON.</summary>
    public static HostSettings? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<HostSettings>(json, Json); }
        catch (JsonException) { return null; }
    }

    public static string Serialize(HostSettings settings) => JsonSerializer.Serialize(settings, Json);

    /// <summary>host.json's environment when <paramref name="baseDirectory"/> is its app folder; nothing otherwise.</summary>
    public static IReadOnlyDictionary<string, string> EnvironmentFor(string? json, string baseDirectory)
    {
        if (Parse(json) is not { } s || s.App.Length == 0) return new Dictionary<string, string>();
        return Same(s.App, baseDirectory) ? s.Environment : new Dictionary<string, string>();
    }

    /// <summary>
    /// Sets each of host.json's environment values that <paramref name="get"/> has no value for, when this process runs
    /// from the app folder: a host's CLI and server then resolve the checkout's state, and their children inherit it.
    /// </summary>
    public static void Apply(string localAppData, string baseDirectory, Func<string, string?> get, Action<string, string> set)
    {
        string? json;
        try { json = File.Exists(SettingsPath(localAppData)) ? File.ReadAllText(SettingsPath(localAppData)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var (name, value) in EnvironmentFor(json, baseDirectory))
            if (string.IsNullOrEmpty(get(name))) set(name, value);
    }

    public static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
