using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Runner.Abstractions;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Runner;

/// <summary>
/// One claude pass (contract, "Runner"): writes headless-settings.json, then runs
/// <c>claude -p &lt;prompt&gt; [--resume s] --plugin-dir ... --settings ... --add-dir &lt;state&gt; --output-format stream-json
/// --verbose --permission-mode acceptEdits</c> in the work dir, or FACTORY_CLAUDE_CMD (a program and its leading arguments) with the same arguments.
/// Every output line goes to the run log as it arrives, through one stream shared for reading, so a reader (the
/// dashboard's Output tab) can never make a write fail.
/// </summary>
public sealed class ClaudeRunner(IFactoryPaths paths, IFileStore files, IOptions<RunnerOptions> options) : IClaudeRunner
{
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>What one evaluation may cost (Kurt, 2026-12-23).</summary>
    private const string EvaluationBudgetUsd = "5";

    /// <summary>What one proposal of a fix may cost (spec 46).</summary>
    private const string ProposalBudgetUsd = "3";

    /// <summary>Guards what the jobs of one runner share: the settings file and the console's code page.</summary>
    private static readonly Lock Shared = new();
    private static int _consoleUsers;
    private static Encoding? _consoleWas;

    private string FactoryRoot => Path.GetFullPath(Path.Combine(paths.ScriptsDir, "..", ".."));

    public ClaudeRun Run(string jobId, string prompt, string workDir, string log, IReadOnlyDictionary<string, string?> childEnv, string resumeSession)
    {
        var settings = Path.Combine(paths.Home, "headless-settings.json");
        var text = PsJson.Write(HeadlessSettings.Build(FactoryRoot, paths.TemplatesRoot, paths.Home), Environment.NewLine);
        // Every job shares this file: left alone when it is right, since another job's claude may be reading it.
        lock (Shared) if (files.ReadText(settings) != text) files.WriteAtomic(settings, Utf8.GetBytes(text));
        files.EnsureDirectory(Path.GetDirectoryName(log)!);

        var psi = Start(Arguments(prompt, resumeSession, FactoryRoot, paths.TemplatesRoot, settings, paths.Home));
        // A fake claude sees the session it would continue.
        if (options.Value.ClaudeCmd is { Length: > 0 }) psi.Environment["FACTORY_CLAUDE_RESUME"] = resumeSession;
        return Stream(psi, jobId, workDir, log, childEnv);
    }

    public ClaudeRun Evaluate(string jobId, string prompt, string jobDir, string? ideaDir, string log, IReadOnlyDictionary<string, string?> childEnv)
    {
        // One evaluation runs at a time, so this file is its own.
        var settings = Path.Combine(paths.Home, "eval-settings.json");
        files.WriteAtomic(settings, Utf8.GetBytes(PsJson.Write(HeadlessSettings.Evaluator(FactoryRoot, jobDir), Environment.NewLine)));
        files.EnsureDirectory(Path.GetDirectoryName(log)!);
        return Stream(Start(EvaluatorArguments(prompt, FactoryRoot, settings, ideaDir)), jobId, jobDir, log, childEnv);
    }

    public ClaudeRun Propose(string id, string prompt, string clone, string issueDir, string log, IReadOnlyDictionary<string, string?> childEnv)
    {
        // One proposal runs at a time, so this file is its own.
        var settings = Path.Combine(paths.Home, "issue-settings.json");
        files.WriteAtomic(settings, Utf8.GetBytes(PsJson.Write(HeadlessSettings.IssueFixer(FactoryRoot, issueDir), Environment.NewLine)));
        files.EnsureDirectory(issueDir);
        return Stream(Start(IssueFixerArguments(prompt, FactoryRoot, settings, issueDir)), id, clone, log, childEnv);
    }

    /// <summary>Runs claude in <paramref name="workDir"/>, each output line going to <paramref name="log"/> as it arrives.</summary>
    private ClaudeRun Stream(ProcessStartInfo psi, string jobId, string workDir, string log, IReadOnlyDictionary<string, string?> childEnv)
    {
        psi.WorkingDirectory = workDir;
        psi.RedirectStandardOutput = psi.RedirectStandardError = psi.RedirectStandardInput = true;
        psi.UseShellExecute = false;
        psi.StandardOutputEncoding = psi.StandardErrorEncoding = Utf8;
        foreach (var (name, value) in childEnv)
            if (value is null) psi.Environment.Remove(name); else psi.Environment[name] = value;
        // The skill, the agents and the hooks call `factory` by name: this build's CLI comes first on PATH.
        psi.Environment["PATH"] = paths.CommandDir + Path.PathSeparator + (psi.Environment.TryGetValue("PATH", out var path) ? path : "");
        if (options.Value.DotnetRoot is { } root && !(psi.Environment.TryGetValue("DOTNET_ROOT", out var had) && !string.IsNullOrEmpty(had))) psi.Environment["DOTNET_ROOT"] = root;
        psi.Environment["FACTORY_JOB"] = jobId;
        psi.Environment["FACTORY_HOME"] = paths.Home;
        // The agents run `factory` in the target's clone, where walking up finds the target's root and no .env: hand
        // down this factory's checkout and .env, or read-reviews takes deploys for off (local J-037, 2026-11-21).
        psi.Environment["FACTORY_REPO"] = FactoryRoot;
        if (paths.EnvFile is { Length: > 0 } envFile) psi.Environment["FACTORY_ENV_FILE"] = envFile;
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var output = new StreamWriter(new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), Utf8) { AutoFlush = true };
        JsonObject? result = null;
        DateTimeOffset? resetsAt = null;
        var gate = new object();
        void Line(object _, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (gate)
            {
                output.Write(e.Data + "\n");
                if (e.Data.Contains("\"total_cost_usd\"", StringComparison.Ordinal))
                {
                    try { result = JsonNode.Parse(e.Data) as JsonObject ?? result; } catch (JsonException) { }
                }
                resetsAt = RateLimitEvent.ResetsAt(e.Data) ?? resetsAt;
            }
        }
        // claude writes UTF-8; a runner started by serve.ps1 has a console on the OEM code page, which a child inherits.
        var restore = ConsoleUtf8();
        try
        {
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += Line;
            p.ErrorDataReceived += Line;
            p.Start();
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.WaitForExit();
            lock (gate) return new ClaudeRun(p.ExitCode, result, resetsAt);
        }
        finally { restore?.Invoke(); }
    }

    /// <summary>claude, or FACTORY_CLAUDE_CMD (a program and its leading arguments; contract, "Implementations"), with these arguments.</summary>
    private ProcessStartInfo Start(IReadOnlyList<string> arguments)
    {
        var cmd = options.Value.ClaudeCmd is { Length: > 0 } fake ? Factory.Core.CommandOverride.Parse("FACTORY_CLAUDE_CMD", fake) : [Factory.Store.ClaudeCli.Executable()];
        var psi = new ProcessStartInfo(cmd[0]);
        foreach (var a in cmd.Skip(1).Concat(arguments)) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>claude's arguments for one pass (contract, "Runner", step 3).</summary>
    public static IReadOnlyList<string> Arguments(string prompt, string resumeSession, string factoryRoot, string templatesRoot, string settings, string home)
    {
        var args = new List<string> { "-p", prompt };
        if (resumeSession.Length > 0) args.AddRange(["--resume", resumeSession]);
        // The factory's own plugin, and the template workspace as the aspire-starter plugin (boot-strap-app, enhance-app).
        args.AddRange(["--plugin-dir", Path.Combine(factoryRoot, "factory", "plugin"), "--plugin-dir", templatesRoot]);
        args.AddRange(["--settings", settings, "--add-dir", home, "--output-format", "stream-json", "--verbose", "--permission-mode", "acceptEdits"]);
        return args;
    }

    /// <summary>claude's arguments for the evaluator's pass.</summary>
    public static IReadOnlyList<string> EvaluatorArguments(string prompt, string factoryRoot, string settings, string? ideaDir)
    {
        // Its tools and its one writable file are the fence, so the person's own MCP servers and permission mode stay out.
        var args = new List<string>
        {
            "-p", prompt, "--agent", "factory:evaluator", "--plugin-dir", Path.Combine(factoryRoot, "factory", "plugin"),
            "--tools", "Read,Grep,Glob,Write", "--strict-mcp-config", "--max-budget-usd", EvaluationBudgetUsd, "--settings", settings,
            "--output-format", "stream-json", "--verbose", "--permission-mode", "default",
        };
        if (ideaDir is not null) args.AddRange(["--add-dir", ideaDir]);
        return args;
    }

    /// <summary>claude's arguments for the issue-fixer's pass: the clone's own settings and hooks stay out, as they are another repo's.</summary>
    public static IReadOnlyList<string> IssueFixerArguments(string prompt, string factoryRoot, string settings, string issueDir) =>
    [
        "-p", prompt, "--agent", "factory:issue-fixer", "--plugin-dir", Path.Combine(factoryRoot, "factory", "plugin"),
        "--tools", "Read,Grep,Glob,Write,Bash", "--strict-mcp-config", "--setting-sources", "", "--max-budget-usd", ProposalBudgetUsd, "--settings", settings,
        "--output-format", "stream-json", "--verbose", "--permission-mode", "default", "--add-dir", issueDir,
    ];

    private static Action? ConsoleUtf8()
    {
        // The first job in switches the console to UTF-8, and the last one out restores it.
        lock (Shared)
        {
            try
            {
                if (_consoleUsers == 0)
                {
                    _consoleWas = Console.OutputEncoding;
                    Console.OutputEncoding = Utf8;
                }
                _consoleUsers++;
                return () =>
                {
                    lock (Shared)
                    {
                        if (--_consoleUsers > 0) return;
                        try { Console.OutputEncoding = _consoleWas!; } catch (IOException) { }
                    }
                };
            }
            catch (IOException) { return null; }
        }
    }
}
