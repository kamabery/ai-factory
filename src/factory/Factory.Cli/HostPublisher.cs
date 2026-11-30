using System.Globalization;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;

namespace Factory.Cli;

/// <summary>
/// <c>host publish</c>'s steps (contract, "Host", Publishing): the dashboard's <c>npm test</c> and <c>npm run build</c>,
/// <c>dotnet pack</c> of the CLI into a temp folder, then the app folder swap. A red step refuses with its output's tail,
/// before the app folder is touched.
/// </summary>
public sealed class HostPublisher(IProcessRunner processes, IGitClient git, IAppFolder app, IFileStore files, CliEnvironment host, TimeProvider clock)
    : IHostPublisher
{
    private const int TailLines = 15;

    public HostSettings Publish(string checkout, HostSettings settings, TextWriter output)
    {
        var dashboard = Path.Combine(checkout, "src", "factory", "Factory.Dashboard");
        var npm = OperatingSystem.IsWindows() ? ToolPath.Find("npm.cmd", host.Get("PATH")) : "npm";
        Step(output, "npm test", npm, ["test"], dashboard);
        Step(output, "npm run build", npm, ["run", "build"], dashboard);

        var temp = Path.Combine(host.TempPath, $"factory-host-publish-{host.ProcessId.ToString(CultureInfo.InvariantCulture)}");
        try
        {
            var project = Path.Combine(checkout, "src", "factory", "Factory.Cli", "Factory.Cli.csproj");
            Step(output, "dotnet pack", "dotnet", ["pack", project, "-c", "Release", "-o", temp], checkout);
            var package = files.Files(temp).Select(f => f.Path).FirstOrDefault(p => p.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
                ?? throw new FactoryException($"host publish refused: dotnet pack left no package in {temp}");
            var launcher = Path.Combine(checkout, "artifacts", "bin", "Factory.Cli", "release", OperatingSystem.IsWindows() ? "factory.exe" : "factory");
            output.WriteLine($"publish: {settings.App}");
            app.Replace(package, launcher, settings.App);
            // Git Bash resolves `factory` to the factory/ folder beside factory.exe and stops (exit 127), so the agents'
            // PATH gets bin, which holds only these launchers (contract, "Host").
            var bin = Path.Combine(settings.App, "bin");
            files.WriteAtomic(Path.Combine(bin, "factory"), Utf8("#!/bin/sh\nexec \"$(dirname \"$0\")/../factory.exe\" \"$@\"\n"));
            files.WriteAtomic(Path.Combine(bin, "factory.cmd"), Utf8("@\"%~dp0..\\factory.exe\" %*\r\n"));
        }
        finally
        {
            try { files.DeleteDirectory(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        settings.Branch = git.Run(checkout, "rev-parse", "--abbrev-ref", "HEAD").Out.Trim();
        var commit = git.Run(checkout, "rev-parse", "--short", "HEAD").Out.Trim();
        var dirty = git.Run(checkout, "status", "--porcelain").Out.Trim().Length > 0;
        settings.Commit = dirty ? commit + "+dirty" : commit;
        settings.PublishedAt = clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        return settings;
    }

    private static byte[] Utf8(string text) => new System.Text.UTF8Encoding(false).GetBytes(text);

    private void Step(TextWriter output, string name, string program, IReadOnlyList<string> args, string directory)
    {
        output.WriteLine($"publish: {directory}: {name}");
        var r = processes.Run(program, args, directory);
        if (r.ExitCode == 0) return;
        var lines = $"{r.StdOut}\n{r.StdErr}".Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        throw new FactoryException($"host publish refused: {name} failed (exit {r.ExitCode}): {string.Join(" | ", lines.TakeLast(TailLines))}");
    }
}
