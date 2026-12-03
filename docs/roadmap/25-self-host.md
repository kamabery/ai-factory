# 25: Self-host the local factory: a Windows service, an installable app, and a republish skill

**Status:** done. Merged in PR #39 (2026-11-30), live-proven 2026-11-30; see [Live proof](#live-proof). Released to the cloud board in ai-factory 0.4.5 (PR #43). **Branch:** `feature/25-self-host`. **Depends on:** 17, 24.

## Why

The local board runs out of the dev build folder: `factory serve` starts
`artifacts/bin/Factory.Server/debug/Factory.Server.dll`, the folder `dotnet build src/factory` writes to. On
2026-11-25, while adding the Open observability button, every test build failed with `MSB3027 ... The file is locked by:
"factory (17712)"` until the board was stopped, and stopping it from a Claude session was (rightly) refused as a
destructive action. So every small change to the factory means stopping the board by hand, building, and starting it
again by hand. The `factory` on PATH is a stale temp copy that crashes, so sessions and agents spell out the
`artifacts\bin` path instead.

Kurt (2026-11-25): **improve self hosting of the local version of the factory**: a self-served install on his machine,
running as a Progressive Web App he can install, and a skill that stops the app, publishes, and starts it again.

## Decisions

Grilled 2026-11-25.

| Topic | Decision | Not chosen |
| --- | --- | --- |
| Host (Kurt) | **A Windows service** running a published copy of the factory, outside the repo, so a dev build never touches the running files. It runs after a reboot, before sign-in. | A logon Scheduled Task; a global dotnet tool from a local feed; a published folder started by hand |
| Service account (Kurt) | **Kurt's own account.** The password is entered once at install and stored by Windows. The claude subscription sign-in, the GitHub App key in Credential Manager (spec 14's secret store is per-user), git config and the az login all keep working. | LocalSystem plus a second `factory init` (fragile; the claude sign-in may not work headless) |
| Port (Kurt) | **Fixed, chosen at install: `--port`, default 41317.** A PWA install is tied to its origin, so the port must not change between starts. Not 4317, which dev runs and the AppHost keep, and not a common one such as 8080, so it does not clash with other apps on localhost. | 4317; a random free port per start |
| PATH (Kurt) | **The installed copy is the `factory` command.** Install puts its folder on the user PATH and removes PATH entries for other `factory.exe` copies (the stale temp one). Sessions and agents then run the build the board runs. | Leaving PATH alone and keeping the `artifacts\bin` spelling |
| PWA (Kurt) | **An installable app window, notifications, and a badge.** A web manifest, icons and a minimal service worker so Edge or Chrome offers Install; an OS notification when a job reaches Ready for review, goes Blocked, or a canary fails; the taskbar badge counts jobs waiting on Kurt (Ready for review + Blocked). | An offline shell |
| PWA scope (Kurt) | **The local board only.** The manifest ships in the SPA, so the cloud board could be installed later, but nothing here proves it behind Easy Auth. | Proving both boards |
| Busy guard (Kurt) | **Stop is refused while the factory is busy**, naming what holds it (`host busy: J-045 is building`), as spec 24's Sleep is: a job in a building stage, a canary running, or an idea turn in flight. Nothing is killed mid-run. | Draining (waiting for the current run to finish); stopping anyway |
| Publish checks (Kurt) | **Release build of `src/factory`, then the dashboard's `npm test` and `npm run build`.** A red step stops the skill before the service is touched. Not the full TestGates. | Full TestGates; versioned folders with rollback |
| Publish source (Kurt) | **Whatever branch the checkout is on, dirty or not**, so a session can republish after each small tweak and see it on the board. | Only from a clean `main` |
| The skill (Kurt) | **A Claude skill that runs stop, publish, start**, usable by Claude during minor tweaks without handing Kurt commands. | Docs only |

Assumed while writing (not grilled; change them here if wrong):

- **Commands:** `factory host install|uninstall|status|stop|start|publish`; the skill is a thin wrapper over
  `stop`, `publish` and `start`, and the dashboard needs no new endpoint.
- **Rights:** `install` and `uninstall` need an elevated prompt once. `install` sets the service's security descriptor
  so Kurt's user can start and stop it without elevation, so the skill never needs admin rights. A `.claude/settings.json`
  allow rule for `factory host *` keeps the skill from being blocked the way `Stop-Process` was.
- **Where:** the published copy is `%LOCALAPPDATA%\ai-factory\host\app`, with its settings (port, the checkout it
  was published from, `FACTORY_HOME`, `FACTORY_ENV_FILE`, `FACTORY_SCRIPTS`) in `%LOCALAPPDATA%\ai-factory\host\host.json`.
  The state stays where it is today (the checkout's `.factory-runs`, or `FACTORY_HOME`), so the board keeps its jobs.
- **Notifications and badge** work while the app window is open (the SPA already polls the board). No push server, and
  no notification while the window is closed.

Settled while building (2026-11-25; the contract's "Host" is the record):

- **The published copy is a tool install.** `publish` runs `dotnet pack` and unpacks the package's `tools/<tfm>/any/`
  into `app`, plus the release `factory.exe`, so `app` is its own factory root (plugin, templates, dashboard) and a
  branch switch in the checkout cannot change what the running board uses. That replaces "`FACTORY_SCRIPTS` and the
  dashboard folder come from `host.json`": `host.json` carries only `FACTORY_HOME`, `FACTORY_ENV_FILE` and
  `FACTORY_TEMPLATES`, which a CLI or server running from `app` sets when unset. The 8 tests that fail when built
  outside the repo are not touched: nothing is built outside it.
- **`install` and `publish` run from the checkout's build** (`dotnet run --project src/factory/Factory.Cli -- host
  publish`): the installed `factory` cannot replace the folder it runs from. So the allow rule the skill needs is for
  that command as well as `factory host *`.
- **`start` waits on `GET /`** (the page), not `/api/board`, which the server does not have.
- **The service runs `dotnet <app>\Factory.Server.dll --port <n>`** directly (no `factory serve` parent); the server
  calls `UseWindowsService`, a no-op outside the service control manager.
- **A canary failure notifies only from `running`**: `canary.json` can be read after the board's baseline, and a
  failure that was already there is no news.

## Scope

Contract first (`docs/FACTORY-CONTRACT.md`, "Installs", "factory commands", "Dashboard"):

- **`factory host install [--port <n>]`**: publishes (as `publish` below), registers the `ai-factory` service to run
  the published `factory serve --port <n> --state-dir <home> --env-file <env>` as Kurt's account (asks for the
  password), grants his user start and stop, sets the user PATH, writes `host.json`, starts it, and prints the URL.
  Refused on a non-Windows machine (macOS is out of scope; Linux is a follow-up).
- **`factory host status`**: `running on http://localhost:<port>`, `stopped`, or `not installed`, plus the branch and
  commit it was published from.
- **`factory host stop`**: the busy guard, then stops the service and waits until it has released `serve.lock`.
- **`factory host publish`**: refused while the service runs. Release build and `dotnet publish` of the CLI and the
  server into the install folder, the dashboard's `npm test` and `npm run build`, then copies `factory/dashboard`; any
  red step leaves the previous copy in place. Records the branch and commit in `host.json`.
- **`factory host start`**: starts the service and waits until `GET /api/board` answers 200.
- **`factory host uninstall`**: stops and removes the service, removes the PATH entry; leaves state alone.
- **The server outside a checkout:** the published server must find `factory/scripts` and the dashboard without
  walking up from its binaries (today 8 unit tests fail when built outside the repo for exactly that reason);
  `FACTORY_SCRIPTS` and the dashboard folder come from `host.json`.
- **PWA:** `manifest.webmanifest` (name "AI Factory", `display: standalone`, icons), a service worker that only makes
  the app installable (no offline caching of `/api` or `/state`), `Notification` permission asked from a header
  control (never on load), and `navigator.setAppBadge` with the waiting count.
- **The skill:** `.claude/skills/republish/SKILL.md` in this repo: run `factory host stop`; on a busy refusal, report
  what holds it and stop; else `publish`, then `start`, then report `factory host status`. It never kills a process.
- **Docs:** a new `docs/SELF-HOST.md` (install, the port, the app, the skill, uninstall), CLAUDE.md's Commands,
  and TERMINOLOGY ("Host").

## Tests

Seen red before green, per `docs/TESTING.md`:

- Unit: `host` behind an `IServiceControl` and `IPathEditor` (NSubstitute), no real service: `install` registers with
  the port and paths and sets PATH; `stop` refused for each busy case with the holder named, and waits for
  `serve.lock`; `publish` refused while running, leaves the old copy on a red step, records branch and commit; `status`
  for each state; `start` waits for 200; non-Windows refused.
- The server finds scripts and the dashboard from settings, not from its binaries' location.
- Vitest: the manifest link and service worker registration; the notification on each transition (Ready for review,
  Blocked, canary failed) and only once per transition; the badge count; the permission control.
- Playwright: the manifest is served and valid; the service worker registers on the local board.
- Live, on Kurt's machine: install on the chosen port; Install the app from Edge; reboot and see the board up before
  sign-in; make a one-line dashboard change on a branch, run the skill from a session, and see it in the app; approve a
  job and get the Ready for review notification and the badge.

## Done when

The local factory runs as a service on a fixed port from a copy outside the checkout; Edge installs it as an app that
notifies and badges when a job needs Kurt; `factory` on PATH is that copy; and a Claude session can republish the
branch it is working on with one skill, refused (and told why) while the factory is busy, with no admin prompt and no
process killed.

## Live proof

On Kurt's machine, 2026-11-30, with J-045 (`--bye`) on `kamabery/ai-factory-hello`:

- `host install` (elevated) on 41317. After a reboot the service's process started at 08:27:19, before sign-in at
  08:27:27.
- The app installed from Edge; Notify allowed. A one-line dashboard change (New idea's repo list A to Z) went out with
  the republish skill and showed in the app after a reload.
- J-045 reached Ready for review: one notification and a badge of 1. Dragged to Done (PR #6 merged, e5f8a53): the
  badge cleared, nothing new notified.

It found four bugs, each fixed test-first:

1. The app folder swap lost the app when Windows (likely Defender) denied the rename of `app.new`: `AppFolder` retries
   10 x 1 s, puts `app.old` back, and recovers a swap cut short.
2. The server ignored `FACTORY_ENV_FILE` (`Program.cs` took `--env-file` or its default), so the service read no
   `.env`: a stale local board instead of the Azure one, and no repos for New idea. The contract already said it wins.
3. The canary's sign-in smoke could not find Playwright from the published copy: `host.json` sets `NODE_PATH` to the
   checkout's `factory/tests/dashboard/node_modules`, at install and on every publish.
4. The agents' Git Bash resolved `factory` to the `factory/` folder beside `factory.exe` (exit 127; J-045 escalated
   with its code unverified): publish writes `app\bin\factory` and `factory.cmd`, and that is the agents' command dir.

## Follow-ups

- See the Blocked and the canary-failed notifications live (Vitest covers them; the live run did not confirm them).
  Blocked: seen live (J-045, 2026-11-30). Canary: a failure in seconds was never read as `running`, so it did not
  notify; it now notifies for a newer run too (contract, "The installable app"). Still to see live.
- Linux (WSL) as a systemd user service; macOS stays out of scope.
- Notifications while the window is closed (Web Push from the server).
- Installing the cloud board as an app behind Easy Auth.
