using System.IO.Compression;
using Factory.Cli;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Spec 25: the app folder swap, on a real disk.</summary>
public sealed class AppFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"app-folder-{Guid.NewGuid():N}");

    public AppFolderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string App => Path.Combine(_root, "app");

    private string Package()
    {
        var path = Path.Combine(_root, "ai-factory.0.4.4.nupkg");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Entry(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
        Entry("tools/net10.0/any/factory.dll", "new cli");
        Entry("tools/net10.0/any/factory/plugin/.claude-plugin/plugin.json", "{}");
        Entry("ai-factory.nuspec", "<package/>");
        return path;
    }

    private string Launcher()
    {
        var path = Path.Combine(_root, "launcher.exe");
        File.WriteAllText(path, "launcher");
        return path;
    }

    [Fact]
    public void It_replaces_the_app_with_the_packages_tool_files_and_the_launcher()
    {
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "factory.dll"), "old cli");
        File.WriteAllText(Path.Combine(App, "gone.dll"), "old");

        new AppFolder().Replace(Package(), Launcher(), App);

        Assert.Equal("new cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
        Assert.True(File.Exists(Path.Combine(App, "factory", "plugin", ".claude-plugin", "plugin.json")));
        Assert.Equal("launcher", File.ReadAllText(Path.Combine(App, "factory.exe")));
        Assert.False(File.Exists(Path.Combine(App, "gone.dll")));
        Assert.False(File.Exists(Path.Combine(App, "ai-factory.nuspec")));
        Assert.False(Directory.Exists(App + ".new"));
        Assert.False(Directory.Exists(App + ".old"));
    }

    [Fact]
    public void A_first_publish_has_no_app_to_replace()
    {
        new AppFolder().Replace(Package(), Launcher(), App);
        Assert.Equal("new cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
    }

    private static Action<string, string> MoveFailing(string to, int times)
    {
        var left = times;
        return (from, dest) =>
        {
            if (from == to + ".new" && dest == to && left-- > 0) throw new IOException($"Access to the path '{from}' is denied.");
            Directory.Move(from, dest);
        };
    }

    [Fact]
    public void A_new_app_a_scanner_still_holds_is_moved_once_it_lets_go()
    {
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "factory.dll"), "old cli");

        new AppFolder(MoveFailing(App, 2), _ => { }).Replace(Package(), Launcher(), App);

        Assert.Equal("new cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
        Assert.False(Directory.Exists(App + ".old"));
    }

    [Fact]
    public void A_new_app_that_never_moves_is_refused_and_the_old_app_put_back()
    {
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "factory.dll"), "old cli");

        var e = Assert.Throws<FactoryException>(() => new AppFolder(MoveFailing(App, int.MaxValue), _ => { }).Replace(Package(), Launcher(), App));

        Assert.StartsWith($"host publish refused: {App}.new could not become {App}: ", e.Message);
        Assert.Equal("old cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
        Assert.False(Directory.Exists(App + ".new"));
        Assert.False(Directory.Exists(App + ".old"));
    }

    [Fact]
    public void A_swap_cut_short_before_is_put_back_first_not_deleted()
    {
        Directory.CreateDirectory(App + ".old");
        File.WriteAllText(Path.Combine(App + ".old", "factory.dll"), "old cli");

        Assert.Throws<FactoryException>(() => new AppFolder(MoveFailing(App, int.MaxValue), _ => { }).Replace(Package(), Launcher(), App));

        Assert.Equal("old cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
        Assert.False(Directory.Exists(App + ".old"));
    }

    [Fact]
    public void An_app_in_use_is_refused_and_left_as_it_was()
    {
        if (!OperatingSystem.IsWindows()) return;   // only Windows refuses to move a folder holding an open file
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "factory.dll"), "old cli");
        using (new FileStream(Path.Combine(App, "factory.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var e = Assert.Throws<FactoryException>(() => new AppFolder().Replace(Package(), Launcher(), App));
            Assert.StartsWith($"host publish refused: {App} is in use: ", e.Message);
        }
        Assert.Equal("old cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
        Assert.False(Directory.Exists(App + ".new"));
    }

    [Fact]
    public void A_refusal_names_the_processes_holding_the_app()
    {
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "factory.dll"), "old cli");
        void Locked(string from, string to)
        {
            if (from == App) throw new IOException($"Access to the path '{from}' is denied.");
            Directory.Move(from, to);
        }

        var e = Assert.Throws<FactoryException>(() => new AppFolder(Locked, _ => { }, _ => ["PID 7 (dotnet.exe, started 08:40:07)", "PID 9 (factory.exe, started 08:41:00)"])
            .Replace(Package(), Launcher(), App));

        Assert.Equal($"host publish refused: {App} is in use: Access to the path '{App}' is denied. held by PID 7 (dotnet.exe, started 08:40:07), PID 9 (factory.exe, started 08:41:00)", e.Message);
        Assert.Equal("old cli", File.ReadAllText(Path.Combine(App, "factory.dll")));
    }

    [Fact]
    public void Windows_names_the_process_holding_an_app_file()
    {
        if (!OperatingSystem.IsWindows()) return;   // the Restart Manager is Windows only
        Directory.CreateDirectory(App);
        File.WriteAllText(Path.Combine(App, "factory.dll"), "old cli");
        using (new FileStream(Path.Combine(App, "factory.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var e = Assert.Throws<FactoryException>(() => new AppFolder().Replace(Package(), Launcher(), App));
            Assert.Contains($" held by PID {Environment.ProcessId} (", e.Message);
        }
    }
}
