# Self-hosting the local factory

Spec 25. The local board runs as a Windows service, from a published copy of the factory outside the checkout, on a
port that never changes, and installs from Edge or Chrome as an app that notifies you and badges the jobs waiting on
you. A build in the checkout never touches the running copy, and a Claude session republishes it with the `republish`
skill. The rules are in the contract, "Host" (`FACTORY-CONTRACT.md`).

Windows only. On Linux and macOS, keep using `factory serve`.

## Install, once

From the checkout, in an **elevated** terminal:

```powershell
dotnet run --project src/factory/Factory.Cli -- host install            # port 41317
dotnet run --project src/factory/Factory.Cli -- host install --port 5050
```

It asks for your Windows password: the service runs as you, so your claude sign-in, the GitHub App key in Credential
Manager, git and az keep working, and Windows stores the password for the service. Then it:

1. runs the dashboard's `npm test` and `npm run build`, packs the factory, and puts it in
   `%LOCALAPPDATA%\ai-factory\host\app`;
2. writes `%LOCALAPPDATA%\ai-factory\host\host.json`: the port, this checkout, and the state, `.env` and template
   workspace the checkout uses today, so the board keeps its jobs;
3. creates the `ai-factory` service (automatic start, restart on failure), lets you start and stop it without
   elevation, and gives your account the right to log on as a service;
4. puts the app folder first on your user `PATH` and removes other folders holding a `factory.exe` (a stale temp copy),
   so `factory` in a new terminal is the board's own build;
5. starts the service and prints `factory host: running on http://localhost:41317/`.

Why 41317: not 4317, which dev runs and the AppHost keep, and not a common port such as 8080. The app you install is
tied to its origin, so the port is fixed at install.

## The app

Open `http://localhost:41317/` in Edge and choose **Install** (the app icon in the address bar, or **Apps > Install this
site as an app**). It opens in its own window. Click **Notify** in its header once to allow notifications. While the
window is open:

- the taskbar badge counts the jobs waiting on you (Ready for review and Blocked);
- a job reaching Ready for review, a job reaching Blocked, and a failed canary each show one notification.

Nothing notifies while the window is closed (Web Push is a follow-up).

## Day to day

```powershell
factory host status      # running on http://localhost:41317/, and the branch and commit published
factory host stop        # refused while a job builds, the canary runs, the runner drains or an idea turn runs
factory host start
```

To put a change to the factory on the board, ask Claude to **republish** (the `republish` skill), or do it by hand:

```powershell
factory host stop
dotnet run --project src/factory/Factory.Cli -- host publish   # from the checkout's build, any branch, dirty or not
factory host start
```

`publish` is refused while the service runs, and from the installed copy (it cannot replace its own folder). A red
`npm test`, `npm run build` or `dotnet pack` leaves the published copy as it was.

## Uninstall

In an elevated terminal: `factory host uninstall`. It stops and deletes the service and takes the app folder off `PATH`.
`%LOCALAPPDATA%\ai-factory\host` and the board's state are left alone.

## When it goes wrong

- **`host start refused: the service stopped`**: Event Viewer, Windows Logs > Application, source `ai-factory`, has
  the server's error. A port another app holds is the usual one: uninstall and install with `--port`.
- **`host publish refused: ... is in use`**: a `factory` command from the installed copy is still running (a detached
  PR sync, say, or a child the old copy started just before `host stop`, which `host stop` does not see). The refusal
  names each holder, `held by PID <pid> (<name>, started <time>)`. Run the publish again in a minute; one that never
  exits can be ended in Task Manager (Details, add the Command line column).
- **A changed Windows password**: the service fails to log on. Uninstall, then install again.
