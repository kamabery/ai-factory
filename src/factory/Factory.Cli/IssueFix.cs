using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// An issue's fix on its way to a job (contract, "Issues", "A proposal"): the clone the issue-fixer reads, the checks its spec must pass, and the approved
/// job made from it.
/// </summary>
public sealed class IssueFix(IFactoryPaths paths, IFileStore files, IGitHub github, IGitClient git, IDotEnv dotEnv, IOptions<FactoryOptions> options, TimeProvider clock)
{
    private string Dir(string id) => Path.Combine(paths.Home, "issues", id);
    private string Clone(string id) => Path.Combine(paths.WorkRoot, "issues", id);
    private string Spec(string id) => Path.Combine(Dir(id), "spec.md");

    /// <summary>The factory's own repo, unless .env says another.</summary>
    public static string FactoryRepo(IDotEnv dotEnv) => dotEnv.Get("FACTORY_SOURCE_REPO") is { Length: > 0 } repo ? repo : "kamabery/ai-factory";

    /// <summary>The repo that gets the fix: the app's own, the factory's, else the templates'.</summary>
    public string Repo(JsonObject issue) => IssueList.App(issue) ?? (IssueList.Kind(issue) == "factory" ? FactoryRepo(dotEnv) : null) ?? dotEnv.Get("FACTORY_TEMPLATES_REPO")
        ?? throw new FactoryException("issue refused: set FACTORY_TEMPLATES_REPO in .env to the template-projects repo");

    /// <summary>A fresh clone with its history, which says the job that brought a problem in, and the issue as facts.json; the clone's folder.</summary>
    public string Prepare(JsonObject issue)
    {
        var id = IssueList.Id(issue);
        var repo = Repo(issue);
        var clone = Clone(id);
        Clean(id);
        files.EnsureDirectory(Path.GetDirectoryName(clone)!);
        var r = git.Run(Path.GetDirectoryName(clone)!, [.. github.GitAuth(), "clone", "-q", "--branch", "main", github.CloneUrl(repo), clone]);
        if (r.Code != 0) throw new FactoryException($"issue refused: clone of {repo} failed: {r.Out}");
        files.EnsureDirectory(Dir(id));
        foreach (var f in (string[])["proposal.md", "spec.md"]) files.DeleteFile(Path.Combine(Dir(id), f));
        var facts = issue.DeepClone().AsObject();
        facts["repo"] = repo;
        files.WriteAtomic(Path.Combine(Dir(id), "facts.json"), Encoding.UTF8.GetBytes(PsJson.Write(facts, Environment.NewLine)));
        return clone;
    }

    /// <summary>A spec that <c>approve</c> would refuse is refused here, where the agent can still be asked again. Its hash, or null when it needs none.</summary>
    public string? Check(JsonObject issue, IssueProposal proposal)
    {
        var id = IssueList.Id(issue);
        if (proposal.Ask is not null || proposal.Person is not null || proposal.Close is not null) return null;
        // No job may make the factory's own.
        if (IssueList.Kind(issue) == "factory" || (proposal.Kind == "factory" && IssueList.Kind(issue) == "unsure")) return null;
        var md = files.ReadText(Spec(id)) ?? throw new FactoryException("issue refused: there is no spec.md beside the proposal");
        IdeaTools.RequireSpec(Clone(id), md);
        var meta = SpecText.Meta(PsText.Lines(md));
        if (!PsJsonReader.Is(meta.Repo, Repo(issue))) throw new FactoryException($"issue refused: its spec is for '{meta.Repo}', and the fix belongs in {Repo(issue)}");
        if (meta.Gate.Count == 0) throw new FactoryException("issue refused: the spec's '## Gate' has no '- <name>: `<command>`' lines");
        return Hash(md);
    }

    private static string Hash(string md) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(md)));

    /// <summary>The approved job, through the commands an idea's spec goes through.</summary>
    public string Approve(JsonObject issue, IBoardSession session)
    {
        var id = IssueList.Id(issue);
        // What was checked is what is approved: agents can write in the state folder.
        if (files.ReadText(Spec(id)) is not { } md || !PsJsonReader.Is(PsJsonReader.Str(issue["proposal"]?["spec"]), Hash(md)))
            throw new FactoryException($"issue refused: {id}'s spec changed since it was proposed; ask for changes, which writes it again");
        var idea = new NewIdeaCommand(paths, files, github, clock)
            .Run(CommandArgs.Parse(["new-idea", $"{id}: {PsJsonReader.Text(issue["title"])}", "-Target", Repo(issue)]), session).Out[0];
        var job = new AddSpecCommand(paths, files, options, clock).Run(CommandArgs.Parse(["add-spec", idea, Spec(id)]), session).Out[0];
        new ApproveCommand(paths, files, clock).Run(CommandArgs.Parse(["approve", job]), session);
        new IdeaDoneCommand(clock).Run(CommandArgs.Parse(["idea-done", idea]), session);
        return job;
    }

    public void Clean(string id)
    {
        // A locked file is left for the next one.
        try { files.DeleteDirectory(Clone(id)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
