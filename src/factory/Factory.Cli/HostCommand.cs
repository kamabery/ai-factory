using Factory.Cli.Abstractions;
using Factory.Core;

namespace Factory.Cli;

/// <summary>
/// <c>factory host install [--port &lt;n&gt;]|status|stop|publish|start|uninstall</c> (contract, "Host"). It holds no board
/// lock: a publish lasts minutes. A refusal is one line on stderr and exit 1.
/// </summary>
public sealed class HostCommand(HostService host) : IStandaloneCommand
{
    private const string Usage = "host refused: usage: host install [--port <n>]|status|stop|publish|start|uninstall";

    public string Name => "host";

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            switch (args.Count > 0 ? args[0] : "")
            {
                case "status": foreach (var line in host.Status()) stdout.WriteLine(line); return 0;
                case "stop": host.Stop(stdout); return 0;
                case "start": host.Start(stdout); return 0;
                case "publish": host.Publish(stdout); return 0;
                case "uninstall": host.Uninstall(stdout); return 0;
                case "install":
                    string? port = null;
                    if (args.Count == 3 && args[1] == "--port") port = args[2];
                    else if (args.Count != 1) throw new FactoryException(Usage);
                    host.Install(port, stdout);
                    return 0;
                default:
                    throw new FactoryException(Usage);
            }
        }
        catch (FactoryException e)
        {
            stderr.WriteLine(e.Message);
            return 1;
        }
    }
}
