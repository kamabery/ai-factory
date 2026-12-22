using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>prototype-approve &lt;I-NNN&gt;</c>: the human approved the idea's prototype (contract, "Ideas", "A UI idea decides its
/// prototype"; spec 30). Its specs are written against it, and add-spec copies it into the job.
/// </summary>
public sealed class PrototypeApproveCommand(IFactoryPaths paths, IFileStore files, TimeProvider clock) : ICommand
{
    public string Name => "prototype-approve";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var i = session.Board.Idea(args.Arg(1));
        if (!PsJsonReader.In(i.Status, "waiting", "drafting")) throw Refused($"{i.Id} is {i.Status}");
        if (files.Stat(Path.Combine(paths.Home, "ideas", i.Id, "prototype", "index.html")) is null)
            throw Refused($"{i.Id} has no prototype (ideas/{i.Id}/prototype/index.html)");
        if (PsJsonReader.Str(i.Node["prototype"]) == "approved") throw Refused($"{i.Id}'s prototype is already approved");
        var now = clock.GetUtcNow();
        i.Node["prototype"] = "approved";
        i.Node["prototypeApprovedAt"] = Iso.Format(now);
        session.Save();
        session.AddEvent(Events.Create(now, ("idea", i.Id), ("kind", "idea"), ("detail", "prototype-approved")));
        return CommandResult.Ok();
    }

    private static FactoryException Refused(string why) => new($"prototype-approve refused: {why}");
}
