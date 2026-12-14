using System.IO.Compression;
using Factory.Cli.Abstractions;
using Factory.Core;

namespace Factory.Cli;

/// <summary>
/// The host's app folder (contract, "Host", Publishing): the package's <c>tools/&lt;tfm&gt;/any/</c> files and the CLI's
/// launcher go into <c>app.new</c>, then <c>app</c> becomes <c>app.old</c>, <c>app.new</c> becomes <c>app</c>, and
/// <c>app.old</c> is deleted. Windows will not move a folder holding a running program's files: then nothing changes, and the refusal names the
/// processes holding it (<see cref="RestartManager"/>).
/// A virus scanner can hold the fresh <c>app.new</c> for a moment, so that move is retried; if it never goes, the old
/// app is put back. An <c>app.old</c> with no <c>app</c> is a swap cut short, and is put back before anything else.
/// </summary>
public sealed class AppFolder(Action<string, string> move, Action<TimeSpan> pause, Func<string, IReadOnlyList<string>> holders) : IAppFolder
{
    private const int Tries = 10;

    public AppFolder() : this(Directory.Move, Thread.Sleep, RestartManager.Holders) { }

    public AppFolder(Action<string, string> move, Action<TimeSpan> pause) : this(move, pause, _ => []) { }

    public void Replace(string package, string launcher, string app)
    {
        var stage = app + ".new";
        var old = app + ".old";
        if (!Directory.Exists(app) && Directory.Exists(old)) move(old, app);
        Delete(stage);
        Delete(old);
        Directory.CreateDirectory(stage);
        try
        {
            using (var zip = ZipFile.OpenRead(package))
            {
                var prefix = zip.Entries.Select(e => e.FullName).FirstOrDefault(n => n.StartsWith("tools/", StringComparison.Ordinal) && n.EndsWith("/factory.dll", StringComparison.Ordinal))
                    is { } cli ? cli[..(cli.Length - "factory.dll".Length)] : throw new FactoryException($"host publish refused: {package} holds no tools/<tfm>/any/factory.dll");
                foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.Name.Length > 0))
                {
                    var to = Path.GetFullPath(Path.Combine(stage, e.FullName[prefix.Length..]));
                    if (!to.StartsWith(Path.GetFullPath(stage) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    e.ExtractToFile(to, true);
                }
            }
            // factory.exe on every OS: the host is a Windows service, and a bare "factory" would collide with the factory/ folder.
            File.Copy(launcher, Path.Combine(stage, "factory.exe"), true);
            if (Directory.Exists(app))
            {
                try { move(app, old); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    var held = holders(app);
                    throw new FactoryException($"host publish refused: {app} is in use: {e.Message.Trim()} "
                        + (held.Count > 0 ? $"held by {string.Join(", ", held)}" : "(a factory command from it may still be running)"));
                }
            }
            MoveIn(stage, app, old);
        }
        catch
        {
            Delete(stage);
            throw;
        }
        Delete(old);
    }

    private void MoveIn(string stage, string app, string old)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { move(stage, app); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt < Tries) { pause(TimeSpan.FromSeconds(1)); continue; }
                if (Directory.Exists(old)) move(old, app);
                throw new FactoryException($"host publish refused: {stage} could not become {app}: {e.Message.Trim()} (the old app is back)");
            }
        }
    }

    private static void Delete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
