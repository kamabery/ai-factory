using Factory.Store;

namespace Factory.UnitTests;

/// <summary>Spec 25: host.json, and the environment a process running from the host's app folder takes from it.</summary>
public sealed class HostFilesTests : IDisposable
{
    private readonly string _lad = Path.Combine(Path.GetTempPath(), $"host-files-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_lad)) Directory.Delete(_lad, true);
    }

    private string App => HostFiles.AppDir(_lad);

    private string Json(string app) => HostFiles.Serialize(new HostSettings
    {
        App = app, Port = 41317, Checkout = "/c", Environment = { ["FACTORY_HOME"] = "/c/.factory-runs", ["FACTORY_ENV_FILE"] = "/c/.env" },
    });

    [Fact]
    public void It_lives_under_local_app_data()
    {
        Assert.Equal(Path.Combine(_lad, "ai-factory", "host"), HostFiles.Folder(_lad));
        Assert.Equal(Path.Combine(_lad, "ai-factory", "host", "host.json"), HostFiles.SettingsPath(_lad));
        Assert.Equal(Path.Combine(_lad, "ai-factory", "host", "app"), App);
        Assert.Equal(41317, HostFiles.DefaultPort);
        Assert.Equal("ai-factory", HostFiles.ServiceName);
    }

    [Fact]
    public void Settings_round_trip_in_camel_case()
    {
        var json = HostFiles.Serialize(new HostSettings { App = "a", Port = 5, Checkout = "c", Branch = "main", Commit = "abc1234", PublishedAt = "t" });

        Assert.Contains("\"publishedAt\": \"t\"", json);
        var s = HostFiles.Parse(json)!;
        Assert.Equal(("a", 5, "c", "main", "abc1234"), (s.App, s.Port, s.Checkout, s.Branch, s.Commit));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    public void No_settings_parse_to_null(string? json) => Assert.Null(HostFiles.Parse(json));

    [Fact]
    public void Only_a_process_in_the_app_folder_takes_the_environment()
    {
        Assert.Equal("/c/.env", HostFiles.EnvironmentFor(Json(App), App + Path.DirectorySeparatorChar)["FACTORY_ENV_FILE"]);
        Assert.Empty(HostFiles.EnvironmentFor(Json(App), Path.Combine(_lad, "elsewhere")));
        Assert.Empty(HostFiles.EnvironmentFor(null, App));
    }

    [Fact]
    public void Apply_sets_only_what_the_process_has_not_set()
    {
        Directory.CreateDirectory(HostFiles.Folder(_lad));
        File.WriteAllText(HostFiles.SettingsPath(_lad), Json(App));
        var env = new Dictionary<string, string?> { ["FACTORY_HOME"] = "/mine" };

        HostFiles.Apply(_lad, App, n => env.GetValueOrDefault(n), (n, v) => env[n] = v);

        Assert.Equal("/mine", env["FACTORY_HOME"]);
        Assert.Equal("/c/.env", env["FACTORY_ENV_FILE"]);
    }

    [Fact]
    public void Apply_without_host_json_sets_nothing()
    {
        var env = new Dictionary<string, string?>();
        HostFiles.Apply(_lad, App, n => env.GetValueOrDefault(n), (n, v) => env[n] = v);
        Assert.Empty(env);
    }
}
