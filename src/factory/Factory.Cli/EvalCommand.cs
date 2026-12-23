using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// <c>eval &lt;id&gt; -File &lt;eval.md&gt; [-By factory -Cost &lt;usd&gt;]</c>: records a finished job's evaluation (contract, "Evaluations"): the
/// markdown as <c>evals/&lt;id&gt;.md</c>, and an <see cref="EvalSnapshot"/> as <c>evals/&lt;id&gt;.json</c> with who wrote it. A human rating
/// already given is kept, and the evaluation the factory owed the job is settled.
/// </summary>
public sealed class EvalCommand(IFactoryPaths paths, IFileStore files, IOptions<FactoryOptions> options, TimeProvider clock) : ICommand
{
    public string Name => "eval";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Ready, Stages.Done, Stages.Discarded], "eval");
        var file = args.Named("File");
        var text = file.Length == 0 ? null : files.ReadText(Path.GetFullPath(file, options.Value.WorkingDirectory));
        if (text is null) throw new FactoryException($"eval file not found: {file}");
        var rating = EvalRating.Of(SpecText.FirstLine(text)) ?? throw new FactoryException($"no 'Rating: good|mixed|poor' first line in {file}", 2);
        var by = args.Named("By") is { Length: > 0 } who ? who : "session";
        if (!PsJsonReader.In(by, "factory", "session")) throw new FactoryException("eval: -By must be factory or session");
        var dir = Path.Combine(paths.Home, "evals");
        var json = Path.Combine(dir, $"{j.Id}.json");
        // The factory never replaces an evaluation; a session may (contract, "The factory's evaluation").
        if (by == "factory" && files.Stat(json) is not null) throw new FactoryException($"eval refused: {j.Id} already has an evaluation");
        var snap = new EvalSnapshot(paths, files).Of(j, clock.GetUtcNow(), rating);
        snap["by"] = by;
        snap["evalCostUsd"] = by == "factory" && EvalCost.Sum(j.Node["eval"]?["costUsd"], args.Named("Cost")) is { } usd ? PsNumber.Double(usd) : null;
        if (Read(json)?["human"] is { } human && PsJsonReader.Truthy(human)) snap["human"] = human.DeepClone();
        files.EnsureDirectory(dir);
        files.CopyFile(Path.GetFullPath(file, options.Value.WorkingDirectory), Path.Combine(dir, $"{j.Id}.md"));
        files.WriteAtomic(json, Encoding.UTF8.GetBytes(PsJson.Write(snap, Environment.NewLine)));
        if (j.Node.Remove("eval")) session.Save();
        session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "eval"), ("detail", rating)));
        return CommandResult.Ok();
    }

    private JsonObject? Read(string path)
    {
        try { return files.ReadText(path) is { } t ? JsonNode.Parse(t) as JsonObject : null; }
        catch (JsonException) { return null; }
    }
}
