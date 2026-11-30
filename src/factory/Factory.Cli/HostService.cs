using System.Globalization;
using System.Text;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory host ...</c> (contract, "Host", spec 25): the local board as a Windows service running a published copy of
/// this checkout. Every refusal is a <see cref="FactoryException"/> with its one line.
/// </summary>
public sealed class HostService(IServiceControl service, IUserPath userPath, IPasswordPrompt prompt, IHostBusy busy, IHostPublisher publisher,
    IHttpProbe http, IPause pause, IFileStore files, IFactoryPaths paths, CliEnvironment host)
{
    private const int WaitSeconds = 60;
    private const string Name = HostFiles.ServiceName;

    private string App => HostFiles.AppDir(host.LocalAppData);

    private string SettingsPath => HostFiles.SettingsPath(host.LocalAppData);

    private static string Url(int port) => $"http://localhost:{port.ToString(CultureInfo.InvariantCulture)}/";

    public IReadOnlyList<string> Status()
    {
        Supported();
        var state = service.State(Name);
        if (state == ServiceState.NotInstalled) return ["factory host: not installed"];
        var s = Settings();
        var first = state == ServiceState.Running && s is not null ? $"factory host: running on {Url(s.Port)}" : $"factory host: {Word(state)}";
        return s is null ? [first] : [first, $"published {s.Branch} {s.Commit} at {s.PublishedAt} from {s.Checkout}"];
    }

    public void Stop(TextWriter output)
    {
        Supported();
        var state = service.State(Name);
        if (state == ServiceState.NotInstalled) throw new FactoryException("host stop refused: not installed; factory host install first");
        if (state != ServiceState.Stopped)
        {
            Guard();
            service.Stop(Name);
            WaitStopped("host stop refused");
        }
        output.WriteLine("factory host: stopped");
    }

    public void Start(TextWriter output)
    {
        Supported();
        var state = service.State(Name);
        if (state == ServiceState.NotInstalled) throw new FactoryException("host start refused: not installed; factory host install first");
        var s = Settings() ?? throw new FactoryException($"host start refused: no {SettingsPath}; factory host uninstall, then install");
        var url = Url(s.Port);
        if (state is not (ServiceState.Running or ServiceState.StartPending)) service.Start(Name);
        var last = "";
        for (var i = 0; i < WaitSeconds; i++)
        {
            state = service.State(Name);
            if (state == ServiceState.Stopped)
                throw new FactoryException("host start refused: the service stopped; see Event Viewer, Windows Logs > Application");
            if (state == ServiceState.Running)
            {
                var r = http.Get(url, TimeSpan.FromSeconds(5));
                if (r.Status == 200)
                {
                    output.WriteLine($"factory host: running on {url}");
                    return;
                }
                last = r.Status == 0 ? r.Body : r.Status.ToString(CultureInfo.InvariantCulture);
            }
            pause.Sleep(TimeSpan.FromSeconds(1));
        }
        throw new FactoryException($"host start refused: {url} did not answer 200 within {WaitSeconds} s (last: {(last.Length > 0 ? last : Word(state))})");
    }

    public void Publish(TextWriter output)
    {
        Supported();
        FromCheckout("publish");
        var state = service.State(Name);
        if (state == ServiceState.NotInstalled) throw new FactoryException("host publish refused: not installed; factory host install first");
        if (state != ServiceState.Stopped) throw new FactoryException("host publish refused: the factory is running; factory host stop first");
        var s = Settings() ?? throw new FactoryException($"host publish refused: no {SettingsPath}; factory host uninstall, then install");
        Playwright(s);
        s = publisher.Publish(Checkout, s, output);
        Save(s);
        output.WriteLine($"factory host: published {s.Branch} {s.Commit}");
    }

    public void Install(string? port, TextWriter output)
    {
        Supported();
        FromCheckout("install");
        if (!service.IsElevated) throw new FactoryException("host install refused: run it from an elevated terminal, once");
        if (service.State(Name) != ServiceState.NotInstalled)
            throw new FactoryException($"host install refused: the {Name} service already exists; factory host uninstall first");
        var p = HostFiles.DefaultPort;
        if (port is not null && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p is < 1 or > 65535))
            throw new FactoryException($"host install refused: --port must be 1 to 65535, not {port}");

        var account = service.Account;
        var password = prompt.Read($"Password for {account} (the service runs as you): ");
        if (!service.CheckPassword(account, password)) throw new FactoryException($"host install refused: Windows rejected that password for {account}");

        var s = new HostSettings { App = App, Port = p, Checkout = Checkout };
        s.Environment["FACTORY_HOME"] = Path.GetFullPath(paths.Home);
        if (paths.EnvFile is { } env) s.Environment["FACTORY_ENV_FILE"] = Path.GetFullPath(env);
        s.Environment["FACTORY_TEMPLATES"] = Path.GetFullPath(paths.TemplatesRoot);
        Playwright(s);
        s = publisher.Publish(Checkout, s, output);
        Save(s);

        var dotnet = Path.Combine(host.DotnetRoot ?? "", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        service.Create(Name, HostFiles.DisplayName, $"\"{dotnet}\" \"{Path.Combine(App, "Factory.Server.dll")}\" --port {p.ToString(CultureInfo.InvariantCulture)}",
            account, password);
        output.WriteLine($"service: {Name} runs as {account}, starts with Windows");

        var kept = new List<string>();
        foreach (var entry in userPath.Get())
        {
            if (HostFiles.Same(Expand(entry), App)) continue;
            if (files.Stat(Path.Combine(Expand(entry), "factory.exe")) is not null) { output.WriteLine($"PATH: removed {entry} (another factory.exe)"); continue; }
            kept.Add(entry);
        }
        userPath.Set([App, .. kept]);
        output.WriteLine($"PATH: {App} first (open a new terminal to use it)");
        Start(output);
    }

    public void Uninstall(TextWriter output)
    {
        Supported();
        if (!service.IsElevated) throw new FactoryException("host uninstall refused: run it from an elevated terminal");
        var state = service.State(Name);
        if (state == ServiceState.NotInstalled)
        {
            output.WriteLine("factory host: not installed");
            return;
        }
        if (state != ServiceState.Stopped)
        {
            Guard();
            service.Stop(Name);
            WaitStopped("host uninstall refused");
        }
        service.Delete(Name);
        userPath.Set([.. userPath.Get().Where(e => !HostFiles.Same(Expand(e), App))]);
        output.WriteLine($"factory host: uninstalled (left {HostFiles.Folder(host.LocalAppData)} and the state alone)");
    }

    private void Supported()
    {
        if (!service.Supported) throw new FactoryException("host refused: the factory host is a Windows service; Linux is a follow-up");
    }

    private void FromCheckout(string verb)
    {
        if (paths.IsToolInstall)
            throw new FactoryException($"host {verb} refused: run it from the checkout's build (dotnet run --project src/factory/Factory.Cli -- host {verb})");
    }

    private void Guard()
    {
        if (busy.Holder() is { } holder) throw new FactoryException($"host busy: {holder}");
    }

    /// <summary>Waits until the service is stopped and the server has released serve.lock.</summary>
    private void WaitStopped(string refusal)
    {
        var home = Settings()?.Environment.GetValueOrDefault("FACTORY_HOME") ?? paths.Home;
        var serveLock = Path.Combine(home, "serve.lock");
        for (var i = 0; i < WaitSeconds; i++)
        {
            if (service.State(Name) == ServiceState.Stopped && files.Stat(serveLock) is null) return;
            pause.Sleep(TimeSpan.FromSeconds(1));
        }
        throw new FactoryException($"{refusal}: the service did not stop within {WaitSeconds} s");
    }

    private string Checkout => Path.GetFullPath(Path.Combine(paths.ScriptsDir, "..", ".."));

    /// <summary>
    /// The published copy has no factory/tests/dashboard/node_modules, so signin-smoke.mjs finds the checkout's Playwright
    /// through NODE_PATH, as a tool install's does (contract, "Host"). Publish sets it too, for an install from before it.
    /// </summary>
    private void Playwright(HostSettings s) =>
        s.Environment["NODE_PATH"] = Path.Combine(Checkout, "factory", "tests", "dashboard", "node_modules");

    private HostSettings? Settings() =>HostFiles.Parse(files.ReadText(SettingsPath));

    private void Save(HostSettings s)
    {
        files.EnsureDirectory(HostFiles.Folder(host.LocalAppData));
        files.WriteAtomic(SettingsPath, new UTF8Encoding(false).GetBytes(HostFiles.Serialize(s)));
    }

    private static string Expand(string entry) => Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));

    private static string Word(ServiceState state) => state switch
    {
        ServiceState.StartPending => "starting",
        ServiceState.StopPending => "stopping",
        ServiceState.Running => "running",
        _ => "stopped",
    };
}
