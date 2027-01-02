# Factory contract

This file is what the factory's moving parts agree on: the dashboard, the server, the runner,
the orchestrator skill, the agents, `factory` and the hooks. When any of them disagrees with
this file, this file wins, and the disagreement is a bug in the other one. The data formats can
change, but only by editing this file first.

## Principle

Agents propose and execute; `factory` attests and constrains; a human owns intent and the
release. A human touches the factory at exactly two points: **approving a spec**, in an idea
session (or by **Approve** on a spec waiting on its idea's card in Ideas), and **accepting the work**
(Ready for review → Done). Everything between those two is automated.

No agent, skill or endpoint writes to `.factory-runs/board.json`. Every state change is a
`factory` call, and the CLI refuses the ones this contract does not allow.

## The flow

```
 idea session ───────────── human "yes" per spec ────┐
 grill → brief → spec-writer                         │
 (dashboard, or /factory:idea)                       │
        │ "not yet": the spec waits on its idea's    ↓
        └────→ card in Ideas ──human Approve──→ Approved ──runner──→ Building ──→ Ready for review ──human drag──→ Done
               (edit spec)             (FIFO queue)        build ←─┐     (flag if the       (merge)
                  │                         ↑              review  │     factory gave up;
                  └──discard                │              deploy ─┘     live preview,
                                            │              approve  app  Open preview, Merge)
                                            │              gate     fix       ├──discard
                                            │              blocked ──retry deploy / rework / discard
                                            └────────── rework <note> ────────┘
```

A **deployable** job (deploys on, not a bootstrap; see [Deploy](#deploy)) leaves Building for Ready
for review only with a live preview of its branch head that passed the smoke check. When the factory
cannot get it there, the job parks in Building as `blocked` instead (see [Blocked](#blocked)).

Done and discarded cards stay until a human clears them ([Purge](#purge), the Done column's **Clear**).

## Board columns and stages

| Column | Stages | Who moves cards out |
| --- | --- | --- |
| Ideas | `idea` records with status `waiting`, `drafting` or `failed` that are not list epics, and open dashboard [idea sessions](#idea-sessions-dashboard) but a repo session past its merge; jobs in `backlog`, listed on their idea's card (see below, and "Epics are off the board") | the idea session, or **Abandon**, on the card or in the idea's opened card; a `backlog` spec: human (**Approve**, or **Discard**) |
| Prototype | open dashboard [idea sessions](#idea-sessions-dashboard) whose phase is `prototype` (spec 30) | human (**Approve** in the session, or **Abandon**) |
| Building | `approved`, `build`, `review`, `deploy`, `sre`, `approve`, `gate`, `blocked` | an `approved` card: runner; orchestrator / script; a `blocked` card: human (retry deploy, rework, or discard) |
| Ready for review | `ready` | human (**Merge** or a drag to Done, rework, or discard) |
| Done | `done` | nobody (terminal) |
| (hidden) | `discarded` | nobody (terminal) |

In Building, the card shows its sub-stage, its round and the reviewer chips; a `blocked` card also
shows its flag and the **Retry deploy**, **Rework** and **Discard** buttons. Only Building and Done
accept drops, of a Ready for review card: Done merges it, Building opens it for a rework note. A card whose deploy runs the [canary](#canary)
(`deploy.status: canary`) has a **Canary** chip (`data-canary-bar`), the canary's phase with `N of ~M min`, and why it runs. A card blocked
`canary-failed` has the canary's **Log** beside its buttons. There is no Canary column (spec 41).

**No Approved column (spec 40, U8).** The `approved` stage stays, as the queue; its cards are at the top of Building in
queue order (one an older factory left in `canary` among them), each with an **Approved** chip (`data-approved`) and what it waits on (`data-wait`, below).

**A column that comes and goes (spec 39).** Ideas, Building, Ready for review and Done always show. Prototype shows while an open
idea session's phase is `prototype`.

**Widths (spec 37).** An empty column but Ideas is a narrow strip (`data-strip`) with its name and count, and still takes
drops; Done's keeps **Clear**, which also removes discarded jobs. The others share the window, none under 220 px; past that the board scrolls sideways.

**Every column explains itself (spec 39).** An info button (`data-info`) beside its name opens a short text on hover, on
focus and on a click or tap, and Escape closes it. The texts are in `lib/board.ts`, where a column cannot be added without one.

**A card's main button (spec 40, U9 and U10).** A Ready for review card has **Open preview** (`data-launch`), the main one,
and **Merge** (`data-merge`, the same `merge` as the drag). Without a preview to open, **Open PR** (`data-open-pr`) is there
instead. Above them the card says whose move it is (`data-your-move`). A blocked card shows its flag's detail. A session in Prototype has **Open prototype** once there is one and no turn is changing it, and beside it **Approve
prototype** (`data-approve-prototype`, as in the window) while `submit_prototype` waits for the human. When every review passed, the review chips are one,
`all N reviews passed` (`data-reviews`); otherwise each role has its own. The [deep review](#the-deep-review-spec-44) counts among them when it passed;
until what it asked for is fixed the card says `deep:CHANGES`, and `deep review did not finish`, with why, when it did not (`data-deep`).

**No Backlog column (spec 22).** The `backlog` stage stays, as where an unapproved spec lives, but the board
has no column for it. A spec in `backlog` is listed on its idea's card in Ideas (on the session card while its
idea is in an open session), one row per spec (`data-spec="J-NNN"`) with **Approve** (`approve`) and **Edit** (the job's opened card, which edits `spec.md` as the Backlog card did). A spec whose idea
is not shown in Ideas (a `new-job`, an idea record that is gone, or one that is `done`, `failed` or `abandoned`) gets
a card of its own in Ideas (`data-card="J-NNN"`), styled as a spec, with **Approve**, **Edit** and **Discard**. A
refused approval stays on its spec's row (`data-refused`) until the next try succeeds, as well as in the large sticky
toast. Approving moves the spec to Building as `approved`, and the runner takes it on.

**Epics are off the board (spec 32).** A list epic (see [Ideas](#ideas), "Epics") has no card in Ideas: a `drafting`
repo or epic idea is shown only on the [Epics page](#the-epics-page-spec-32). A repo session stays in Ideas while it is
work in flight (its phase short of `merged`) and leaves when the bootstrap merges. A feature session or feature idea
started from a list epic (`from` set) stays in Ideas, its title prefixed with its epic's name (`flagboard · Toggle a
flag`): the repo's name for a repo idea, the idea's text for an epic idea. A spec epic (an idea with 2+ specs) keeps
its card in Ideas while it is in flight, and the Epics page lists it too.

**The move is shown (spec 40).** When a list epic leaves the board for the Epics page (a new repo's last setup step, the
merge of its scaffold or the approval of its prototype; or a brief confirmed as an epic), the dashboard goes to the Epics
page and a toast that stays names the epic and what to do there. Only from the board, and not while another card's window
is open: then the toast alone says it. Epics already there when the page loads are not announced.

An `approved` card says what it is waiting on (`data-wait`), using the rules `next` applies. The first rule that matches wins:
0. `waiting: evaluating J-NNN` while an [evaluation](#the-factorys-evaluation-spec-36) runs and it, with the jobs in
   Building, fills every slot.
1. `waiting: J-NNN is building` while as many jobs are in Building as `FACTORY_MAX_JOBS` allows (1 unless set); with more
   than one it names them all, `waiting: J-NNN, J-NNN are building`.
2. `after J-NNN` when an older approved job is ahead of it.
3. `next` otherwise.

The dashboard works this out from `board.json`. No approved job waits for a canary (spec 41).

## Targets

Every idea names a **target**: a GitHub repository, written `owner/name`
(`^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$`). The human types it next to the idea; nothing defaults it. The
factory itself (this repo's `factory/`, `.claude/`, `.factory-runs/` and dashboard) never moves; only
the code it builds goes to the target. Local paths are not targets.

**GitHub access.** `factory` signs in to GitHub as the factory's **GitHub App** (see
[Secrets, init and doctor](#secrets-init-and-doctor)): every call uses an installation token for the target's owner,
except creating a new repo, which uses the App's user token (it acts as the human, within the App's permissions).
The App is the only GitHub credential: spec 15 removed the GitHub PAT fallback, and `GITHUB_TOKEN` is not read. With
no App set up (no `GITHUB_APP_ID`), every GitHub call fails with `no GitHub App is set up; run factory init`. A token is held in a local variable and
never set in the process environment, written to a remote URL or `.git/config`, or logged: git gets
it per command as `-c http.extraHeader=...`. `GITHUB_OWNER` (in `.env`) is the owner the dashboard suggests.
`GITHUB_API_URL` (default `https://api.github.com`) and `FACTORY_GIT_BASE` (the clone URL prefix,
default `https://github.com`, giving `<base>/<owner>/<name>.git`) in the same file point tests and
the simulator at a stub.

- An existing repo with a `main` branch: jobs branch from its `main` and land in it by pull request.
  The idea goes straight to the spec-writer in the same session.
- A **new** target (the repo does not exist, or exists with no `main`) needs **scaffold options**,
  chosen by the human in the idea form. `new-idea` then creates a **bootstrap job** instead of
  starting the spec-writer: its spec, generated from `factory/templates/bootstrap.md`, scaffolds
  the project from the `template-projects` templates: the builder runs `/aspire-starter:boot-strap-app`
  with every answer supplied (no interview, no pack install, no graphify phase), so the add-ons go
  through the `aspire-addon` CLI and the gate adds `dotnet build .aspire/apphost.cs` and
  `aspire-addon infra check`, and `factory check events` when the options turn events on. Its acceptance criteria require a clean tree after every Gate command, with any file a
  command regenerates committed (J-049: `npm run build` re-sorted the scaffold's `routeTree.gen.ts`, and `merge`
  refuses a dirty work dir). The idea waits (`waiting`) until that job is
  merged; the merge releases it (`drafting`), and the human resumes it with `/factory:idea I-NNN`,
  so the spec-writer specs features against real code. Since spec 22 a new target is a **New repo** idea
  (see [Ideas](#ideas)): the merge releases it to start its features one by one, from its `docs/PRODUCT.md`.
  The first `checkout` creates the repo on GitHub (**private**; under the token's user when the
  owner is that user, else in the named organization) if it is missing, and pushes `main` with an
  empty initial commit if it has none. The control plane does this, never an agent.
- Anything else (not `owner/name`, scaffold options for an existing repo, a new target without them,
  a GitHub error such as a bad token) is refused by `new-idea`. `approve` refuses a Repo that is not
  `owner/name`.

Scaffold options (`-Scaffold <json>` on `new-idea`, `idea.scaffold` on the board):

```json
{ "name": "todo", "resource": "Todo", "db": "sqlite", "ui": "react", "events": false }
```

| Key | Values |
| --- | --- |
| `name` | `^[a-z][a-z0-9]*$`; the templates' `-n` (gives `todo.slnx`, `src/todo.api`, `tests/todo.api.tests`) |
| `resource` | `^[A-Z][A-Za-z0-9]*$`; the templates' `--resource`; not `Flag`, which the templates' feature-flag API already uses (its `FlagsController`, spec 28): `scaffold resource 'Flag' is taken by the templates' feature-flag API (FlagsController); name the resource something else` |
| `db` | `sqlite`, `sqlserver`, `postgres`, `none` (no SQL database: the data lives in Table Storage, the templates' `--dbProvider none`) |
| `ui` | `react`, `blazor`, `blazor-maui`, `none` |
| `events` | `true` / `false`; the event store follows `db` (fisher, polecat, marten); refused with `db: none`, which has no event store. Adds the scaffold command [`factory scaffold-events`](#factory-commands) after `aspire-addon add events` (spec 29) |
| `auth` | optional, `true` / `false`: sign-in (`aspire-addon add auth`: Keycloak locally, Entra External ID in Azure); refused with `ui: none`. Adds the scaffold command [`factory scaffold-entra`](#factory-commands) after `aspire-addon add auth` (spec 28 step 5i, J-050), so the target commits the previews' External tenant |
| `hosting` | optional, `containerapps` (the default) / `appservice-free` (spec 28): the template's App Service F1 hosting, the API serving the UI. `appservice-free` is refused with `events: true` (the API alone is hosted) and with `db: sqlite` (its file share mounts into Container Apps), as the template's guards refuse them, and adds a last scaffold command, [`factory scaffold-hosting appservice-free`](#factory-commands) |

The template workspace is `$env:FACTORY_TEMPLATES`, else `<parent of this repo>\template-projects` in a checkout
install and `<profile>/template-projects` in a tool install (see [Installs](#installs-a-checkout-or-the-dotnet-tool)).
Agents may read it and never edit it. It is also a plugin (`aspire-starter`, its own
`.claude-plugin/plugin.json`), loaded into every headless pass; see [Runner](#runner).

**Work directories.** Code changes and testing happen in a local temp clone per job,
`<work>\jobs\<id>`, where `<work>` is `$env:FACTORY_WORK`, else `<system temp>\ai-factory`.
`checkout` clones the target there and checks out `factory/<id>`. The clone is deleted when the job
moves to `done` or `discarded`. It survives a rework, and if it is gone `checkout` clones again from
the pushed branch. One job builds at a time across all targets. Idea sessions read a shallow clone of
an existing target (`clone-target`) in `<work>\sessions\<S>` (dashboard) or
`<work>\cli\<owner>-<name>` (`factory idea`), deleted when the session closes. A session with a
[base](#stacked-jobs) reads `factory/<base>` instead of `main`.

The spec carries the target and the gate, and the human can edit both while it waits in `backlog` (**Edit** on its row in Ideas):

```
## Target
- Repo: kamabery/todo-app

## Gate
- build: `dotnet build`
- test: `dotnet test`
```

Gate lines are ``- <name>: `<command>` ``, where `<name>` is lower-case letters, digits or `-`. The human approves
them along with the spec, and no agent can edit `jobs/<id>/spec.md` (a human can, with `edit-spec`, in `backlog` or `blocked`). The
spec-writer copies a suite's command from where the target documents it, flags included: the template's IaC tests
are `terraform -chdir=IaC test -var-file=envs/ephemeral.tfvars`, which `IaC/README.md` gives (J-053's spec dropped
the var-file, and two runs could never pass).

**The template pack (ISS-172).** A spec whose target has `packaging/AspireStarter.Templates.csproj` (the templates' repo) has the gate line
``- pack: `dotnet pack packaging/AspireStarter.Templates.csproj -c Release -o artifacts/nupkg` ``, whatever it changes. It runs
`templating/stage.ps1` and packs what that staged, so a change that breaks either fails its gate; it writes only to ignored folders
and leaves the installed pack alone. The script needs PowerShell 7 (`pwsh`) on the machine that runs the job, which the cloud factory's image
does not have. It does not scaffold an app: a wrong file that still stages and packs passes.

**A gate command is a program and its arguments, run with no shell** in the job's work directory, so a gate reads
and runs the same on every OS. The command is split at spaces; a `"..."` or `'...'` keeps its spaces in one argument
and its quotes are dropped (`--filter "Category=Unit"` is two arguments), with no escapes, so a Windows path's `\`
is kept. The program is found on `PATH` (on Windows with `PATHEXT`, so `npm` runs `npm.cmd`), and a program of
`factory` runs this CLI as the runner does (`dotnet <factory.dll>`), so a gate needs no `factory` on `PATH`. A program
that cannot start fails the command with exit 127 (`cannot start '<program>': <reason>`). What a spec once wrote in
a shell is written instead as:
- a check of a file the job writes: [`factory check file`](#factory-commands)
  (`factory check file docs/ADR-001.md --heading "^Decision$" --contains "Postgres"`);
- a check of the target's feature flags: [`factory check flags`](#factory-commands) (spec 28), with a `--flag <key>`
  for the spec's `- Flag:` line (`factory check flags --flag tags-page`);
- a check of the target's integration events: [`factory check events`](#factory-commands) (spec 29), with an
  `--event <type>` for each type on the spec's `- Events:` line (`factory check events --event todo.completed.v1`);
- a `cd`: the tool's own directory flag or path (`dotnet test src/api`, `npm --prefix src/ui run build`,
  `terraform -chdir=IaC validate`);
- a sequence or a condition (`npm ci` only when the lock file changed): one gate line per step, or a script the target
  commits, run by the interpreter it names (`node scripts/gate.mjs`, `bash scripts/gate.sh`).

**A shell line** is one this rule cannot run: it has `;`, `|`, `&`, `>`, `<`, `$`, `` ` ``, `(`, `)`, `{` or `}`
outside quotes, or an unterminated quote, or a `\"` or `\'` (an escape it does not have: the quote would close the
argument early, so J-042's `--contains "say \"hi\""` passed the wrong text; put the other quote around it,
`--contains 'say "hi"'`, and write a quoted Windows path without a trailing `\`), or its program is a PowerShell cmdlet (`Verb-Noun`, such as `Test-Path`) or
a shell builtin (`cd`, `exit`, `echo`, `set`, `export`, `if`, `test`, `true`, `false`). `approve` refuses a spec with
one, naming each and how to rewrite it (see [Job transitions](#job-transitions)). A spec approved before this rule
(roadmap spec 20) may still hold shell lines; `gate` and `gate-check` run those lines, and only those, with the shell
`FACTORY_GATE_SHELL` names (a program on `PATH` or a path), as `<shell> -NoProfile -Command <line>`, after quoting an
unquoted `-name=value` token with a dot in it (pwsh splits it at the dot: J-022's `-var-file=envs/ephemeral.tfvars`).
So an approved or building job finishes as it was approved, and a rework keeps its spec. With `FACTORY_GATE_SHELL`
unset, a shell line fails with exit 127 (`gate line '<name>' needs a shell: set FACTORY_GATE_SHELL to the PowerShell 7 it
was written for to finish this job, or discard it and approve a rewritten spec`). A shell that cannot start fails it with exit 127
(`cannot start the gate shell '<shell>': <reason>`).

**Docker (spec 38).** A gate line needs Docker when it is a `dotnet test` that covers a project named `*.apphost.tests` (the
template's, which starts the AppHost and its containers), or one that references Testcontainers. The factory reads that
from the repo: the line's project, folder or solution, and what the solution lists; a `--filter` that leaves
`Category=AppHost` out leaves the AppHost tests out. `gate`, `gate-check` and `merge` ask Docker before they run any
command, and while it is off refuse at once, running nothing: `Docker is not running, and gate line '<name>' needs it
(<project> starts containers); start Docker, then try again`. `gate` then lands the job in `ready` flagged `escalated`, and
`merge` leaves it there flagged `merge-blocked`.

The spec's `## Scope` `- In:` line is followed by one sub-bullet per path the builder may touch,
each starting with a backticked glob, repo-relative, with `/` separators, then optional prose. A sub-bullet may
name several globs: its leading backticked spans joined only by commas, once anything in parentheses is set aside
(`` `CLAUDE.md`, `README.md` `` gives both). A span inside parentheses, or after other words, is prose. Cloud J-003
(2026-11-20) was flagged `out-of-scope` for the second path on such a line, and cloud J-005 (2026-11-21) for
`` `a/vite.config.ts` and `a/vitest.config.ts` ``, whose second path came after "and". So a path written as prose is
refused before anything is built: a sub-bullet with a backticked span outside its leading run and outside
parentheses, when the span looks like a path (it has a `/`, a `*`, or ends in a `.<extension>`), is an **ambiguous
scope line**. `submit_specs` and `revise_spec` answer it as a tool error, and `approve` refuses it, with
`` <spec>'s Scope line names `<span>` after other words, so the scope check would miss it: give it its own
sub-bullet, or comma-join it at the start of the line `` for each (`approve` prefixes `approve refused: `). A
span that is not a path (`` `BookSeeder` ``, `` `test` ``) stays prose:

```
## Scope
- In:
  - `.aspire/apphost.cs` (Keycloak resource, `Auth__*` on api)
  - `.aspire/keycloak/**`
  - `IaC/auth.*.tf`
  - `src/ui/react/package-lock.json` (generated)
  - `src/ui/react/vite.config.ts` (the `test` block), `src/ui/react/vitest.config.ts` (if used)
- Out: any change to the API's controllers
```

`*` matches within one path segment and `**` across segments. These globs are what the
[scope check](#build-checks) compares the diff with, so the spec-writer lists generated outputs
(lockfiles, `contracts/api.openapi.json`, `routeTree.gen.ts`) where the change will regenerate them.
A spec with no backticked sub-bullets under `- In:` (written before this rule) is not scope-checked,
and `set-stage review` appends a `note` event saying so.

A dependency install is its own gate line, before the line that needs it, and uses the lock file as it is
(`npm ci`, never `npm install`, which can rewrite `package-lock.json` and leave the tree dirty for `merge`). It
reinstalls on every gate run; `gate-check` caches it per head like any other line:

```
- ui-deps: `npm --prefix src/ui/react ci --no-audit --no-fund`
- ui: `npm --prefix src/ui/react run build`
```

## Run mode and providers

The factory runs in one of two **modes**, and the mode alone decides the **provider**, the endpoint
every `claude` pass and every dashboard idea turn talks to. Nothing chooses a provider per job.

| `FACTORY_MODE` | Provider | Credentials |
| --- | --- | --- |
| `local` (the default) | `subscription`: the `claude` CLI's own login | the human's claude.ai login, for jobs and idea turns alike; no key |
| `cloud` | `foundry`: Claude on Microsoft Foundry, resource `FACTORY_FOUNDRY_RESOURCE` | Microsoft Entra ID only (the Azure credential chain: `az login` on a machine, a managed identity when deployed); no key anywhere |

- `FACTORY_MODE` is read from the process environment first, then `.env`, and is `local` when
  neither sets it, so every launch on a workstation is local. A deployed factory sets
  `FACTORY_MODE=cloud` in its environment. Any other value is refused by every script that reads it.
- A job's builder, reviewers and approver are subagents of its one `claude` pass, so they share the
  provider. For that child the runner also sets `CLAUDE_CODE_DISABLE_BACKGROUND_TASKS=1`, whatever the mode, so
  every subagent runs in the foreground and the pass ends only when they have. (Cloud J-003, 2026-11-20: the
  headless CLI backgrounded the builder, the orchestrator ended its turn, the builder was stopped mid-build, and
  the pass ended as a success with nothing committed.) The runner resolves it when it takes a job; a `provider` field left on a job by an older
  factory is ignored.
- **local.** For the `claude` child the runner (and an idea turn) sets empty `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`,
  `ANTHROPIC_BASE_URL`, `CLAUDE_CODE_USE_FOUNDRY`, `ANTHROPIC_FOUNDRY_RESOURCE`,
  `ANTHROPIC_FOUNDRY_BASE_URL`, `ANTHROPIC_FOUNDRY_API_KEY` and `ANTHROPIC_FOUNDRY_AUTH_TOKEN`, and
  restores them afterwards. Any of them inherited from the human's environment (a Windows user
  variable, say) would take precedence over the CLI's login and bill something other than the
  subscription.
- **cloud.** The runner sets, for the `claude` child only, `CLAUDE_CODE_USE_FOUNDRY=1`,
  `ANTHROPIC_FOUNDRY_RESOURCE=<FACTORY_FOUNDRY_RESOURCE>`, and `ANTHROPIC_DEFAULT_OPUS_MODEL`,
  `ANTHROPIC_DEFAULT_SONNET_MODEL` and `ANTHROPIC_DEFAULT_HAIKU_MODEL` (the deployment names: the
  environment or `.env` value, else `claude-opus-5-5`, `claude-sonnet-5-5` and `claude-haiku-5-5`).
  It sets empty `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_BASE_URL`,
  `ANTHROPIC_FOUNDRY_BASE_URL`, `ANTHROPIC_FOUNDRY_API_KEY` and `ANTHROPIC_FOUNDRY_AUTH_TOKEN`, so
  `claude` authenticates through Entra ID and nothing else. **Cloud mode never runs on a
  subscription**: there is no setting that makes it, and a claude.ai login present on the machine is
  not used, because `CLAUDE_CODE_USE_FOUNDRY` takes precedence over it.
- With no `FACTORY_FOUNDRY_RESOURCE`, a cloud job escalates (`provider: no FACTORY_FOUNDRY_RESOURCE`)
  without running `claude`, and an idea turn fails with the same message.
- The identity needs **Foundry User** (formerly Azure AI User) on the Foundry account, and nothing
  wider. The account, its deployments and the role are `factory/infra/llm` ([FOUNDRY.md](FOUNDRY.md)).
- `costUsd` is `claude`'s own estimate from list prices whatever the provider; the `cost` event
  carries the resolved `provider` (`subscription` or `foundry`), so a Foundry bill can be reconciled
  against it.
- Idea turns follow the same rule, through the same child environment: each turn is a `claude -p`
  pass; see [Idea sessions](#idea-sessions-dashboard). Nothing in the factory reads an
  `ANTHROPIC_API_KEY`.

## Secrets, init and doctor

The product is **AI factory**. `factory init` sets a machine up from nothing, and `factory doctor` says what is wrong
with one; neither needs a hand edit of `.env`.

**Secrets** live in the operating system's secret store, never in `.env` (which keeps the non-secret settings):
- Windows: Credential Manager, generic credentials named `<prefix>/<NAME>`.
- Linux: libsecret through `secret-tool`, attributes `service <prefix>` and `name <NAME>`.
- macOS is out of scope.
- A deployed factory ([Cloud mode](#cloud-mode-deployed)): Azure Key Vault, when `FACTORY_SECRET_VAULT` (the vault's
  URI) is set, which wins over the two above. A secret is named `<NAME>` with each `_` as `-` (`GITHUB-APP-ID`); the
  prefix is not used, since a vault holds one factory's secrets. Calls carry an Entra token for
  `https://vault.azure.net`, from the same chain as the storage token ([State backends](#state-backends), Auth).

`<prefix>` is `ai-factory`, or `FACTORY_SECRET_PREFIX`. Tests and the simulator set `FACTORY_SECRET_DIR` instead: a
folder holding one file per secret, which nothing real uses. The secrets are `GITHUB_APP_ID`, `GITHUB_APP_SLUG`,
`GITHUB_APP_CLIENT_ID`, `GITHUB_APP_CLIENT_SECRET`, `GITHUB_APP_PRIVATE_KEY`, `GITHUB_USER_TOKEN`,
`GITHUB_USER_REFRESH_TOKEN` and `GITHUB_USER_TOKEN_EXPIRES`. Each is read from the process environment, else the store, else `.env`; a secret still in `.env`
works, and `doctor` warns about it.

**The GitHub App** is defined by `factory/github-app.json`: no webhook, private, and repository permissions
Administration, Contents, Pull requests, Workflows, Actions, Environments, Secrets and Variables, all read and write
(Metadata read). Its tokens:
- **Installation token**, for every GitHub call but one: a JWT (RS256 with `GITHUB_APP_PRIVATE_KEY`, issued 60 s in
  the past, 9 minutes long, issuer `GITHUB_APP_ID`) finds the installation for the call's owner (`GET /app/installations`,
  by `account.login`; the target's owner, else `GITHUB_OWNER`), and `POST /app/installations/<id>/access_tokens` mints
  a one-hour token. It is cached in `<local dir>/github-token-<owner>.json` until five minutes before it expires.
- **User token**, for creating a repo only (`POST /user/repos`, or `/orgs/<owner>/repos`), which an installation of
  a user account cannot do. It acts as the human within the App's permissions. It lasts eight hours and is refreshed
  with `GITHUB_USER_REFRESH_TOKEN` (`POST <web>/login/oauth/access_token`, `grant_type=refresh_token`) when it is
  within five minutes of expiring. If GitHub still refuses to create the repo, `checkout` fails as any checkout does
  (the job escalates) with `GitHub refused to create <owner/name> (<message>); create it, empty, then approve the
  job again`.
- With no `GITHUB_APP_ID` there is no token, and a call fails with `no GitHub App is set up; run factory init`. There
  is no GitHub PAT fallback (removed in spec 15): a `GITHUB_TOKEN` left in `.env` or the store is ignored.

A `github-permission` flag ([Deploy](#deploy)) names the App permission to add (in the App's settings, then accepted
on the installation).

**`factory doctor`** prints one line per check, `ok`, `warn` or `fail`, then `<check>: <detail>`. A `warn` or `fail`
line is followed by `  fix: <what to do>`. It exits 1 if any check failed, else 0. The checks:

| Check | Passes when |
| --- | --- |
| `tools` | `git`, `dotnet` and `claude` run; `az` too in cloud mode, and `az` and `terraform` while deploys are on; and `git config user.name` and `user.email` are set, since the builder commits (fix: `git config --global user.name "<name>"; git config --global user.email <email>`) |
| `secret-store` | a probe secret can be written, read back and deleted |
| `env-secrets` | `.env` holds none of the secrets above (`warn` otherwise; fix: `factory init --move-env-secrets`) |
| `github` | with an App: a JWT reads `GET /app`; an installation exists for `GITHUB_OWNER` on all repositories, with every permission `github-app.json` asks for; it mints a token; the user token reads `GET /user`. With no `GITHUB_APP_ID`: `fail`, `no GitHub App is set up` (fix: `factory init`) |
| `llm` | local: `claude auth status`, run with the local child environment, is logged in with a claude.ai subscription; cloud: `az` is signed in and a one-token request to each pinned deployment succeeds |
| `previews` | only while deploys are on: `.env` has every [`previews-env`](#deploy) setting. `fail` names what is missing (fix: `terraform apply in factory/infra/previews, then factory previews-env (docs/DEPLOY.md)`) |
| `templates` | the template workspace holds `.claude-plugin/plugin.json` (`warn` otherwise; fix: `factory init` in a tool install, else clone `FACTORY_TEMPLATES_REPO` to the template workspace) |

**`factory init [--org <org>] [--foundry <resource>] [--move-env-secrets] [--no-open]`** is idempotent: each step is
skipped when it is already done, so a stopped init is run again.
1. **Tools.** If `git`, `dotnet` or `claude` (or `az`, with `--foundry`) is missing, it prints this OS's install
   command for each and exits 1.
2. **GitHub App** (skipped when `doctor`'s `github` check would pass). It serves `http://127.0.0.1:<free port>/` and
   opens the browser there (`FACTORY_BROWSER_CMD` overrides the opener). The page posts the manifest to
   `<web>/settings/apps/new` (`<web>/organizations/<org>/settings/apps/new` with `--org`) with a random `state`.
   - When the human creates the App, GitHub redirects to `/callback?code=&state=`. A wrong `state` is refused.
     `POST <api>/app-manifests/<code>/conversions` returns the App's id, slug, client id and secret and private
     key, which go to the store.
   - It then opens `<web>/apps/<slug>/installations/new` and waits, up to 10 minutes, polling `GET /app/installations`
     every 2 s, until the human installs it on the owner. An installation on selected repositories only is refused
     (a new repo would not be on its list).
   - Last, it signs the human in to the App (`<web>/login/oauth/authorize`, the code exchanged at
     `<web>/login/oauth/access_token`) for the user token.
   - `<web>` is `GITHUB_WEB_URL`, else `https://github.com`; `<api>` is `GITHUB_API_URL`. The tests point both at
     Factory.TestHost's GitHub stub.
3. **LLM.**
   - Local: if `claude auth status` (as above) is not logged in to a subscription, it says to run `claude` and
     `/login`, then exits 1.
   - `--foundry <resource>`: the resource must exist (`az`). It assigns **Foundry User** on it to the signed-in user
     (`az role assignment create`) and writes `FACTORY_MODE=cloud` and `FACTORY_FOUNDRY_RESOURCE` to `.env`.
     Provisioning a resource stays the Terraform in [FOUNDRY.md](FOUNDRY.md).
4. **Template workspace.** In a tool install, when `<profile>/template-projects` is missing, it clones
   `<FACTORY_GIT_BASE>/<FACTORY_TEMPLATES_REPO>.git` there (default `kamabery/template-projects`) with `git`, signed in as
   the GitHub App's installation on the repo's owner when it has one (so a private templates repo or fork clones), else
   anonymously, never with a credential helper; one that exists is left as it is. A checkout install, or a set
   `FACTORY_TEMPLATES`, skips this step.
5. **Settings.** It writes `GITHUB_OWNER` (the App's installation account) to `.env`, creating `.env` from
   `.env.example` if it is missing. With `--move-env-secrets` it copies each secret found in `.env` into the store and
   comments the line out (`# NAME moved to the secret store`).
6. **Check and open.** It runs `doctor`, prints it, and exits 1 if it failed. Otherwise it starts `factory serve
   --state-dir <FACTORY_HOME> --env-file <its .env>` detached, unless a server already holds `serve.lock`, and opens the
   dashboard unless `--no-open`. Both are passed because a server started without them falls back to the main
   checkout's `.env` and its state: a second profile's dashboard would run on the first one's board. The first target
   is typed in the dashboard's New idea, as ever.

## Ideas

An idea is worked out in an idea session. There are two doors, and they follow the same steps:
the dashboard's **New idea** panel, which talks to the Claude API (see
[Idea sessions](#idea-sessions-dashboard)), and the CLI fallback, an interactive Claude Code session
`/factory:idea [<target> | I-NNN]` (`factory idea` starts one with the plugin loaded).
An idea is not a job. The session:

1. Takes the target, and for a new target the scaffold options.
2. Grills the human (the plugin's `grill` skill) until nothing in the idea is assumed, and has them
   confirm the resulting **brief**, which follows `factory/templates/brief.md`.
3. Runs `new-idea` and writes the brief to `ideas/I-NNN/brief.md`. For a new target it approves the
   bootstrap job (in the dashboard, confirming the brief is that approval; the CLI session shows the bootstrap
   spec and approves it on the human's yes) and stops: the idea waits for the bootstrap merge.
4. Runs the spec-writer, which turns the brief into 1..N specs (N ≤ 5), each small and buildable on
   its own. It shows each spec; the human approves it, asks for changes (made to `spec-<k>.md`
   before it reaches the board), defers it, or rejects it.
5. For each approved spec: `add-spec`, then `approve` (it lands in Approved and the session starts
   the runner). A deferred spec gets `add-spec` only and waits in `backlog`, on the idea's card. A
   rejected spec never reaches the board. Then `idea-done`, or `idea-done -Failed` if every spec was
   rejected; an idea with a deferred spec stays open until its last one is decided (see `idea-done`).

`drafting` means "open for a session". `/factory:idea I-NNN` resumes a `drafting` idea from its
`brief.md`, after a bootstrap merge or an interrupted session.

**A new app decides its Home (spec 23).** booklist (cloud J-003) and pantry (cloud J-005) shipped the
template's starter Home because nothing asked what `/` should be: the grill names the screens an idea
adds, and the spec-writer specs only the brief, so Home went under Scope: Out. So, when the idea
scaffolded its target (`idea.scaffold` is set; in a dashboard session, `session.json.scaffold`):
- The grill asks what the app opens on at `/`, and the brief records the answer under `## Home`. It is
  never left under *Not sure*: the scaffold's own Home (a `docs/DESIGN.md` §4.1 dashboard of the sample
  resource, in template-projects) is one of the options offered.
- The spec-writer gives the one spec that owns the front door a `## Home` section with one line,
  `- Home: <replace | redirect | keep>: <detail>`: **replace** (what `/` shows instead), **redirect**
  (the route `/` sends to, such as `/books`) or **keep** (the scaffold's dashboard, and why). That spec's
  Scope covers the files the decision touches. The other specs need no Home line, and nor does an existing
  repo's.
- `submit_specs` and `revise_spec` answer a new app's spec set with no Home decision as a tool error, so the
  model rewrites it: `this idea scaffolded a new app, so one spec must decide Home: add '## Home' with
  '- Home: replace|redirect|keep: <detail>', from the brief's Home`. A `- Home:` line whose value starts with
  none of the three words counts as no decision. In the CLI fallback the rule is the spec-writer's
  instructions alone; nothing refuses there.

**A feature on a flagged repo decides its flag (spec 28).** A repo whose root has a `flags.json` (a template-projects
scaffold since its feature-flags spec) ships features dark: merged behind a flag, then turned on per environment by a
human. So, when the session's clone (`session.json.checkout`) has a `flags.json` at its root:
- The grill asks, for the idea, "Ship this behind a flag?", and the brief records the answer under `## Flag`: a new
  key (lower-case letters, digits and `-`) or `none` and why.
- The spec-writer gives **every** spec a `## Flag` section with one line, `- Flag: <key>` or `- Flag: none`. With a
  key, the spec's `## Gate` has ``- flags: `factory check flags --flag <key>` `` (see [factory check flags](#factory-commands)),
  its Scope covers `flags.json`, and its acceptance criteria cover the feature both off and on. A repo with no
  `flags.json` has no `## Flag`.
- `submit_specs` and `revise_spec` answer a tool error, so the model rewrites the spec: `spec <k> has no flag decision:
  this repo has flags.json, so add '## Flag' with '- Flag: <key>' or '- Flag: none'`, or, for a key with no gate
  line, `spec <k> ships behind '<key>', so its ## Gate needs a 'factory check flags --flag <key>' line`. A `- Flag:`
  line outside `## Flag`, or whose value is neither `none` nor a key, counts as no decision. In the CLI fallback the
  rule is the idea skill's check and the spec-writer's instructions; nothing refuses there.
- The builder, given `- Flag: <key>`, adds the key to `flags.json` (`"default": false`), reads it through the
  template's flag client on the server and in the UI, and tests the feature off and on. The approver checks the
  line was honoured: `CHANGES` when the feature is reachable with the flag off. Factory jobs never write a flag's
  value in any environment (roadmap 28, F16).

**A feature on an events repo names its events (spec 29).** A repo with an `events/asyncapi.yaml` (a template-projects
scaffold with `events: true`) describes its integration events there, and its contracts are generated from it at build.
So, when the session's clone (`session.json.checkout`) has an `events/asyncapi.yaml`:
- The grill asks, for the idea, "Does this publish or consume integration events?", and the brief records the answer
  under `## Events`: each type (`<resource>.<past-tense>.v<n>`, such as `todo.completed.v1`) and its direction, or `none`.
- The spec-writer gives **every** spec an `## Events` section with one line, `- Events: none` or
  `- Events: publishes <type>[, <type>]; consumes <type>[, <type>]`, with either half left out when it is empty. With a
  type, the spec's `## Gate` has ``- events: `factory check events --event <type>` ``, one `--event` per type (see
  [factory check events](#factory-commands)), and its Scope covers `events/**`. A repo with no `events/asyncapi.yaml`
  has no `## Events`.
- `submit_specs` and `revise_spec` answer a tool error, so the model rewrites the spec: `spec <k> has no events decision:
  this repo has events/asyncapi.yaml, so add '## Events' with '- Events: publishes <type>; consumes <type>' or
  '- Events: none'`, or, for types the gate does not name, `spec <k> names <type>[, <type>], so its ## Gate needs a
  'factory check events --event <type>[ --event <type>]' line`, listing the missing ones. An `- Events:` line outside
  `## Events`, or that is neither form, counts as no decision. In the CLI fallback the rule is the idea skill's check and
  the spec-writer's instructions; nothing refuses there.
- The builder, given types, changes `events/asyncapi.yaml` and `events/schemas/` **before** the code, builds (which
  regenerates the contracts) and writes the publisher or handler against the generated types. A breaking change to an
  existing event is a new `.v<n+1>` message beside the old one, never an edit to it. The approver checks that the line
  matches the diff to `events/asyncapi.yaml`.

**A feature on a repo with sign-in decides who may read (ISS-75).** The templates' sign-in (`auth: true`) only asks that a writer is
signed in: reads are open to everyone, and any signed-in user can change any row, until a spec says otherwise. So, when the
session's clone has an `IaC/auth.entra-external.tf` (only the auth add-on adds it):
- The grill asks, for an idea that stores or shows users' data, "Who may read a user's rows: only that user, or everyone?",
  and for shared rows who may change them. The brief records it under "Who uses it, and what they do first".
- Every spec that adds or changes an endpoint over users' data says who may read and change it. When the brief is silent, or has
  it under *Not sure*, rows are private to their owner, and the spec's Risks says that this was assumed.
- For private rows, one acceptance criterion names an API test with two users: B cannot list, count, open or change A's row (404 by
  id), and signed out gets 401. For shared rows, one proves who may read and change them, and who may not.
- The spec also says who sees rows saved before they had an owner, and that a signed-out screen asks the user to sign in.
- A fix from the [Issues](#issues-spec-46) tab follows the same rule, and its proposal says who may read.
- The rule is the instructions of the grill, the spec-writer and the issue-fixer; nothing refuses a spec without it.

**A UI idea decides its prototype (spec 30).** A new app, or a new screen whose UI is complex, is designed before its
specs are written, with the `frontend-design` skill, and the human approves the design before anything is built.
- The grill decides, and the brief records it under `## Prototype` with one line, `- Prototype: yes - <why>` or
  `- Prototype: no - <why>`; a New repo's product document carries the same section. Yes for a New repo with a UI, a
  new screen or archetype, or a non-obvious flow; no for API-only work, a change to existing UI, or a standard
  list/detail. `submit_brief` and `submit_product` answer a document with no such line as a tool error, so the model
  rewrites it: `the brief needs '## Prototype' with '- Prototype: yes - <why>' or '- Prototype: no - <why>'` (`the
  product needs ...` for a product). A line outside `## Prototype`, or whose value starts with neither `yes` nor `no`,
  counts as no decision. The human confirms or overrules it with the brief. In the CLI fallback the rule is the idea
  skill's check; nothing refuses there, and the CLI fallback has no prototype session.
- With `yes`, the confirmed idea has a **prototype**: self-contained HTML, CSS and JS with fake data, in
  `ideas/<I>/prototype/` (`index.html` first), made in the idea's session (see [Idea sessions](#idea-sessions-dashboard))
  and shown in the dashboard. It sets the direction `docs/DESIGN.md` §9 (template-projects) allows: token values, type and
  composition inside the archetypes, never token names, shared components or the archetypes.
- `factory prototype-approve <I-NNN>` records the human's approval: `prototype: "approved"` and `prototypeApprovedAt`
  on the idea, and an `idea` event `prototype-approved`. It is refused (`prototype-approve refused: ...`) when the idea
  is not `waiting` or `drafting`, has no `ideas/<I>/prototype/index.html`, or is already approved.
- **The `- Design:` line.** The spec-writer gives a spec that builds UI a `## Design` section with one line:
  `- Design: prototype I-NNN` (build to that idea's approved prototype) or `- Design: new` (new UI with no prototype:
  the builder chooses a direction with `/aspire-starter:frontend-design`). A spec with no `## Design` follows the
  target's `docs/DESIGN.md` as it stands. When the idea has an approved prototype, or (a feature session) its `from`
  list epic does and no feature of that epic has merged a `- Design: prototype` spec yet, `submit_specs` and
  `revise_spec` answer a set with no `- Design: prototype <that idea>` line as a tool error: `this idea's prototype is
  approved, so the spec that builds its screens needs '## Design' with '- Design: prototype I-NNN'`. A `- Design:`
  line whose value is neither form counts as no decision and is refused the same way, as `spec <k> has a '- Design:'
  line that is neither 'prototype I-NNN' nor 'new'`.
- **A feature session knows its app's prototype (spec 38).** When the epic or repo idea it comes from has an approved prototype,
  its first message says so, by id, and that the grill does not ask about another: the brief says `- Prototype: no - built to
  I-NNN's approved prototype`, unless the human asks for a new one.
- `add-spec` copies the prototype a spec names (`ideas/I-NNN/prototype/**`) to `jobs/J-NNN/prototype/`, so the builder
  and the ui-reviewer read the approved files, not a later edit. It is refused when the named idea's prototype is not
  approved.
- The builder writes a `## Design` section in `build.md` for a spec with a `- Design:` line: the prototype it built to,
  or the direction it chose, and where it recorded that in the target's `docs/DESIGN.md` §9. The ui-reviewer returns
  `CHANGES` when that section is missing, or when the new screens leave the prototype (a screen or archetype missing,
  its token values not taken over); smaller visual differences are Notes (see [Agents](#agents)). Its second pass, on the live
  preview, is stricter (see [The SRE stage](#the-sre-stage)).

**A New repo idea (spec 22).** Scaffolding a repo and building a feature are two ideas. A **New repo** idea
(`kind: "repo"`) is grilled about the repo name, its scaffold options, the app's purpose and users, its Home and
the features to build, and ends in a confirmed **product document**, not a brief, following
`factory/templates/product.md`:

```
# Product: <app name>
## Purpose        what it is for, in a paragraph
## Users          who uses it
## Home
- Home: <replace | redirect | keep>: <detail>    (the same line spec 23's Home section takes)
## Features
### <feature 1>   1 to 10 features in build order, each a ### heading and a paragraph
```

A product with no such `- Home:` line, or with fewer than 1 or more than 10 `###` headings under `## Features`, is
refused (`product refused: ...`). The repo idea's one job is the bootstrap, and it writes no specs:
- `new-idea -Product <file>` (a new target only, with `-Scaffold`) copies the file to `ideas/I-NNN/product.md` and
  sets `kind: "repo"`. `checkout`, creating the bootstrap's branch, commits it as `docs/PRODUCT.md` (subject
  `docs: product`, author `factory`) before the builder starts, so the scaffold PR carries it; the bootstrap spec
  says to leave it unchanged. A rework's checkout of the pushed branch already has it.
- The bootstrap's merge releases the repo idea (`drafting`) as for any bootstrap. From then on its features are
  read from `docs/PRODUCT.md` on the target's `main` (`factory product I-NNN`), so edits made there count. The
  factory edits PRODUCT.md after its first commit only to carry a human's change to a feature ("Changing a feature").
- **A feature is started** by a feature idea that names it: `new-idea <text> -Target <repo> -From <I-NNN>
  -Feature <heading>` records `from` and `feature` on the new idea and `{ heading, idea }` in the repo idea's
  `features`, refused when `-From` is not a `drafting` repo idea on that target or the heading already has an idea.
  The **next** feature is the first in PRODUCT.md's order whose heading (case-insensitive, trimmed) has no idea.
  When none is left, or the human dismisses it, the repo idea goes `done` (`idea-done`).
- **Home** moves with it: spec 23's grill question is the New repo grill's, recorded in PRODUCT.md, and the Home
  rule for specs (the `- Home:` line, and `submit_specs` refusing a set without one) applies to a repo's **first**
  feature idea (no other feature of its repo idea has started), with PRODUCT.md's Home line as the answer. A second
  feature needs none.
- Repos scaffolded before 22 (their idea has no `kind`) keep the old flow, and their targets use New idea.

**Epics (spec 32).** An **epic** is work shipped, tested and judged as two or more parts, in an order. There are
two kinds, and both are read from the board; neither has state of its own:
- A **list epic** is an idea with a feature list: a New repo idea (`kind: "repo"`, its list `docs/PRODUCT.md`), or
  an **epic idea** (`kind: "epic"`, its list `docs/epics/<slug>.md`). Its features are started one by one with
  `-From`, as above.
- A **spec epic** is any idea with 2 or more specs (`jobs` of `kind: feature`). Its parts are its specs. A feature
  idea of a list epic that has 2+ specs is not an epic of its own: it is shown as that list epic's feature.

The human never chooses up front. **New idea on an existing repo** starts as a feature; when the grill finds two or
more separately shippable features, or more than 5 specs' worth, it proposes an epic in the brief's `## Shape`
section (`- Shape: feature`, or `- Shape: epic of <N>`) and the human confirms or overrules it there. A feature kept
as one still has the 5-spec limit. An idea past its brief is never promoted, and a feature session (`from` set) never
proposes one. The confirmed epic follows `factory/templates/epic.md`:

```
# Epic: <name>
<a paragraph: what the epic is for>
## Features
### <feature 1>   2 to 10 features in build order, each a ### heading and a paragraph
```

A document with no `# Epic:` line, or fewer than 2 or more than 10 `###` headings under `## Features`, or a heading
listed twice, is refused (`epic refused: ...`).
- `new-idea <name> -Target <repo> -Epic <file>` (an existing target only, not with `-Scaffold`, `-Base` or `-From`)
  copies the file to `ideas/I-NNN/epic.md`, sets `kind: "epic"`, `features: []` and `epic:
  "docs/epics/<slug>.md"` (`<slug>`: the name, lower case, each run of other characters than `a-z0-9` one `-`,
  trimmed of `-`), and leaves it `drafting` with no specs. It is refused when another idea on the board, not
  `done` or `abandoned`, has the same `epic` on that target.
- `-From` accepts a `drafting` epic idea as it does a repo idea. A feature of an epic idea never needs a Home line.
- `checkout`, creating the branch of a job whose idea's `from` is an epic idea, commits `ideas/<epic>/epic.md` as
  the epic's `epic` path (subject `docs: epic <name>`, author `factory`) before the builder starts, when the branch
  does not have that file yet: the first feature's PR carries it, and later ones find it on `main`. After
  that the factory edits it only as "Changing a feature" says.
- `factory product <I-NNN>` reads an epic idea's `epic` path on `main`, and while that path is not there (a 404:
  its first feature has not merged) the idea's `ideas/I-NNN/epic.md`. It prints the same shape, with `home: null`.

**Changing a feature (spec 32).** A human can change or delete a feature of a `drafting` list epic while nothing has
started it: `edit-feature <I-NNN> -Feature <heading> -File <path>` (the file is the feature's new `###` heading and its
text) or `-Delete`. A started feature is changed through its session or its specs.
- It is refused (`edit-feature refused: ...`) when the idea is not a `drafting` repo or epic idea, no feature has that
  heading, the feature has an idea, the file is not exactly one `###` heading and its text (a `##` heading ends the
  list), another feature has the new heading, or it would delete the only feature left (dismiss the epic instead).
  The server also refuses while an open session works on the feature.
- It writes nothing to the target. It appends `{ heading, was, newHeading, text }` to the epic idea's `edits` (`was`
  is the text it replaces; a deletion has neither `newHeading` nor `text`) and a `note` event.
- `factory product` applies the `edits`, in order, to the document it read. One applies only where a feature still has
  that heading **and** that `was` text, so one that has already merged does nothing, and a newer hand edit on GitHub wins.
- `checkout`, creating the branch of a job whose idea's `from` is a list epic, applies them to the epic's document there
  and commits what changed (`docs: product` or `docs: epic <name>`, author `factory`): the next feature's PR carries them.
  A change made when no later feature is built stays on the board and never reaches the target.
- When a deletion leaves no feature to start, the epic goes `done`, as when its last feature starts.

```
board.ideas[] = { "id": "I-001", "text": "...", "target": "kamabery/todo-app",
                  "scaffold": null, "base": null, "status": "waiting|drafting|done|failed|abandoned",
                  "closeWhenDecided": true,   // idea-done ran while specs waited in backlog (absent otherwise)
                  "kind": "repo" | "epic",    // a New repo idea, or an epic idea (spec 32) (absent: a feature idea)
                  "epic": "docs/epics/tags.md",                                    // epic idea: its list on the target
                  "features": [ { "heading": "Borrow a book", "idea": "I-004" } ],   // repo or epic idea: the features started
                  "edits": [ { "heading": "Lend a book", "was": "...", "newHeading": "Lend books", "text": "..." } ],  // repo or epic idea: "Changing a feature" (absent: none)
                  "from": "I-003", "feature": "Borrow a book",                     // feature idea started from a repo idea
                  "prototype": "approved", "prototypeApprovedAt": "...",           // spec 30 (absent: none approved)
                  "jobs": ["J-004", "J-005"], "createdAt": "..." }
```

- `factory product <I-NNN>` reads `docs/PRODUCT.md` from the repo idea's target's `main` (GitHub contents API) and
  prints `{ "features": [ { "k", "heading", "text", "idea" } ], "next": <k> | null, "home": "<line>" }`, with `k` from 1
  in document order and `idea` from the board; it refuses with the read error, `docs/PRODUCT.md on main has no
  feature to start` when it has none, or `I-NNN is not a repo or epic idea`. An epic idea's list is read as
  "Epics" says.

- `factory new-idea <text> -Target <path> [-Scaffold <json> [-Product <file>]] [-Base <J-NNN>] [-From <I-NNN> -Feature <heading>] [-Epic <file>]` validates the target and options
  (see [Targets](#targets)), allocates `I-NNN` and writes `ideas/I-NNN/idea.md` (the text, then a
  last line `Target: <path>`). For an existing repo it sets status `drafting`. For a new target it
  sets status `waiting`, creates the bootstrap job in `backlog` (`kind: "bootstrap"`, listed in the
  idea's `jobs`) and prints `I-NNN J-NNN`.
- The spec-writer reads `idea.md` and `brief.md` (the brief wins where they differ) and writes
  `ideas/I-NNN/spec-1.md .. spec-N.md`, following `factory/templates/spec.md`.
  It copies the idea's target into each spec's `## Target` verbatim and never chooses one.
- `factory add-spec <ideaId> <file>` allocates `J-NNN`, copies the file to `jobs/J-NNN/spec.md`,
  takes the title from the file's `# Spec:` heading, and creates the job in `backlog`. `add-spec`,
  `edit-spec` and `approve` set `job.target` from the spec's `Repo:` line.
  `-Base` (an existing target only) records the job the idea builds on as `base`; see
  [Stacked jobs](#stacked-jobs).
- `factory idea-done <ideaId> [-Failed -Reason <text>]` closes the idea. Ideas in `done`
  are no longer shown; ideas in `failed` stay in Ideas with the reason until a `purge`. **Not yet keeps the
  idea open (spec 22):** `idea-done` without `-Failed` on an idea with a job in `backlog` leaves it `drafting`,
  sets `closeWhenDecided: true` and prints `I-NNN stays open: J-NNN waits in backlog`. When `approve` or `discard`
  moves the last of its `backlog` jobs on, the idea goes `done` (`closeWhenDecided` cleared, an `idea` event
  `done`), as `idea-done` would have.
- `factory idea-abandon <ideaId>` sets an idea in `waiting`, `drafting` or `failed` to
  `abandoned`: the human is not doing it. It is hidden like `done`, its files stay until a
  `purge`, and jobs it already created are left where they are. It appends an `idea` event
  `abandoned`.

## Idea sessions (dashboard)

The dashboard's idea session runs the steps of [Ideas](#ideas) on the `claude` CLI, headless, as jobs
do; the [run mode](#run-mode-and-providers) picks the provider. A session is a conversation stored under
`sessions/<S-NNN>/`. It is not on the board, and **the model never changes board state**: every board
write in a session is a human click that the dashboard turns into one `factory` call.

**The provider.** Each turn's `claude` gets the run mode's child environment, exactly as a job's does:
**local** is the subscription (no key is read or needed), **cloud** is Foundry
(`CLAUDE_CODE_USE_FOUNDRY`, `FACTORY_FOUNDRY_RESOURCE` and the model pins), keyless through the Azure
credential chain. `FACTORY_IDEA_MODEL` in `.env` overrides the model (default `claude-opus-5-5`, which
in cloud mode is the Foundry deployment name). The dashboard checks only that the mode can run: cloud
mode needs `FACTORY_FOUNDRY_RESOURCE`; without it, the dashboard shows the `factory idea` hint instead of
**New idea**. `FACTORY_IDEA_CLAUDE_CMD` (a program and its leading arguments, see
[Implementations](#implementations)) replaces `claude` for tests.

**Turns.** Each assistant turn is a detached `factory idea-turn <S>` process, with the server's state
directory and `.env` as `FACTORY_HOME` and `FACTORY_ENV_FILE`. It holds `sessions/<S>/turn.lock` (exclusive create) for
the whole turn, and in `azure` the lease on `locks/turn-<S>`. While the lock is held, every session
write endpoint answers 409. It runs `claude -p --output-format stream-json --verbose
--include-partial-messages --model <model> --effort high --system-prompt-file <file> --tools ""
--strict-mcp-config --mcp-config <file> --allowedTools mcp__factory --setting-sources ""` with the
prompt on stdin (never on the command line, where a `claude.cmd` shim would hand the human's words to
`cmd.exe`), in the session's clone (`checkout`) when it has one, else the session folder. The first turn passes
`--session-id <uuid>` and records it as `claudeSession` in `session.json`; every later turn passes
`--resume <claudeSession>`. The prompt is the first message on the first turn; after that it is the
user content `chat.json` gained since the last assistant message: an answer to a pending UI tool reads
`The human answered <tool>: <answer>`, other text is sent as is, and with nothing new (a retry) it is
`Continue.`. The turn appends streamed text to `stream.jsonl`, which is truncated when a turn starts,
and each tool call as a `tool` line once it is whole. A long call (a prototype is one of tens of KB) is silent until
then, so the turn first appends `start`, and a `progress` line when Claude starts to think or to write a call and at each
further 1,000 characters of it; the window shows what it is doing, how much it has written and for how long. When `claude` exits, it appends the turn's messages to `chat.json`
in the Messages API's shape (tool names without their `mcp__factory__` prefix), adds the result's
`total_cost_usd` to `session.json`, and releases the lock. A result with `is_error`, or a `claude` that
exits without one, leaves the session in `error` with the reason. The system prompt is assembled at
turn time from `factory/plugin/prompts/idea-api.md`, the `grill` skill, the spec-writer agent,
`factory/templates/brief.md` and `spec.md`, and (spec 30) the factory plugin's `frontend-design` skill, preceded by a
"Task first" rule (no hero, no aesthetic risk that costs a click; template-projects `docs/DESIGN.md` §9 wins), which the
grill uses to judge a `- Prototype:` line and the prototype phase to design. The factory copy is canonical in an idea
session; from the build on, the template workspace's copy (`/aspire-starter:frontend-design`) is. The two `SKILL.md`
files are kept identical: both are refreshed from `anthropics/skills` when the `republish` skill runs (`skills-lock.json`
records the commit), and a unit test fails when they differ.

**Tools.** `factory idea-mcp <S>` is a stdio MCP server, named `factory`, that each turn's `claude`
starts; its tools are the only ones `claude` has. The turn's `--mcp-config` starts it on the turn's own state
directory and `.env` (`FACTORY_HOME`, `FACTORY_ENV_FILE` when the turn has one, and `FACTORY_SCRIPTS`), so it never
falls back to a checkout's `.env`. It writes `session.json` while the turn runs, and the turn re-reads it before its
own last write.

| Tool | Kind | Effect |
| --- | --- | --- |
| `read_file`, `list_dir`, `grep` | server, read-only | fenced to the session's clone of the target (`checkout`, when the target exists) and `factory/templates`; any other path is refused |
| `submit_specs { specs: [{ k, markdown }] }` (1..5) · `revise_spec { k, markdown }` | server | write `ideas/<I>/spec-<k>.md` and the session's `specs`; refused until the brief is confirmed (the session has an idea), for an ambiguous Scope line (see [Scope](#scope)), for a gate line `approve` would refuse ([Gate](#gate); J-069), for a `- Design:` line without `docs/DESIGN.md` under Scope: In (the build records its direction there; J-068), and for a new app's set with no Home decision (see [Ideas](#ideas)) |
| `write_prototype { files: [{ path, content }] }` (spec 30) | server | writes `ideas/<I>/prototype/<path>`, replacing what is there; refused unless the phase is `prototype`, for a path that is absolute, has `..` or is not `.html`, `.css`, `.js`, `.svg` or `.json`, for more than 20 files or 1 MiB in all, and for a file that loads anything over the network (an `http:`, `https:` or `//` URL in `src`, `href`, `url(` or `import`) |
| `submit_prototype { summary }` (spec 30) | UI | refused without `ideas/<I>/prototype/index.html`; the panel shows the prototype with **Approve** and **Change**, as a brief has Confirm and Correct |
| `ask_questions { questions }` (AskUserQuestion's shape) · `propose_scaffold { repo?, name, resource, db, ui, events }` (`repo`, a repo name, is required while the session has no target) · `submit_brief { markdown, epic? }` (`epic`, the epic document, only on an existing target and not in a feature session; with it the brief's Shape is `epic of <N>`; an epic [Ideas](#ideas) refuses is a tool error) · `submit_product { markdown }` (a repo session's in place of `submit_brief`; a product [Ideas](#ideas) refuses is a tool error, and `submit_brief` is one there) | UI | a valid call becomes `session.json.pending`, the model is told to end its turn, and any later tool call in the turn is refused; the human's answer is the next turn's prompt |

```
sessions/<S>/session.json = { "id": "S-001", "target": "owner/name" | null, "text": "...", "newTarget": false,
  "checkout": "<work>\\sessions\\S-001" | null,
  "claudeSession": "<uuid>" | null,
  "status": "running|idle|error|closed", "error": null, "model": "claude-opus-5-5", "costUsd": 0.12,
  "scaffold": null, "idea": "I-004", "bootstrap": null,
  "kind": "repo",                                     // a New repo session (absent: a feature session)
  "from": "I-003", "feature": "Borrow a book", "home": "- Home: redirect: /books",   // a session Implement opened; home only for a first feature
  "pending": { "id": "toolu_...", "name": "ask_questions", "input": { } } | null,
  "pendingResults": [ ],
  "specs": [ { "k": 1, "title": "...", "decision": null | "approved" | "backlog" | "rejected", "job": "J-007" } ],
  "specsStarted": "<ts>" | null,
  "notices": { "scaffold-ready": "<ts>", "specs-ready": "<ts>" },
  "createdAt": "..." }
stream.jsonl lines: { "type": "start", "ts" } · { "type": "progress", "doing": "thinking" | "<tool>", "chars" }
                  · { "type": "text", "text" } · { "type": "tool", "name", "summary" } · { "type": "end" } · { "type": "error", "message" }
human.jsonl lines: { "ts", "kind": "idea", "text", "target", "newTarget" }
                 · { "ts", "kind": "answer", "text", "asked": { "name", "input" } } · { "ts", "kind": "message", "text" }
```

`human.jsonl` is the human's own words in the session, verbatim and in order, so an idea can be
tried again as the factory improves. The server appends a line for the idea text, for every reply
that answers a pending UI tool (an `answer`, with that tool call as `asked`: the questions, the
scaffold proposal, or the brief being corrected) and for free text with nothing pending (a
`message`). Retries, clicks, scaffold form values and direct spec edits are not words and are not
recorded there. Nothing deletes a session directory, so `purge` keeps it.

`pendingResults` holds the results of server tools that ran in the same assistant message as a UI
tool. `claude` has already seen them; they are kept so `chat.json` records them with the human's answer
in one user message.

**Session flow.** The human picks a target from their GitHub repos (`list-repos`), optionally a
**base** (`main`, or an unmerged job on that target; see [Stacked jobs](#stacked-jobs)), and describes
the idea. `check-target` classifies the target, and the panel creates the session. Or the human picks
**Add new**: the session starts with no target (`target: null`, `newTarget: true`), and the model
grills first, then names the repo in `propose_scaffold`. Confirming that form runs `check-target`
on `<GITHUB_OWNER>/<repo>`, which must be `new`, and sets `target`; `scaffold` is stored without
`repo`. For an existing target, the server runs `clone-target` (with `-Base` when the session has
one, recorded as `base` in `session.json`) into `<work>\sessions\<S>` and records it as `checkout`; **Write specs** clones again (the bootstrap
has merged), and closing the session deletes the clone.

1. The model grills (`ask_questions`) and, for a new target, calls `propose_scaffold`. The human
   confirms or edits the form.
2. The model calls `submit_brief`. The panel shows it with **Confirm**. A message
   instead is a correction, sent back as the tool result.
3. Confirm runs `new-idea` (with `-Scaffold` for a new target, `-Base` for a session with a base)
   and writes `ideas/<I>/brief.md`.
   - **Existing target:** the turn continues to the specs.
   - **An epic (spec 32):** a brief submitted with `epic` writes it to `sessions/<S>/epic.md`, runs `new-idea <the
     epic's name> -Target <repo> -Epic <that file>`, writes `brief.md`, and closes the session: it writes no specs.
     The epic's features are started from its own page under [Epics](#the-epics-page-spec-32).
   - **New target:** confirming the brief is the bootstrap's approval: Confirm also runs
     `approve <bootstrap>` and starts the runner. If `approve` refuses, the bootstrap stays in `backlog`, on its idea's card,
     and the answer carries the refusal, as a refused spec approval does. The human still merges the
     scaffold: once the bootstrap is Ready for review, the session shows its PR and a **Merge** button,
     the usual move to `done` (a drag to Done works too). When the merge is recorded (the session's
     Merge, a drag, or `sync-prs` after a merge on GitHub) and the idea is `drafting`, the server
     starts the spec turn itself, as `write-specs` does. While the dashboard is closed, a merge on
     GitHub waits for the next PR sync, and the session says so.
   - **A prototype (spec 30):** when the confirmed brief, or a repo session's product, says `- Prototype: yes`, the
     turn continues to the prototype instead of the specs (a new target's bootstrap is approved and builds meanwhile).
     The model writes it with `write_prototype` and calls `submit_prototype`, the only thing that offers
     **Approve** and **Change**. **Change** sends the human's words back;
     **Approve** runs `prototype-approve <I>`, and the turn then continues to the specs (an existing target, or a new
     target's once its bootstrap merges, as above). A repo session writes no specs: Approve ends its prototype phase,
     and its features' specs cite the prototype (see [Ideas](#ideas), "A UI idea decides its prototype").
4. The model calls `submit_specs`. Each spec card offers **Approve** (`add-spec` + `approve`, then
   the runner starts), **Change** (ask the model, which calls `revise_spec`, or edit the markdown
   directly), **Not yet** (`add-spec`), or **Reject**. A **Not yet** spec waits in `backlog` and keeps the session open
   (spec 40, U1): it can still be changed in either way (`edit-spec`), approved or rejected (`discard`), in the window or
   on the card. Once every spec is approved or rejected, wherever that was decided, the server closes the session:
   `idea-done`, or `idea-done -Failed -Reason "every spec rejected in session"`. A closed session can be read, not
   written to.

**An idea with no conversation (spec 40, U3).** An idea from the CLI, or one whose session was closed early, offers
**Talk to Claude** in its window while it is `drafting`, has a brief and is not a repo or an epic. It opens a new session
that starts after the brief: the first message carries the confirmed brief and every spec of the idea still in `backlog`,
those specs are the session's own (decision `backlog`), and Claude changes them with `revise_spec`. With no spec yet, it
goes on to write them, or to the prototype when that waits for approval.

**New repo and its features (spec 22).** A session for a new target (**New repo** in the panel, which replaces
**+ Add new**, or a picked repo that `check-target` calls `new`) is a repo session, `kind: "repo"`. Its grill ends
in `submit_product`, and the panel shows the product with **Confirm** and **Correct** as it does a brief. Confirm
writes it to `sessions/<S>/product.md`, runs `new-idea -Scaffold <json> -Product <that file>`, and then runs
step 3's new-target branch (`approve <bootstrap>`, the runner, Merge). It writes no `brief.md` and the session
never writes specs: the sweep starts no spec turn for a repo session.

Once the repo idea is `drafting` (its bootstrap merged), its page under [Epics](#the-epics-page-spec-32) (the
repo card until spec 32) offers **Implement first feature**, later **Implement \<heading\>**, for `factory product`'s
`next`, and **Dismiss** (`idea-done`). An epic idea's page offers the same, from its creation. Implement opens a feature
session on the repo, as `POST /api/sessions` does for an existing target, with `from`, `feature` and, for the first
feature of a repo idea, `home` set, and its first message gives the model the feature's text and the list
(PRODUCT.md, or the epic's document), and says to grill only what they and the code leave open. That session runs
brief → specs → build, and its Confirm runs `new-idea` with `-From <list epic> -Feature <heading>`, which is when the
feature counts as started; until then abandoning the session
leaves the feature unstarted. The epic's page shows the open session in place of Implement, until only specs left as
Not yet keep it open. After a Confirm, the server reads `product` again and closes the list epic
(`idea-done`) when no feature is left. `home` makes `submit_specs` and `revise_spec` apply the Home rule, quoting
PRODUCT.md's line. When `product` refuses, the epic's page shows the refusal and offers Dismiss only.

**The phase.** The server works out a session's phase from `session.json` and the board on every read; it is
never stored. The window shows it as a stepper (Brief → Scaffold → Specs → Build; no Scaffold for an existing target) with
the current phase lit, and for a new target what it waits on in plain text; the card says the same in a line. A finished
Brief, Grill or Specs opens again to read (spec 40).

```
"phase": { "name": "brief" } · { "name": "scaffold", "job": "J-NNN", "stage": "<its stage>", "pr": { "number", "url" } | null }
       · { "name": "prototype", "files": <n> } · { "name": "specs", "undecided": <n> } · { "name": "build", "jobs": [ { "id", "title", "stage", "pr", "deploy" } ] }
```

- `brief`: the session has no idea yet.
- `prototype` (spec 30): the idea's brief or product says `- Prototype: yes` and the idea's `prototype` is not
  `approved`; `files` counts what is in `ideas/<I>/prototype/`. It comes before `scaffold`: a new target's bootstrap
  builds while the prototype is made, and the card says so. The board shows the session in the Prototype column.
- `scaffold`: it has a bootstrap job that is not `done`.
- `specs`: not every spec in the session is decided (none written yet included); `undecided` counts those written and not decided.
- `build`: every spec is decided and at least one reached the board; `jobs` are those jobs as the board has them.
  An existing-target session goes brief → specs → build, or brief → prototype → specs → build.

A repo session's stepper is Grill → Prototype → Scaffold → Review → Merged instead (Prototype only when its product
says `- Prototype: yes`): `grill` (no idea yet), `prototype` (as above), `scaffold` (its
bootstrap short of `ready`), `review` (`ready`, to merge; `job`, `stage` and `pr` as for `scaffold`) and `merged`
(`done`, or purged off the board).

**Advancing and notices.** After every move, and on every watchdog tick (see [Runner](#runner)), the server sweeps
the sessions that are not `closed` and have no turn running:

- A session (not a repo session) with a bootstrap that is `done`, an idea that is `drafting`, no specs, no
  `specsStarted` and no prototype waiting (its phase is not `prototype`; spec 30) gets the spec turn, exactly as `write-specs` (which sets `specsStarted`). So the turn starts once: a session that has
  specs, has started them, or is running a turn is left alone.
- Two moments are recorded once each in `notices`, with the time: `scaffold-ready` when the bootstrap is first
  `ready` ("J-NNN is ready for review: merge the *repo* scaffold"), and `specs-ready` when the session first has
  specs and no turn running ("Specs for I-NNN are ready to approve"). The page shows a notice recorded after it
  loaded as a toast and, when the human has granted it, a browser `Notification`, so a reload never repeats one.
  The page asks for that permission once, when **+ Add new** is picked in New idea, never on load.
- Beside **Abandon**, the session card's state says whose move it is. While the factory has it (the bootstrap short
  of `ready`, the spec turn, any turn running) the state carries a moving marker (`data-wait="factory"`); when the
  human has it (`ready` to merge, specs to decide, a question to answer) it is marked as theirs (`data-wait="you"`).
  In `specs`, for any target, it says `writing the specs` while a turn runs with none `undecided` (`prototype approved, writing the specs`
  after a prototype), then `spec ready to approve` or `specs ready to approve`. Approving a prototype moves the card from Prototype to Ideas, and the toast says so and what comes next.
  An idea card `waiting` on its bootstrap says the same beside its **Abandon**: `waiting for bootstrap J-NNN
  (<stage>)` with the moving marker.

## Job transitions

`by` is `human`, `runner`, `orchestrator` or `gate`.

| From | To | Allowed when | `flag.reason` |
| --- | --- | --- | --- |
| backlog | approved | human; `spec.md` has a valid `## Target` and at least one `## Gate` command, and no [shell line](#gate) (`approve refused: <id>'s gate runs with no shell (contract, "Gate"): <name>: <reason>, so <hint>[; <name>: ...]`, where the reason is `` `<x>` is a PowerShell cmdlet ``, `` `<x>` is a shell builtin ``, `` `<c>` needs a shell `` or `an unterminated quote`, and the hint is `use factory check file` for a cmdlet that reads files (`Test-Path`, `Get-Content`, `Select-String`, `Get-Item`, `Get-ChildItem`), `use the tool's directory flag or path` for a `cd` (`cd`, `Set-Location`, `Push-Location`), else `use one gate line per command, or a script the target commits`). Sets `approvedAt` and `target` | |
| backlog | discarded | human | |
| approved | build | runner; no job is in `build`, `review`, `approve` or `gate`, and this is the oldest `approvedAt` | |
| canary | build / review / deploy / sre / approve | runner, as from `approved`. No job enters `canary` since spec 41; one an older factory left there leaves so | |
| deploy | blocked | the [canary](#canary) failed, before the deploy or after a failed attempt; no attempt is used, and `flag.log` names its log | `canary-failed` |
| canary | discarded | human `discard <id>`, as from `backlog` | |
| build | review | `round-<n>/build.md` exists and the [build checks](#build-checks) pass | |
| build | build | `set-stage review` found a file outside the spec's Scope: In, and a [pass](#passes) is left: a new round, with `pass-<n>.md` naming the paths | |
| build | ready / blocked | the same with no pass left (`ready` if not deployable, else `blocked`) | `out-of-scope` |
| build | build | `set-stage <id> build -Reason incomplete -Detail <line>`: the builder could not finish the round, and a pass is left: a new round, with the line in `pass-<n>.md` | |
| build | ready / blocked | the same with no pass left | `max-rounds` |
| build | ready / blocked | `set-stage review`: the job has `baseMoved` and build.md's `## Spec against base` says `Spec holds: no` | `spec-stale` |
| review | build | all 4 verdicts in, at least one `CHANGES` (the deep review's included), and a [pass](#passes) is left; round += 1, reviews reset to `pending` | |
| review | ready | at least one `CHANGES`, no pass left, and the job is not deployable | `max-rounds` |
| review | blocked | at least one `CHANGES`, no pass left, and the job is deployable | `max-rounds` |
| review | review | `read-reviews`: nothing asks for changes, and the job still owes its [deep review](#the-deep-review-spec-44); prints `deep-review` and moves nothing | |
| review | deploy | all 4 verdicts are `PASS`, the deep review (if any) asks for nothing, and the job is deployable (see [Deploy](#deploy)) | |
| review | approve | all 4 verdicts are `PASS`, and deploys are off or the job is a bootstrap (its `deploy.yml` reaches `main`, where GitHub looks for workflows, only when it merges); a `note` event says which | |
| deploy | approve | `factory deploy` on a bootstrap job (one that reached `deploy` before this rule): skips the preview, attempts aside, with a `note` | |
| deploy | approve | `factory deploy` saw the preview applied for the branch head and its smoke check pass, and only then; it makes the move. Only when the job does not [qualify for `sre`](#the-sre-stage), with a `note` saying why | |
| deploy | sre | `factory deploy` passed as above, and the job qualifies for [the SRE stage](#the-sre-stage) (spec 27) | |
| sre | approve | `read-sre`: `round-<n>/sre.md`'s first line is `Verdict: PASS`, and so is `round-<n>/review-ui-preview.md`'s for a job with a prototype (spec 38) | |
| sre | build | `read-sre`: `Verdict: CHANGES` in either, and a pass is left; round += 1, reviews reset to `pending`, `sre` cleared | |
| sre | blocked | `read-sre`: `Verdict: CHANGES` in either, and no pass left | `max-rounds` |
| sre | blocked | `probe dependency` could not restore the API's connection secret (the preview is broken) | `environment` |
| deploy | build | `factory deploy-fix <id> -File <diagnosis>`: the last attempt failed, the devops agent judged the change at fault, and a pass is left. Writes `jobs/<id>/deploy-fix-<n>.md` for the new round n, round += 1, `deployFixes` += 1, reviews reset to `pending`, `deploy.attempts` back to 0 | |
| deploy | blocked | `deploy-fix` with no pass left (jobs from before spec 43 may still carry `deploy-fix-rounds`) | `max-rounds` |
| deploy | blocked | the fifth failed `deploy` of the round; the preview is left up for diagnosis | `deploy-failed` |
| deploy | blocked | `factory block <id> -Detail <line>`: the last attempt failed and the devops agent judged the environment or the factory at fault (a credential, a quota, a factory bug), not the change | `environment` |
| deploy | blocked | GitHub refused a call because the GitHub App lacks a permission; the attempt is not counted, and the detail names the permission | `github-permission` |
| blocked | approved | human `redeploy <id>`, when the job was blocked from `deploy` or `sre` (the human fixed the cause; a redeploy runs `sre` again after the deploy). Sets `resume: "deploy"` and `approvedAt`, and `deploy.attempts` back to 0; round and `deployFixes` are unchanged | |
| blocked | approved | human `rework <id> <note>`, as from `ready` | |
| blocked | discarded | human `discard <id>`, as from `ready` | |
| ready | approved | human `redeploy <id>`, for a job that reached `ready` from `deploy` before `blocked` existed (flag `github-permission`, `deploy-failed` or `escalated`). Sets `resume: "deploy"` and `approvedAt`, and `deploy.attempts` back to 0 | |
| approved | deploy | runner; the job has `resume: "deploy"` and is next in the queue (as for `build`). Clears `resume`; `/factory run` then starts at its deploy step | |
| approved | build / review / deploy / sre / approve | runner; the job was queued by `resume`, its `resume` names this stage, and it is next in the queue. Clears `resume` and `resumeSession`, keeps `roundStart` and the reviews; the runner then continues the stopped claude session (see [Runner](#runner)) | |
| approve | gate | `decision.md` first line is `Decision: APPROVE` | |
| approve | build | `Decision: CHANGES` (an acceptance criterion or its evidence is missing), and a pass is left; round += 1, reviews reset, `round-<n>/decision.md` kept for the builder | |
| approve | ready | `Decision: CHANGES` with no pass left | `max-rounds` |
| approve | ready | `Decision: ESCALATE`, with a well-formed [decision](#a-decision-for-the-human) | `decision` |
| build / review / deploy / sre / approve | ready / blocked | `set-stage <id> ready -Reason decision -File <path>`: only the human can decide it ([A decision for the human](#a-decision-for-the-human)); `ready` or `blocked` as for `escalated` | `decision` |
| gate | build | `gate <id> -Loop` (the orchestrator's), a gate command exited non-zero, and a pass is left; round += 1, reviews reset, `pass-<n>.md` names the red commands | |
| gate | ready | every gate command exited 0 (no flag), or any one did not. Run by the orchestrator, or by the runner when claude ended with the job in `gate` | `gate-failed` |
| build / review / deploy / sre | blocked | the job is deployable, and the orchestrator gives up or the runner's `claude` process ends with the job still here | `escalated` |
| build / review / deploy / approve / gate | ready | the job is not deployable (or is in `approve` or `gate`, so its preview is up), and the orchestrator gives up or the runner's `claude` process ends with the job still here; or `gate` could not run its commands (no work directory, no gate commands), with that error as the detail | `escalated` |
| build / review / deploy / sre / approve | blocked / ready | the runner's `claude` stopped on a usage limit (see [Runner](#runner)): `set-stage <id> ready -By runner -Reason usage-limit -Detail <result text> -Session <session id> [-ResetsAt <time>]`. `blocked` or `ready` as for `escalated`. The flag also holds `stage` (where it stopped), `session` and, when claude said when the limit resets, `resetsAt` | `usage-limit` |
| ready / blocked | approved | `resume <id>`, when the flag is `usage-limit`: a human, or the watchdog (`-By watchdog`) once the limit has reset (see [Runner](#runner)). Sets `resume` to the flag's `stage`, `resumeSession` to its `session`, and `approvedAt`; round, reviews, `deploy.attempts` and `deployFixes` are unchanged | |
| ready | done | human `merge`, or `sync-prs` after the human merged the PR on GitHub; see [Gate and merge](#gate-and-merge). Merges the PR (or records the GitHub merge) and deletes the work directory. A bootstrap job's merge moves its idea `waiting` → `drafting` and prints `released <ideaId>` | |
| ready | ready | human `merge` refused: nothing to merge, uncommitted changes in the work directory, PR not mergeable / red gate | `merge-blocked` / `gate-failed` |
| ready | approved | human `rework <id> <note>`; writes `jobs/<id>/rework-<n>.md`, round += 1, reviews reset to `pending`, `sre` cleared, `deployFixes` back to 0, `passFrom` set to the new round (all its [passes](#passes) again), sets `approvedAt`. A `Scope +:` line in the note widens the spec (see [Build checks](#build-checks)) | |
| ready | discarded | human; closes the PR, deletes branch `factory/<id>` on GitHub and the work directory | |

`done` and `discarded` are terminal. `flag` is cleared on every move out of `ready` or `blocked`.

`merge` (and `sync-prs`) and `discard` also tear down the job's preview when it has one that is
not `down`: they start `factory destroy <id>` detached and do not wait for it. A failed destroy
is never a failed move: it is recorded on the job, shown on its card, and retried by
`factory sweep` (see [Deploy](#deploy)). `rework`
leaves the preview up: the next round's `deploy` applies over it, on the same state. A destroy
there raced that apply, which then rebuilt from nothing behind it (J-022).

### Passes

A job works towards its **intent**: the spec's acceptance criteria, the approved prototype's screens and the human's rework notes
(spec 43). A **pass** is one round's build and whatever checks follow it. While something the builder can fix is missing, the factory
starts the next round by itself; it comes to the human when the passes run out, or for a [decision](#a-decision-for-the-human).

- **How many.** `FACTORY_MAX_PASSES` in `.env`, 5 when unset or not a whole number above 0. The first build is
  pass 1. `passFrom` on the job is the round the count starts from (absent means 1), so the job is on pass `round - passFrom + 1`.
  `rework` sets it, so each rework gets all the passes again.
- **What fails a pass:** a build the builder could not finish (`incomplete`), `CHANGES` from any review, the SRE stage or the approver; a path outside Scope: In; a deploy the devops agent
  put down to the change (`deploy-fix`); a red gate the orchestrator ran. **What does not:** a usage limit, a missing permission, a failed
  canary, a deploy attempt the devops agent fixes in `IaC/`, or anything flagged `environment`. No pass is used, and no round starts.
- **What the builder gets.** Every earlier round's build.md and reviews. For a scope or gate failure, `pass-<n>.md` (n is the new round),
  written by the CLI: what failed, and what to do about it. The builder keeps the list in build.md's `## Intent`: each item, met or open,
  its evidence, and for an open one what was tried. A finding that survives two passes needs a different fix, and why the last one missed.
- **What a review may block on.** Reviewers recheck the open items first, then what changed. From pass 2 a new finding blocks only when it
  breaks the intent, or is a defect, a security problem or a broken rule of the target's; anything else is a Note.
- **When they run out.** The flag's `detail` says who still asked for changes, after how many passes, and its `why` is what is still
  open (each `CHANGES` file's `## Findings`) and the last build.md's `## Intent`.

The runner's own `gate` (claude ended with the job in `gate`) has no session left to build in, so it never loops.

### The app before the deploy

A spec with a `- Design:` line adds or changes screens, so the `ui-reviewer` also uses the app before it is deployed (spec 43): J-068's
undo that brought nothing back and its lost keystrokes were in the first build, and were found several deploys later.

- **When.** In `review`, after the four reviewers, in mode `local`. After, not beside them: they build and test in the same folder.
  Every round, whatever the four said, so one pass gets every finding.
- **How.** It writes `round-<n>/screens-local.json` (the shape of `screens.json`; no `prototype` side when the job has no prototype) and runs
  `screens <id> -Local -File <it>`. The CLI starts the target's own AppHost from the work directory (`aspire start --isolated`: random
  ports), waits up to 8 minutes for its front end, or until a resource fails, whose log it then prints, signs in as the realm file's user when there is a Keycloak, takes each picture
  once the page's requests have come back, into
  `round-<n>/screens-local/`, and always stops the app and removes its containers (their volumes stay). For a feature behind a flag the flag store runs too, with the
  `preview` rows, where a new flag is on.
- **The verdict** is `round-<n>/review-ui-local.md`. `read-reviews` needs it from such a job as it needs the four, and its `CHANGES` counts as the
  `ui` review's. An app that does not start because of the code is `CHANGES`.
- **Skipped** where the app cannot run: no AppHost, no web front end, no Docker (a cloud board), or a feature behind a flag in a target
  whose AppHost reads no `Flags:Environment`. `screens` then writes `Verdict: SKIPPED` and the reason itself, the only review that may say
  so, and `read-reviews` adds the note `the app was not used before the deploy: <reason>`. The preview's own pass still follows.
- A bootstrap job has none.

### The deep review (spec 44)

The four reviewers ask whether the change meets its spec. The deep review asks what bugs are in it: Claude Code's own `/code-review` skill, held to
[the checklist](#the-checklist-spec-44). It runs **once per job**, when nothing else asks for changes and before the deploy.

- **Which jobs.** Every one but a bootstrap (template output, reviewed at its source) and one whose diff changes only documentation (every path is
  `*.md` or under `docs/`; a `note` event says so). `FACTORY_DEEP_REVIEW=off` in `.env` turns it off for the board.
- **When.** `read-reviews` prints `deep-review` in place of the next stage and moves nothing. The orchestrator runs `deep-review <id>`, then
  `read-reviews <id>` again. `deepReview` on the job says it has run: a later round, a rework included, does not run it again.
- **How.** `deep-review` starts a claude of its own in the work directory, on the run mode's provider: Sonnet, `/code-review medium` on
  `refs/remotes/factory/base...HEAD`, no more than $3 (`--max-budget-usd`) and 30 minutes, read-only (Read, Grep, Glob, and Bash for `git` reads and
  listings; never the factory's `.env`), with none of the person's own settings or MCP servers. Its output is held to a JSON schema (`--json-schema`): each finding's
  file, line, summary, scenario, fix, `causedByDiff`, `normalUse` and `effect`, and one answer for **every** checklist item.
- **The verdict is the CLI's, not the model's.** A finding blocks only when the diff caused it, one person using the app normally can hit it, and
  its `effect` is `loses-data`, `stuck`, `other-persons-data` or `spec-not-met`. Going on working while a request still runs is normal use; a
  second device, an expired session, an outage or a deploy at that moment is not. Everything else is a Note.
- **What it leaves.** `round-<n>/review-deep.md`: the `Verdict:` line, `## Findings` (what blocks), `## Notes`, `## Checklist` (every item:
  looked at, not applicable or failed, and what was read) and `## Template gaps`, the findings, Notes too, in a
  [template-sourced](#build-checks) file, which the evaluation makes an [issue](#issues-spec-46) of. `deepReview` on the job, the claude's cost added to the job's, an
  `agent-start` and an `agent-stop` for `deep-reviewer`, and its log, `deep-review.jsonl`.
- **When it does not finish** (the cap, the time limit, a usage limit, any error, an answer that leaves out a checklist item) the job carries on: `deepReview.status`
  is `unfinished` with the reason as `detail`, the card says so, and it adds the note `the deep review did not finish: <reason>`.
  The job is marked `running` before the claude starts. Found so on the next `deep-review`, it was killed: it becomes `unfinished` and is not paid
  for again. An answer that still comes after that only adds its cost.
- **After `CHANGES`** the builder and the `code-reviewer`, in every later round, get the review-deep.md of the round in `deepReview.round`, and the
  `code-reviewer` checks that each of its findings is fixed.

### A decision for the human

A job stops early only for something nobody but the human can decide: a spec that contradicts itself or its rework note, work that needs a
path outside Scope: In, or a choice the spec leaves open. The agent writes it as a file with three sections, and the CLI refuses one
without them (exit 2, nothing moves):

- `## Decision needed`: one question, ending in `?`. Its first line is the flag's `detail`, shown on the card.
- `## Options`: at least two bullets, each saying what happens if it is chosen.
- `## Recommendation`: which one, and why.

The three sections are the flag's `why`. The approver's `Decision: ESCALATE` carries the same three in decision.md. `escalated` is left for
a job the factory gave up on (an agent failed, claude ended early).

### Blocked

`blocked` is where a deployable job waits for a human when the factory cannot get it deployed. It
stays in the Building column, so Ready for review means "there is a live preview to look at". It is
not counted as building: The runner takes the next Approved job while a job is blocked, and the
blocked job keeps its work directory, its PR (the runner publishes it) and its preview, which
`factory sweep` removes after 24 hours. Its flag is one of `max-rounds`, `deploy-fix-rounds`,
`deploy-failed`, `canary-failed`, `environment`, `github-permission`, `out-of-scope`, `spec-stale`, `escalated`,
`decision` or `usage-limit`.

The human has four ways out:

- **Resume** (`resume`), for `usage-limit` only, once the limit has reset: the job goes back to the
  stage it stopped in and the runner continues the same claude session, so nothing is re-run. When the flag has a
  `resetsAt` the watchdog does it two minutes after that time (spec 38); the human can still do it sooner.
- **Retry deploy** (`redeploy`), once the cause is fixed. Only for a job blocked from `deploy`; one
  blocked from `build` or `review` never had a passing round to deploy.
- **Rework** with a note: a new round, as from Ready for review.
- **Discard**: closes the PR, deletes the branch and the work directory, and tears the preview down.

A factory fault (a race in a script, a bad credential) is fixed in a human session and then
retried with **Retry deploy**, never sent to the builder as a rework note. The builder can change
only the target, so a note like J-022's round-3 "Fix raced condition" makes it "fix" the target
(`IaC/adopt.tf`, three rounds and $6 to undo). The rework dialog says so above the note.

### The SRE stage

`sre` (spec 27) sits between `deploy` and `approve`. A job **qualifies** when deploy step 7b passed (`## Telemetry`
not `skipped`) and its changes (`git diff --name-only factory/base...HEAD`) are not all `*.md` or under `docs/`. A job
that does not qualify goes from `deploy` to `approve`, with a `note`: `sre skipped: telemetry skipped (<reason>)` or
`sre skipped: docs only`. Bootstraps never deploy, so never reach it.

In `sre`, `/factory run` runs the `sre` agent against the live preview. It reads the pages the spec adds or changes
with `check telemetry <id> -Read <path>`, judges their requests and logs (`CHANGES` when a page of the job's own leaves
no request, no log on its miss read, or a log without `entity.type`, or `enduser.id` when signed in), runs `probe
dependency <id>` and reads the configuration for resilience (advisory only), and writes `round-<n>/sre.md`. Then
`read-sre <id>` moves the job: `PASS` to `approve`; `CHANGES` back to `build` while a [pass](#passes) is left, as a review's would,
else to `blocked` with `max-rounds`. A missing or malformed verdict line exits 2 and moves nothing. The job's `sre`
field holds the verdict (`PASS` or `CHANGES`) for the card's chip, and is cleared when a new round starts.

**A job with a prototype (spec 38).** When `jobs/<id>/prototype/` exists, the `ui-reviewer` runs a second time in this stage, before
the `sre` agent (whose dependency probe takes the preview's database down for minutes). It lists the screens and states the spec
builds in `round-<n>/screens.json`, runs `screens <id> -File <that file>`, looks at each pair of pictures, preview and prototype,
and writes `round-<n>/review-ui-preview.md`. A thing the prototype shows and the preview lacks, moves or does differently is
`CHANGES`, unless the spec (Out of scope, or a criterion that says otherwise) accounts for it; that build.md lists the difference
does not (J-062 round 1 passed a missing logo mark, nav count and theme icons that way). `read-sre` needs both verdicts: either
`CHANGES` moves the job as above, and the `ui` review holds the second pass's verdict for the card. The builder of the next round
gets both files. When `screens` cannot sign in, the pass writes no verdict, so `read-sre` exits 2 and the job goes to the human:
that is no builder's fault. A job with a prototype that does not qualify for this stage gets no second pass; the `sre skipped` note says so.

`screens.json` is an array of 1 to 12 screens, each `{ "name", "preview": { "path", "do"? }, "prototype": { "path", "do"? }, "theme"?,
"width"? }`: `name` is lower-case letters, digits and hyphens, and unique; the preview's `path` starts with `/`; the prototype's is a
file in the prototype folder, with a `#fragment` if it needs one; `theme` is `light` or `dark` (the browser's preference); `width` is
320 to 2560, 1280 by default. `do` is what to do there first, in order: `{ "click": "<name>" }`, `{ "fill": "<label>", "with":
"<text>" }` or `{ "press": "<key>" }`.

**A job behind a flag (spec 28).** When the spec has `- Flag: <key>` ([Ideas](#ideas)), the agent also proves the
feature was served behind it: on the preview (which reads the shared `preview` environment, where a new flag is on),
the read of a page the job adds leaves, under its `operation_Id`, a `traces` row for the OpenFeature evaluation event
(`message` `feature_flag.evaluation`) whose `customDimensions` has `feature_flag.key` = `<key>` and
`feature_flag.result.value` true, compared without regard to case: Application Insights on App Service writes it as
`True` / `False` (template B's spike), so the KQL uses `=~`. It finds it with `query telemetry`, read-only as before. No evaluation of the key on
the feature's read is `CHANGES` (the feature does not read its flag), with the file:line that should. An evaluation
that is false is a Note: the flag store has not registered the key on `preview` (deploy step 6a skipped, or the
row was turned off), which is not the job's code. `check telemetry` itself never requires a flag.

**A job that publishes or consumes events (spec 29).** When the spec's `- Events:` line ([Ideas](#ideas)) names a type, the
agent writes the feature's writes to a file in its scratch space and runs `check telemetry <id> -Event <type> -Writes <file>` for each
type. `no consumer span` or `no producer span` that the job's code explains is `CHANGES`, with the file:line. A consumed
type with no publisher in this repo cannot be written from here: it is judged from the code, and is a Note.

**App Service's warm-up probe.** An App Service app logs `GET /robots933456.txt` answering 404 on every start: the
platform's own warm-up request, not the app's. The agent never counts it as an application error or a failed request.

### Nothing to look at

Right after the builder, `/factory run` calls `skips <id>` and does not start an agent it names (ISS-5: both ran on console apps and on
diffs with no UI, to say so). It prints one line for each, or nothing, and moves nothing. When it cannot read the job's diff
(`git diff --name-only --no-renames factory/base...HEAD`) it skips nobody.

- **`skip devops: <why>`**: the devops agent's author pass, for a job with no preview ([Deploy](#deploy), "Nothing to preview") whose
  diff changes nothing under an `IaC/` folder (the templates have one, with a provider lock file to keep in step). The round then has no `deploy.md`.
- **`skip ui-reviewer: no UI changes`**: the first UI review, when the spec has no `- Design:` line and the diff has no front-end file.
  The command writes `round-<n>/review-ui.md` itself, `Verdict: PASS`, unless the file is already there, so `read-reviews` and the board
  work as for any review.

A **front-end file** is markup, styles, Razor or XAML (code-behind included), an image, a font or a web manifest; text a person reads
(`.resx`, `.mdx`, JSON in a locale folder) and Android resources; `docs/DESIGN.md`; TypeScript or JavaScript that is neither a test nor a
configuration file (a Tailwind or theme configuration counts: it holds the colours); and C# under a `ui/` folder (the Blazor template's view
models) that is neither a test nor generated. Security, code and UX reviews run on every job.

### Build checks

`set-stage <id> review` runs three deterministic checks after the builder and the devops author pass,
in this order. The first that fails moves the job (see [Job transitions](#job-transitions)), and none
of them is an agent's judgment.

**1. Scope.** `git diff --name-only factory/base...HEAD` in the work directory (the job's own
changes, with the base's merged work excluded) is compared with the spec's Scope: In globs
([Targets](#targets)). Any path that matches none of them starts the next [pass](#passes), with the
paths in `pass-<n>.md` for the builder to put back; with no pass left the job stops with flag `out-of-scope`,
detail `<n> paths outside Scope: In: <first path>, ...`, and `why` listing every path. The devops
agent's `IaC/` and workflow edits are checked like the builder's: J-022's stray `IaC/adopt.tf` was
in `IaC/`. A path whose every commit on the branch (`factory/base..HEAD`) is the factory's own
(`factory@localhost`) is not a stray: `checkout` commits the product or epic document (spec 32), which no spec's Scope
names. It is one as soon as any other commit touches it. `IaC/.terraform.lock.hcl` is never a stray (spec 38): it is generated,
and the devops agent commits it when `terraform init` finds it out of step ([Agents](#agents)), which no spec can foresee (J-063).
The security reviewer still sees it in the diff.

A rework note widens the scope with one line, `Scope +: <glob>, <glob>`. `rework` appends each glob
as an In sub-bullet to `jobs/<id>/spec.md`, followed by `(rework <n>)`, and appends a `note` event
naming them. This is the only way `spec.md` changes after approval. The human's word is the
authority, `factory` makes the write, and the spec keeps a record of every widening. From
`blocked` with `out-of-scope`, the human reworks with `Scope +:` (keep the paths) or with a note
asking the builder to remove them.

**2. Base moved.** When a job merges (`merge`, or `sync-prs` recording a GitHub merge), every other
job of the same idea that is not `done` or `discarded` gets
`baseMoved: { "by": "<merged id>", "sha": "<merge commit>", "at": "..." }` and a `note` event. A
`backlog` spec's row shows it ("base moved: J-021 merged"), so the human can edit the spec before approving.
In the job's next build round, build.md must contain:

```
## Spec against base
Spec holds: yes | no
<why, and if no: the Scope + and AC changes the spec needs>
```

`set-stage review` exits 2 (the job does not move) if the section or its `Spec holds:` line is
missing. On `yes` it clears `baseMoved`. On `no` it escalates with flag `spec-stale`, the section as
`why`, and keeps `baseMoved`. The human then reworks with the proposed `Scope +:` and AC wording, or
discards. A rework clears `baseMoved`, since the human has now decided against the new main.

**3. Template provenance** (rounds after 1). A rework or deploy-fix round's fix to code that came
from a template means the next scaffold carries the same bug (J-022's `identifier_uris` and
`auth.ts` fixes came from the auth add-on, and its lessons said "None"). Each file changed this
round (`git diff --name-only <roundStart>..HEAD`) is **template-sourced** when the commit that added
it (`git log --diff-filter=A --format=%H -- <path>`, oldest) is either:
- reachable from the target's bootstrap merge commit, which is the `merged.sha` of the
  `kind: bootstrap` job with the same target (later jobs usually come from other ideas), from the
  board or else from `evals/<id>.json`, or
- a commit whose subject starts with `scaffold:` or `addon:`. The builder and the bootstrap spec
  make every `dotnet new` and `aspire-addon add` its own commit with that prefix.

For each template-sourced path, build.md's `## Template gaps` section must name the path, either
as a gap (Symptom / Cause / Fix applied here / Belongs in, as in deploy.md) or as
`<path>: job-specific, <why>`. A path that is not named makes `set-stage review` exit 2 and print
the missing paths, so the orchestrator sends the builder back once to add them. If the paths are
still missing after that, it gives up. `factory provenance <id>` prints the template-sourced
paths of the round, so the builder can write the section before it hands on.

"Changed this round" means the round's own commits: `git log --no-merges --name-only
<roundStart>..HEAD --not factory/base`, so work from the base branch that the builder merged in is
not counted. With no bootstrap merge on record for the target (a repo the factory did not
bootstrap), only `scaffold:` and `addon:` commits count, and `provenance` says so on stderr. A job
with no `roundStart` starts its round at the branch's last commit before its last move into `build`: a round the factory started by itself
(a [pass](#passes)) runs no `checkout`, so nothing records one. A job with neither is not checked, and a `note` event says so.

### Evaluations

An evaluation judges how well the factory handled one job: the spec's fit to the brief, the build
against the acceptance criteria, whether the reviewers caught what mattered, and the cost and time.
The factory writes it when the job reaches Done ([below](#the-factorys-evaluation-spec-36)); a human session (Claude Code
reviewing the run with the human) may write or replace it. No agent of the job's own run writes it, and it changes no stage. Its markdown follows `factory/templates/eval.md`, and
its first line must be exactly `Rating: good`, `Rating: mixed` or `Rating: poor`.

`factory eval <id> -File <path> [-By factory -Cost <usd>]` takes a job in `ready`, `done` or `discarded`. It copies the
file to `evals/<id>.md` and writes `evals/<id>.json`, a snapshot of the board facts at that moment:

```json
{ "job": "J-011", "idea": "I-006", "title": "...", "kind": "feature", "target": "D:\\...",
  "rating": "mixed", "stage": "ready", "round": 2, "flag": "max-rounds" | null,
  "reviews": { "security": "PASS", "code": "CHANGES", "ux": "PASS", "ui": "PASS" },
  "decision": "APPROVE" | null, "gate": "green" | "red" | null, "merged": "<sha>" | null,
  "costUsd": 4.48, "durationMs": 914000, "evaluatedAt": "...",
  "models": { "claude-opus-5-5": { "costUsd": 4.1, "outputTokens": 90000 } },
  "agents": [ { "agent": "builder", "round": 1, "ms": 600000 } ],
  "gateMs": 43000, "by": "factory" | "session", "evalCostUsd": 0.62 }
```

`by` says who wrote it (absent before spec 36: a session). `evalCostUsd` is what the factory's evaluation cost, every
attempt included, and is null for a session's; it is never part of `costUsd`, the job's own cost.

`models` sums `modelUsage` over the `"type":"result"` lines of every `run-<n>.jsonl`. `agents` pairs
each `agent-start` with the next `agent-stop` of the same agent and round in `events.jsonl`, in
order of first start. `gateMs` sums each gate run, from the `stage` event into `gate` to its `gate`
event. The dashboard shows these facts as a **Gate, cost and time** grid above the markdown.

Running `eval` again for the same job replaces both files, e.g. after the merge. It appends an
`eval` event whose `detail` is the rating. `purge` never touches `evals/`, so an evaluation outlives
its job's card, and `purge` keeps a done job until it has one, its evaluation failed, or it is named ([Purge](#purge)).

#### The factory's evaluation (spec 36)

A merge (`merge`, or `sync-prs` recording a GitHub merge) saves the merged diff as `jobs/<id>/merged.diff` before the clone
goes, and sets the job's `eval` to `pending`, unless the job already has an evaluation or `FACTORY_EVALS=off` is in `.env`.
Jobs done before this get none. A job discarded after it began building is owed one too (spec 46): its diff is kept as `jobs/<id>/discarded.diff`.

- **Where it runs.** In the runner, in one of its slots, one at a time, and only when no approved job can be taken, so an
  approval waits for one evaluation at most. `next -Eval` prints the job whose evaluation is due, oldest first. The
  watchdog starts the runner for one that is due, and a `runner --one` execution takes one evaluation or one job.
- **Who judges.** The `evaluator` agent ([Agents](#agents)): Opus, a claude pass of its own in `jobs/<id>/`, with Read, Grep,
  Glob and Write only. It cannot run a command, and may write only `jobs/<id>/eval.md`. It reads the job folder, the idea's
  folder and `eval-facts.json`, which holds the snapshot above plus the job's `history` and events. It costs at most $5
  (`--max-budget-usd`). Its log is `jobs/<id>/eval-<n>.jsonl`.
- **What it does not do.** It never uses the built product: the preview is torn down at the merge. It reports every check
  that a report asked for or said was not made, and that nobody made.
- **Recording.** The runner records `eval.md` with `factory eval -By factory`, which refuses when an evaluation exists: the
  factory never replaces one. The runner then runs `factory issue record <id> -File eval.md` ([Issues](#issues-spec-46)) and `factory checklist record <id> -File eval.md` ([The checklist](#the-checklist-spec-44)).
- **When it fails.** `factory eval-mark <id> running|failed|limited [-Detail <text>] [-Cost <usd>] [-ResetsAt <time>]` keeps
  `eval` on the job: `{ "status": "pending" | "running" | "failed", "attempts": 1, "at": "...", "detail": "...",
  "resetsAt": "...", "costUsd": 0.4 }`. A failed attempt goes back to `pending` once; the second is `failed`. A usage limit is no
  attempt: it stays `pending`, due again two minutes after `resetsAt` (an hour later when the run gave no time), and ends
  the drain. A `running` left by a runner that died is due again. An evaluation, whoever writes it, removes `eval`.
- **On the board.** The Done card shows `eval pending`, `evaluating` or `eval failed` (`data-eval-state`).

**Human feedback** is the human's own verdict after a hands-on check of the built product, kept
apart from the session's evaluation. `factory feedback <id> -File <path>` takes any job that has
an `evals/<id>.json`, even one purged from the board. The file's first line must be a `Rating:` line,
as for `eval`; the rest is free text. It copies the file to `evals/<id>.feedback.md`, sets
`"human": { "rating": "poor", "at": "..." }` in `evals/<id>.json` (absent until then), and appends a
`feedback` event whose `detail` is the rating. Running it again replaces both. A re-`eval` keeps
`human`.

A reworked job gets all its [passes](#passes) again.

Approval of a spec, the approver's `APPROVE`, a green gate and a completed merge are four separate
facts. The board records each one on its own. Only a human drag to Done merges.

### Purge

`factory purge` clears finished work off the board. It removes every `discarded` job that is owed no evaluation, every `done` job
that has an evaluation (`evals/<id>.json`) or whose evaluation `failed`, and every idea in `done`, `failed` or `abandoned` none of whose jobs is left; a list epic (spec 32) also stays while any of its feature ideas does, so it is on the board until its last feature is built. For each it deletes
`jobs/<id>/` or `ideas/<id>/`, and for a job also a work directory still left at `<work>\jobs\<id>`
(one that a locked file kept `merge` or `discard` from deleting). It appends one `note` event (`purged J-001, ...`) and
prints the removed ids, one per line. Ideas in `waiting` or `drafting` and jobs in any other stage
are untouched. A `done` job with no evaluation otherwise stays on the board, with its `jobs/<id>/`, until it
is evaluated: purging it would delete the run logs an evaluation is written from. A human who wants no
evaluation names it: `factory purge <id>...` also removes the named jobs, evaluated or not. It refuses, and
removes nothing, when a named job is not on the board or is not `done` or `discarded`. `events.jsonl`
keeps its history, and `board.seq` stops a purged id being reused.

### Issues (spec 46)

A **bug** is found while a job is in flight, before its merge: the job's rounds fix it, or the person sends it back with Rework. An **issue** is found
after a merge, in the templates, in the factory, outside both, or in one app that was built. Each issue is one entry, kept until it is fixed.

`issues.json` holds them, and `purge` never touches it. As with the checklist, one that cannot be read is refused by every command and never taken for an empty
list, and a change is made under the machine's board lock and saves the board.

```json
{ "issues": [ { "id": "ISS-4", "kind": "template" | "factory" | "app" | "outside" | "unsure", "app": "owner/name" | null, "title": "...", "what": "...",
    "cause": "..." | null, "belongs": "..." | null, "from": "J-068" | null, "by": "human" | "J-067", "jobs": [ { "job": "J-067", "note": "..." } ],
    "status": "open", "openedAt": "...", "again": false, "job": "J-081" | null, "fix": "<PR, words, or why it was dismissed>" | null, "also": "ISS-12" | null,
    "said": [ "..." ], "ask": "..." | null, "proposal": { "fix": "...", "changes": [ "..." ], "unchecked": [ "..." ], "size": "...", "cost": "..." | null, "person": "..." | null, "spec": "<sha256>" | null,
                  "close": "fixed" | "dismissed" | null, "shows": "..." | null } | null,
    "try": { "attempts": 1, "running": true, "detail": "...", "resetsAt": "...", "costUsd": 0.4 } | null,
    "serious": "<why it cannot wait>" | null, "shown": false } ],
  "last": 12 }
```

| Status | Means | Leaves it by |
| --- | --- | --- |
| `open` | nobody is on it | `propose` (not an outside one), `fixed`, `dismiss`, `join` |
| `writing` | the runner owes it a proposal | the proposal, a question, or two failures: `open` again, with why in `try.detail` |
| `asking` | the proposal's agent found no cause and asks for more | `say`, `reject` |
| `proposed` | a fix, or a suggestion to close it, waits for the person | `approve` (not a factory one), `fixed`, `dismiss`, `say` (ask for changes), `reject` (Not now) |
| `fixing` | `job` is building it | the job's merge (`fixed`), its discard (`open`); never `fixed` or `dismiss` by hand, which are refused |
| `fixed`, `dismissed` | closed, with `fix` saying by what or why | `reopen`; a fixed one also when a later job hits it (`again`) |

| Command | What it does |
| --- | --- |
| `issue [-Json]` | the open ones, a line each, saying which are held; `-Json`: every one |
| `issue add -Text <words> -Kind <template\|factory\|app\|unsure> [-App <owner/name>] [-Job <J-NNN>]` | the person's; `app` needs `-App`; prints its id |
| `issue record <J-NNN> -File <eval.md>` | the runner, after an evaluation: its `## Issues` section |
| `issue propose <id>` · `issue say <id> -Text <words>` · `issue reject <id>` | asks for a fix; answers its question or asks for changes, which writes it again; Not now |
| `issue approve <id>` | makes the proposal's spec an approved job on the repo it is for: the approval of a spec is this one. Refused for a factory issue, a fix for a person, and a suggestion to close |
| `issue fixed <id> -Text <what fixed it>` · `issue dismiss <id> -Reason <why>` · `issue reopen <id>` | by hand |
| `issue serious <id> -Reason <why>` | it is not held any more |
| `issue join <id> <into>` | they are the same: the jobs of the first go to the second, of the same kind and app, and the first goes; its id still finds the second (`was`, `[ { "id", "openedAt" } ]`), for a PR merged since the first was opened |
| `issue import -File <json>` | an array of entries, for the one-time sort of the old lessons |
| `issue start\|proposed\|failed\|limited <id>` | the runner's (below) |
| `issue sync` | the server's: closes what has been fixed (below) |

Every change appends an `issue` event. No agent of a job can write them: `deny` in `headless-settings.json` covers the command and the file.

**From an evaluation.** `eval-facts.json` has every issue (`issues`), and `eval.md` names what this job met in `## Issues`, or "None.":

```
- ISS-4: <what happened in this job>
- new template: <title>
  - What: <what happens>
  - Cause: <why, or not known>
  - Belongs: <where the fix goes>
  - Here: <what happened in this job>
  - Serious: <why>               only when it cannot wait; a known one may have it too
```

`new` takes `template`, `factory` or `outside`. The job's own bugs are not issues. A match adds the job; on a fixed issue it also reopens it, and a dismissed one
stays dismissed. A bullet that names no issue, or lacks a part, is left out, printed as `skipped: <reason>` and logged by the runner.

**Held until its third job.** An open issue that an evaluation added is kept off the board (`GET /api/issues` leaves it out) until three jobs have met it, so
the board holds what is worth a fix. Evaluations match against it all the same, and its third job shows it. Shown at once: one that is `serious` (a hole in
security, lost data, a merge that skips the checks, a new app that cannot build or deploy), one that is open again after it was closed or worked on (`shown`), and
those the person reported or that were found through theirs. One of these joined into a held one shows that one.

**A proposal.** `next -Proposal` prints the oldest issue in `writing` that is due. The runner takes it as it takes an evaluation: in a free slot, one at a time, after the
approved jobs. `issue start` clones the repo with its history to `<work>/issues/<id>` (the app's own; a factory one's, `FACTORY_SOURCE_REPO`; else `FACTORY_TEMPLATES_REPO`) and writes `issues/<id>/facts.json`. The
`issue-fixer` agent ([Agents](#agents)) reads the clone and its history, at most $3, and writes `issues/<id>/proposal.md` and, unless it asks, suggests closing the issue, or a person has to make the
fix (a factory one always), `issues/<id>/spec.md`:

```
# Fix: <one sentence>            or   # Ask: <what it needs to know>
- Cause: ...                          <what it read, and what would help>
- Belongs: ...
- From: J-068                    only when the history shows it
- Templates: <title>             an app's, when its cause came from the templates: adds a template issue
- Kind: template | factory       an unsure one's: which it is
- Person: <why no job can>       the fix is in .claude/, say; no spec.md, and the tab copies a prompt
- Size: <one line>
- Cost: <one line>             what it adds to a hosted app's monthly bill, "Nothing" when that is so

## Changes
- <one line each, the test among them>

## Not checked                   only when there is something the person has to know
- <what it could not confirm, one line each>
```

or, when there is nothing to change:

```
# Fixed: <what fixed it>         or   # Dismiss: <why it is no problem to fix>

<what shows it: the commit, the file and the line>
```

That is a suggestion (`close`, with its evidence in `shows`; `fix` is the heading's words). It is refused without its evidence, and closes nothing: the person's
**Mark fixed** or **Dismiss** does, with those words.

A fix without its `Cost` is refused, and the tab shows it as **Hosting cost**, so the person knows it before **Approve fix**.

`issue proposed` checks both as `submit_specs` and `approve` check a spec, and refuses one that is not for the issue's repo. An `unsure` one that is the factory's
becomes a `factory` issue and is due again, at once: it was read in the templates' clone, and is read next in the factory's. A factory issue's fix is `proposed` with no spec, and `issue approve` refuses it: no job may change what judges it. A failure is tried once more, a runner that died among them; a usage limit is no attempt. Each deletes the clone. `issue approve` refuses a spec that is
not, by its hash, the one that was checked. The clone, and what `issue sync` asks GitHub, run with the board released, `issues.json` shared before it.

**A job on the templates repo has no preview.** It has `IaC/` and no deploy workflow of its own, so its deploy is skipped as [nothing to preview](#deploy); a
canary proves the templates before the next new app's first deploy.

**Closing.** While an issue is open the server runs `issue sync` every five minutes, and at once, then every 30 seconds, while the job of one in `fixing` is done, discarded or gone. An issue in `fixing` whose job is done is `fixed`, with its PR; one whose job was discarded is
`open`. A merged PR whose text says `Fixes ISS-4`, merged after the issue was opened, on `FACTORY_TEMPLATES_REPO`, `FACTORY_SOURCE_REPO` (default
`kamabery/ai-factory`) or an app that has an issue, makes it `fixed`. With no answer from GitHub it stops there until the next one. A repo the factory's credential cannot read is skipped, and its issues are marked by hand.

**The Issues tab** lists them by status, filtered by kind and by the words typed (an id, a job, any text); each tab counts what matches. **In progress** holds those whose proposal is being written (`writing`) and those a job is fixing (`fixing`). The page follows the unfolded issue to the tab it moves to, unless the person closed it: they stay in the list they were working down. Open is in sections: issues in the apps, others the person reported, serious ones, those that keep coming back, and outside ones
last. A factory issue has **Copy fix prompt** for a human session, with the proposal in it when there is one, since no job may change what judges it. One in `fixing` says where its job is and opens it, and has **Abort fix** once the job can be discarded (`ready` or `blocked`):
that discards the job, which opens the issue again. The menu has the Open tab's
number: `Issues (15)`. Human feedback has **Also add to Issues**.

`lessons/`, what jobs taught before this, stays as it is and nothing writes it.

### The checklist (spec 44)

What the [deep review](#the-deep-review-spec-44) must never skip. It still looks for anything else. An item is a `name` (lower case, words joined by `-`,
at most 40 characters), one line saying what to look for (at most 300), and the app it is for (`owner/name`, or none: every app).

- **The standard items** ship with the factory: `lost-input`, `dead-end`, `late-answer`, `keyboard`, `concurrency`, `retry-safety`,
  `data-migration`, `error-handling`, `async`, `query-cost`, `contract-break`.
- **Everything else is state**, in `checklist.json`: the added items, and a standard item's new wording or its being off. `purge` never touches it.
- **A job's list** is the items that are on, for every app or for its own target.

```json
{ "items": [ { "name": "money", "lookFor": "...", "app": "kamabery/shop" | null, "on": true, "by": "human" | "J-071", "reason": "...", "at": "..." } ],
  "proposals": [ { "id": "C-1", "change": "reword" | "remove", "name": "async", "lookFor": "..." | null, "reason": "...", "by": "J-071", "at": "..." } ],
  "lastProposal": 1 }
```

`lastProposal` is the highest number given, so a decided proposal's id is never used again. A `checklist.json` that cannot be read is refused by every
command and shown as an error on the tab, never taken for an empty list. The list holds at most 40 items, the standard ones included: each is on the
deep review's command line. A change is made under the machine's board lock on every backend, and saves the board, so that another machine
sharing the state fetches the file.

| Command | What it does |
| --- | --- |
| `checklist [-App <owner/name>] [-Json]` | prints the items that are on, as markdown bullets (a human session's review reads these); `-Json`: every item, on or off, with `standard`, and the proposals |
| `checklist add <name> -Text <line> [-App <owner/name>] [-Reason <why>]` | refused when the name is taken |
| `checklist reword <name> -Text <line> [-Reason <why>]` · `checklist on\|off <name>` | any item |
| `checklist remove <name>` | an added item; a standard one is refused: turn it off |
| `checklist accept\|reject <C-n>` | a proposal; accepting the removal of a standard item turns it off |
| `checklist record <J-NNN> -File <eval.md>` | the runner, after an evaluation: its `## Checklist` section |

**The evaluations manage it.** `eval-facts.json` holds the job's list and the names it may not use (`checklistTaken`: another app's, or off), and `eval.md` ends its recommendations in `## Checklist`, one bullet each, or "None.":

```
- add `name` (this app): <what to look for>. Why: <the job, the defect, who missed it, and what this would have caught>
- add `name` (every app): ...
- reword `name`: <the new line>. Why: ...
- remove `name`. Why: ...
```

An addition goes in by itself, since it can only make the review stricter. A reword or a removal becomes a proposal that a human accepts. A bullet
without a `Why:`, or that is malformed, is left out, printed as `skipped: <reason>` and logged by the runner. Every change appends a `checklist` event whose `detail`
says what changed, by whom and why. An item's `by` is whoever wrote its line and reason, so turning it on or off leaves it.

**The Checklist tab** lists every item with its switch, app, author and reason, filtered to one app's list if asked. A person adds an item, rewords any,
and removes an added one. What the evaluations propose is on top under **Waiting for you**, the old line beside the new, with **Accept** and **Reject**, and
the menu says how many wait: `Checklist (2)`.

No agent of a job can write the list: `deny` in `headless-settings.json` covers the command and the file.

## Files

```
.factory-runs/                 gitignored; FACTORY_HOME overrides its location
  board.json                   with sqlite or sql, an export of the database (see State backends, Database)
  events.jsonl                 likewise
  factory.db                   sqlite: the database (FACTORY_DB overrides it); .export.json and export.lock beside it
  runner.lock                  held while the runner is draining the queue
  serve.lock                   held while the server runs: its PID, then its URL. A second server on
                               the same state refuses to start and names that URL; a lock whose PID is
                               no longer running is taken over, as runner.lock's is
  canary.lock                  held while a canary runs
  canary.json                  the last canary's result and inputs (see Canary)
  canary-<n>.log               canary run n's log
  headless-settings.json       written by the runner for each claude -p run (see Runner)
  sessions/<S-NNN>/            a dashboard idea session (see Idea sessions)
    session.json  chat.json  stream.jsonl  human.jsonl  turn.lock  product.md (a repo session's, at Confirm)  epic.md (an epic's, at Confirm)
  ideas/<id>/
    idea.md                    the idea's one-line title, then `Target: <path>`
    brief.md                   the grilled brief, in the human's words (factory/templates/brief.md)
    product.md                 a New repo idea's product document (factory/templates/product.md), committed to the
                               target as docs/PRODUCT.md
    epic.md                    an epic idea's document (factory/templates/epic.md), committed to the target as
                               its `epic` path by its first feature's checkout (spec 32)
    spec-<k>.md                spec-writer output, one per proposed job
    prototype/                 the idea's prototype (spec 30): index.html and its CSS, JS, SVG and JSON
  jobs/<id>/
    spec.md                    copied from the idea, then edited by the human while in backlog
    prototype/                 the approved prototype its `- Design: prototype I-NNN` line names, copied by add-spec
    rework-<n>.md              the human's rework note for round n
    pass-<n>.md                why the last pass failed its scope check or gate, the builder's input for round n (spec 43)
    deploy-fix-<n>.md          the devops agent's diagnosis of a failed deploy, the builder's input for round n
    round-<n>/
      build.md
      review-security.md  review-code.md  review-ux.md  review-ui.md
      deploy.md                the devops agent's report: what it deployed, fixes after review, template gaps
      screens-local.json  screens-local/<name>-preview.png  screens-local/<name>-prototype.png   the app used on this machine (spec 43)
      review-ui-local.md       its verdict: Verdict: PASS|CHANGES|SKIPPED
      review-deep.md           the deep review (spec 44), in the round it ran in
      screens.json  screens/<name>-preview.png  screens/<name>-prototype.png   the second UI pass's pictures (spec 38)
      review-ui-preview.md     its verdict: the live preview against the approved prototype
      sre.md                   the SRE agent's verdict (spec 27): Verdict: PASS|CHANGES, ## Telemetry, ## Resiliency (advisory)
    decision.md
    gate.log
    gate-check.log  gate-check.json  gate-check.lock   gate-check's last output, its cache by (sha, name), and its lock
    deploy-<a>.log             attempt a's GitHub job logs, written when it failed
    telemetry-<a>.log          deploy step 7b's lines, when it passed or skipped
    resilience-<n>.log         probe dependency's lines for round n (spec 27)
    probe-secret.json          the Key Vault reference probe dependency is to put back; deleted once it has
    deep-review.jsonl  deep-review-settings.json  deep-review-checklist.md   the deep review's claude: its log, its settings, its list
    run-<n>.jsonl              the claude -p stream-json output of each runner pass, written live
  evals/                       kept by purge (see Evaluations)
    <id>.md  <id>.json         the evaluation, and the board facts snapshotted when it was written
    <id>.feedback.md           the human's feedback on it, if any
  checklist.json               kept by purge (see The checklist)
  lessons/                     what jobs taught before spec 46; kept by purge, written by nothing
  issues.json                  kept by purge (see Issues)
  issues/<id>/                 a proposal: facts.json, proposal.md, spec.md, propose-<n>.jsonl
    <id>.md  <id>.json         what a job that went bad taught, for the templates

<work>\                       $env:FACTORY_WORK, else <system temp>\ai-factory
  jobs\<id>\                   the job's clone of its target, on factory/<id>; deleted at done / discarded
  canary\                      the canary's scaffold, deleted when the run ends
  sessions\<S>\                a dashboard idea session's shallow clone of its target
  cli\<owner>-<name>\          `factory idea`'s shallow clone of its target

factory/plugin/                the agents, the /factory, /factory:idea, grill and frontend-design skills and the Subagent
                               hooks, as a Claude Code plugin loaded with --plugin-dir, so they work in
                               any job's work directory
```

Each review's first line must be exactly `Verdict: PASS` or `Verdict: CHANGES`. The decision's
first line must be exactly `Decision: APPROVE`, `Decision: CHANGES` or `Decision: ESCALATE`. `factory` parses
those lines and nothing else; if one is missing or malformed, the script treats it as no verdict.

## `board.json`

```json
{
  "version": 2,
  "seq": { "I": 1, "J": 1 },
  "ideas": [
    { "id": "I-001", "text": "Let me find books quickly", "status": "done", "jobs": ["J-001"], "createdAt": "2026-10-12T13:55:00Z" }
  ],
  "jobs": [
    {
      "id": "J-001",
      "idea": "I-001",
      "title": "Book search filter",
      "stage": "review",
      "round": 1,
      "branch": "factory/J-001",
      "base": null,
      "kind": "feature",
      "target": "kamabery/todo-app",
      "pr": { "number": 12, "url": "https://github.com/kamabery/todo-app/pull/12" },
      "reviews": { "security": "running", "code": "PASS", "ux": "pending", "ui": "CHANGES" },
      "decision": null,
      "gate": null,
      "flag": null,
      "merged": null,
      "approvedAt": "2026-10-12T14:00:00Z",
      "costUsd": 1.84,
      "durationMs": 412000,
      "createdAt": "2026-10-12T13:56:10Z",
      "updatedAt": "2026-10-12T14:06:12Z",
      "history": [ { "ts": "2026-10-12T14:00:00Z", "from": "backlog", "to": "approved", "by": "human" } ]
    }
  ]
}
```

- **Key order is fixed.** A factory with no `board.json` yet starts from `version`, `ideas`, `jobs`,
  in that order; keys added later follow in the order they were added, and every write keeps the
  file's order. `status -Json` prints the board in that order (an empty board as `version`, `ideas`,
  `jobs`), so two runs print the same text.
- `reviews.*` is one of `pending | running | PASS | CHANGES`, and it resets to `pending` whenever
  a new round starts.
- `roundStart` is the branch head when the current round's build began, recorded by `checkout`.
  The provenance check diffs from it.
- `baseMoved` is `null` (or absent) or `{ "by": "J-NNN", "sha": "...", "at": "..." }`: a job from
  the same idea merged after this one was created (see [Build checks](#build-checks)).
- `gate` is `null` until the gate runs, then `{ "build": 0, "test": 0, "ui": 0, "sha": "<branch head>", "at": "..." }`
  (process exit codes).
- `flag` is `null` or `{ "reason": "<code from the table>", "detail": "<one line>" }`. Only a
  `ready` or `blocked` job carries one. A `usage-limit` flag also has `"stage"` (the Building stage
  claude stopped in), `"session"` (claude's `session_id`) and, when known, `"resetsAt"` (ISO time the limit resets;
  spec 38). `set-stage` leaves out a time that is not ahead of now, so a stale one can never resume a job in a loop.
- `deepReview` is absent until the job's [deep review](#the-deep-review-spec-44), then `{ "status": "running" | "done" | "unfinished" | "skipped", "round": 2,
  "verdict": "PASS" | "CHANGES" | null, "detail": "<why it did not finish or was skipped>" | null, "costUsd": 0.83, "at": "..." }`.
- `passFrom` is the round the job's [passes](#passes) count from, set by `rework`; absent means 1.
- `deployFixes` is the number of rounds started by `deploy-fix` since the last rework; absent means 0. It has no limit of its own.
- A `decision` flag's `detail` is the question and its `why` the whole [decision](#a-decision-for-the-human). The job modal shows what the reason code means, then `detail`, then `why`.
- `merged` is `null` until a merge, then `{ "sha": "<merge commit>", "repo": "<owner/name>", "pr": "<PR url>", "added": ["<repo-relative path>", ...], "modified": [...] }`,
  from `git diff --name-status --no-renames <sha>^1 <sha>` in the work directory after fetching the merge.
- `pr` is `null` (or absent) until `publish` opens the job's pull request.
- `resume` is absent (or `null`) except on an Approved job queued by `redeploy`, where it is `"deploy"`:
  The runner moves that job to `deploy` instead of `build`, and clears it. A job queued by `resume`
  has the stage it stopped in (`build`, `review`, `deploy` or `approve`) and `resumeSession`, the
  claude session to continue; the runner moves it to that stage and clears both.
- `deploy` is `null` (or absent) until the first `deploy`, then
  `{ "env": "j001", "status": "canary|waking|applying|up|failed|destroying|down", "attempts": 1, "canaryFor": null | "deploy" | "failure", "code": "<the deploy code of the last attempt that passed>", "sha": "<the last head dispatched>", "run": "<GitHub run url>", "urls": { "frontend": "...", "api": "...", "health": "..." }, "appliedAt": "...", "destroyAt": "...", "round": 2, "destroyStartedAt": "...", "destroyError": null, "destroyFailures": 0, "teardownRound": 1 }`. `teardownRound` exists once step 9a has run. The three before it exist once a destroy has started; a successful destroy clears the error and the count.
  `round` is the round the last attempt was for (spec 38): the card shows a preview only when that is the job's round, since a
  new round's build says nothing about the last one's preview; a failed destroy is always shown, and a record with no `round`
  (an older factory's) always is. A failed attempt keeps the `urls` it got as far as reading.
  `urls.frontend` is null for an API-only target. `destroyAt` is 24 hours after the last attempt that dispatched a run; after it
  the dashboard treats the preview as gone whatever `status` says, and `sweep` destroys it. `destroy` and `qa-login` work
  while deploys are off: they need only the previews settings. A record from before roadmap spec 34 also has `workspace` and
  `workspaceId` (HCP Terraform's), which nothing reads.
- `base` is `null` (or absent), or the id of the unmerged job this one is stacked on, copied from its
  idea by `add-spec`; see [Stacked jobs](#stacked-jobs).
- `kind` is `feature` (from a spec-writer spec) or `bootstrap` (generated by `new-idea`); absent means `feature`.
- A job has no `provider`: the run mode decides it (see [Run mode and providers](#run-mode-and-providers)).
  One written by an older factory is ignored.
- `costUsd` and `durationMs` are summed over every runner pass on the job, and `costUsd` has the deep review's cost too.
- Ids are `I-NNN` and `J-NNN`, allocated by the CLI, one above the larger of `seq` and the highest
  id on the board. `seq` records the highest id ever allocated, so a `purge` never frees an id. The simulator uses the same ids in its own
  state dir (`.factory-runs-sim/`), against Factory.TestHost's GitHub stub
  serving bare repos under `.factory-runs-sim/github`.

## `events.jsonl`

One JSON object per line, append-only. The dashboard builds its timeline and its "agent running
now" pulses from this file.

```json
{"ts":"2026-10-12T13:55:00Z","idea":"I-001","kind":"idea","detail":"drafting"}
{"ts":"2026-10-12T14:02:10Z","job":"J-001","kind":"agent-start","agent":"security-reviewer","agentId":"a2f5009","transcript":"C:\\Users\\me\\.claude\\projects\\x\\0089\\subagents\\agent-a2f5009.jsonl","round":1}
{"ts":"2026-10-12T14:04:55Z","job":"J-001","kind":"agent-stop","agent":"security-reviewer","round":1}
{"ts":"2026-10-12T14:05:00Z","job":"J-001","kind":"stage","from":"review","to":"approve","by":"orchestrator"}
{"ts":"2026-10-12T14:07:30Z","job":"J-001","kind":"gate","detail":"build=0 test=0 ui=0 sha=3f2a1c9"}
{"ts":"2026-10-12T14:08:00Z","job":"J-001","kind":"cost","costUsd":1.84,"durationMs":412000,"provider":"subscription"}
```

`kind` is one of `idea | stage | agent-start | agent-stop | gate | merge | cost | note | eval | feedback | deploy | destroy | lesson | checklist | issue | canary`.
A `canary` event has no `job`; its `detail` is `pass` or `failed: <first error line>`.
A `deploy` event's `detail` is `up <frontend or api url>` or `failed (attempt <a>): <first error line>`; a
`destroy` event's is `down` or `failed: <message>`. Spec-writer
agent events carry `"idea"` instead of `"job"`. `agent` is the plain agent name (the hook strips the
plugin's `factory:` prefix). `agent-start` carries `agentId` and `transcript`, the subagent's live
Claude Code transcript, which is derived from the hook's `transcript_path` and `agent_id`.

## State backends

`$env:FACTORY_STATE` is `local` (the default), `azure`, `sqlite` or `sql`. With `local`, everything above is the whole
story. `sqlite` and `sql` keep the board and events in a database (see [Database](#database-sqlite-and-sql)
below); `local` and `azure` remain until a release drops them. With `azure`, an Azure Blob container is the system of record and `FACTORY_HOME` is its
write-through cache: agents, the server's `/state/*` and every reader keep working on local files,
and `factory` and the server keep the two in step. All of this lives in `Factory.Store` (`StateSync`, `BlobClient`).
Provisioning and the runbook are in `docs/STATE.md`.

**Settings** (environment, else `.env`): `FACTORY_STATE`; `FACTORY_BLOB_URL`, the container's URL
(`https://<account>.blob.core.windows.net/factory`); `FACTORY_STATE_CAP`, the container's size
cap in bytes, default `1073741824` (1 GB); `FACTORY_STORAGE_ACCOUNT` and `FACTORY_STATE_RG`
(default `rg-factory-state`), used only by `allow-ip`. Environment only: `FACTORY_STATE_POLL_SECONDS`
(default 5, see Dashboard below).

Overrides, for tests: `FACTORY_STATE_TOKEN` (the bearer token), `FACTORY_LOCAL_DIR` (in place of
`%LOCALAPPDATA%\ai-factory`), `FACTORY_STATE_LOCK_SECONDS` (the board lease's wait),
`FACTORY_STATE_RENEW_SECONDS` (the keepers' interval), `FACTORY_IP_URL` (allow-ip's public-IP
lookup, default `https://api.ipify.org`), and a `{home}` in `FACTORY_BLOB_URL`, which becomes a hash of
`FACTORY_HOME` so each test's home gets its own container. The integration tests run the azure backend on
Factory.TestHost's blob stub.

**Auth** is Entra only; the account has shared keys disabled. The bearer token comes from
`$env:FACTORY_STATE_TOKEN` (tests), else the managed identity (`IDENTITY_ENDPOINT` and
`IDENTITY_HEADER`, in Azure), else `az account get-access-token --resource https://storage.azure.com`
(through `FACTORY_AZ_CMD` when set). An `az` token is cached until five minutes before it expires in
`%LOCALAPPDATA%\ai-factory\storage-token.json`, never under `FACTORY_HOME`.

**Layout.** Blob names are paths relative to `FACTORY_HOME`, with `/` separators, except:

| Blob | Local | Rule |
| --- | --- | --- |
| `board.json` | `board.json` | block blob, versioned; written only with `If-Match` on the ETag it was read at, under the board lease |
| `events/<yyyy-MM>.jsonl` | `events.jsonl` | append blob per UTC month; an event is appended locally, then as one block. A pull rebuilds `events.jsonl` from every month, oldest first |
| `locks/<name>` | — | empty blobs that only carry leases: `board`, `runner`, `canary`, `turn-<S-NNN>` |
| `jobs/<id>/transcripts/agent-<agentId>.jsonl` | same | a subagent's transcript, copied in at its `agent-stop` |

Never synced: `*.tmp`, `*.lock`, `headless-settings.json`, `.local/` (a machine's own files, such
as a token cache that `FACTORY_LOCAL_DIR` put under the home), `.export.json` (a database's export record), `.sync.json` (the cache's manifest:
each synced path's length, mtime and ETag).

**Locks.** In `azure`, each lock is also a 60 s lease on its `locks/` blob, taken alongside the
local one:
- `board`: taken where the board mutex is, released and re-taken with it, and renewed before every
  board write. A lease that cannot be taken within 30 s, or renewed, refuses the command
  (`state lock refused`).
- `runner`, `canary`, `turn-<S>`: renewed every 20 s by a background thread while the holder runs.
  A lease held elsewhere means another machine holds the lock: The runner exits 0, `canary` and
  the turn refuse as they do for a local lock.
A crashed holder's lease lapses within 60 s.

**Sync.**
- **Board:** every `factory` command reads it with `If-None-Match`; when it changed, it refreshes
  `board.json` and pulls the rest of the container.
- **Push:** every `factory` command ends, still under the board lock, by pushing every local file
  whose length or mtime differs from `.sync.json`, and by deleting the blob of every path in
  `.sync.json` that is gone locally (`purge`, `discard`). A path the cap rolled off is marked pruned
  in `.sync.json` and is never pushed again.
- **Pull:** pulls download every blob whose ETag differs from `.sync.json`, except a path changed
  locally since its last sync. Local changes win, last writer wins, and only `board.json` is
  ETag-checked. A pull never deletes local files.
- **Dashboard:** when the dashboard polls `/state/board.json`, `/state/events.jsonl` or (with shared files)
  `/state/canary.json`, the server
  refreshes that file with `If-None-Match`, at most once per `FACTORY_STATE_POLL_SECONDS` (the poll runs
  every 1.5 s; one conditional GET per file per 5 s costs about $0.45 a month while a dashboard is
  open). It pulls a job's folder when the job's files are listed. A transcript whose path is not on
  this machine is served from `jobs/<id>/transcripts/`.
- **Idea turns:** `factory idea-turn` pulls `sessions/<S>/` before the turn and pushes at its end.
- **Session endpoints:** a session endpoint that writes the session's files without starting a turn (a
  spec's save or decision, a bootstrap's brief, close) pushes `sessions/<S>/` and `ideas/<I>/` when it is done.
  The `factory` calls it makes push before the endpoint's own writes, and a dashboard that scales to zero
  would otherwise lose them.
- **Manifest:** each push and pull reads `.sync.json` again first, so a long-lived process (the server) never
  writes back a manifest older than a command's.

**Cap.** After a push that uploaded anything, `factory` lists the container with versions. While
the total exceeds `FACTORY_STATE_CAP`, it deletes in this order:
1. `board.json` versions older than the newest 50.
2. For each job that is `done`, `discarded`, or no longer on the board (purged), oldest first (by
   `updatedAt`, or by the blob's last-modified time for a purged one): its `run-*.jsonl`, `transcripts/`,
   `deploy-*.log` and `gate.log`.
3. Those jobs' whole folders, in the same order.
4. Sessions, oldest `session.json` first, whose `turn` lease is free.

It never deletes the current `board.json`, `events/`, `ideas/`, `evals/`, `lessons/`, or a job that is
not `done` or `discarded`. It records one `note` event per pass: `pruned <n> blobs, <bytes> freed`.
The cap applies only to the container. Local files are kept.

### Database (`sqlite` and `sql`)

With `sqlite` or `sql`, a database is the system of record for the board and the events, through EF Core
(`src/factory/Factory.Data`). `board.json` and `events.jsonl` become **exports**: every reader (the dashboard's
`/state`, agents, humans, `eval`) keeps reading the files, which `factory` rewrites from the database. Editing
an export changes nothing; the next export overwrites it. Everything else, the artifacts (specs, rounds,
reviews, transcripts, run logs, evals, lessons, sessions), stays files in `FACTORY_HOME`.

**Settings** (environment, else `.env`): `FACTORY_STATE`; with `sqlite`, `FACTORY_DB`, the database file,
default `<FACTORY_HOME>/factory.db`; with `sql`, `FACTORY_SQL`, a SQL Server connection string (required). In
Azure SQL it authenticates through Entra, keyless (`Authentication=Active Directory Default`); the tests use
a SQL Server container's own login.

- `sqlite` is one machine's: its file lives beside the state, in WAL mode. SQLite itself is the build EF Core
  ships (`e_sqlite3`), or, where that cannot load (it needs glibc 2.33 or later; Ubuntu 20.04 has 2.31), the
  operating system's `libsqlite3.so.0`.
- `sql` is Azure SQL in cloud mode, shared by every machine pointed at it. With `FACTORY_BLOB_URL` also set,
  the artifacts are shared through that Blob container exactly as `azure` shares them (Layout, Sync and Cap
  above, the same token), except that `board.json` and `events.jsonl` are the database's exports and are
  never synced, and no `board` lease is taken: every command pulls the container's changes when it starts
  and pushes its own when it ends, the server pulls a job's folder when it is opened, and idea turns pull and
  push their session. A deployed factory runs so ([Cloud mode](#cloud-mode-deployed)). Without
  `FACTORY_BLOB_URL` the artifacts stay in each machine's `FACTORY_HOME`, so run one machine per database.

**Schema.** Every table has `TenantId` (always `default`, never exported) in its key:

| Table | Key | Holds |
| --- | --- | --- |
| `Boards` | `TenantId` | the board's own keys (`version`, `seq` and any added later, with `ideas` and `jobs` kept in their places as empty arrays), `Revision`, `Version` |
| `Ideas` | `TenantId`, `Id` | one idea: its JSON object as the board holds it, its `Ordinal` (position), `Status`, `Target`, `Version` |
| `Jobs` | `TenantId`, `Id` | one job: its JSON object, `Ordinal`, `Idea`, `Stage`, `Round`, `Target`, `Kind`, `Version` |
| `Events` | `Seq` (ascending) | one events line exactly as written, with `TenantId`, `Ts`, `Job`, `Idea`, `Kind` |
| `Leases` | `TenantId`, `Name` | `sql` only: a lock's holder and when its lease lapses (see Locks) |

A row's JSON is the source; its other columns are copies for queries, written with it. The schema is EF Core
migrations, one set per provider; every command applies any pending migration before it opens the board.

**Transitions.** A command reads the board, with each idea's and job's `Version`, and holds no lock while it
runs. Each `Save` is one transaction: it inserts the ideas and jobs that are new, updates the ones whose JSON
changed, and deletes the ones that are gone (`purge`), each **only if its `Version` is still the one read**,
then bumps `Version` on each row it wrote. It writes `Boards` only when the board's own keys changed (a new
id's `seq`), under the same check, and it always bumps `Boards.Revision`. If any check fails, the
transaction rolls back and the command is refused, nothing saved:
`board conflict: <J-NNN | I-NNN | the board> changed since this command read it; nothing was saved`.
So two commands on different jobs never wait for or refuse each other; two on the same job, the second to
save is refused, where the board lock made it wait. `Unlocked` steps (a gate, a clone, a deploy poll) read the
board again after, as they do under the lock. An event is one insert (its own transaction), bumping
`Revision`. There is no board mutex and no board lease for these backends.

**Exports.** After each `Save` and each event, and as every command ends, `factory` brings the exports up to
the database's `Revision`, under `export.lock` (an exclusive file, waited on for up to 5 s): it rewrites
`board.json` (atomically, as the file backend writes it, byte for byte) when its text changed, and appends to
`events.jsonl` every event above the last one exported. `.export.json` records the `Revision` and the event
`Seq` exported. The dashboard server does the same when it polls `/state/board.json` or `/state/events.jsonl`,
at most once per `FACTORY_STATE_POLL_SECONDS` (one `SELECT` of `Revision` when nothing changed), so a change
made by another process or machine reaches the dashboard. An export that cannot take `export.lock` is skipped;
the next one catches up.

**Locks.**
- `runner`, `canary`, `turn-<S>`: in `sqlite`, their lock files are the whole lock, as in `local` (one
  machine). In `sql`, each is also a 60 s lease in `Leases`, taken alongside the file and renewed every 20 s
  by the holder while it runs, as the azure blob lease is: a lease held elsewhere means another machine holds
  the lock (the runner exits 0, `canary` and the turn refuse as they do for a local lock), and a crashed
  holder's lease lapses within 60 s.
- `serve.lock` and `gate-check.lock` are files, as in every backend.

**First use.** A database with no board, where `board.json` exists, refuses every command but `state-import`:
`state: the database has no board but <path> exists; run factory state-import`. With neither, the board
starts empty.

**`state-import [-Azure]`** (`sqlite` or `sql` only) is the one-time move into an empty database: it reads
`FACTORY_HOME`'s `board.json` and `events.jsonl` and writes them as rows in one transaction, every event line
verbatim and in order. With `-Azure`, it first downloads the container at `FACTORY_BLOB_URL` into
`FACTORY_HOME` as a pull would (`board.json`, `events.jsonl` rebuilt from the months, and every synced file),
writing nothing to the container. Before it commits, it rebuilds the board and the events from the new rows
and compares them with the source; any difference refuses the import and rolls it back. It refuses when the
database already has a board (`state-import refused: the database already has a board`). It prints
`imported <i> ideas, <j> jobs, <e> events` and then `check: board.json and events.jsonl match the database`.

## `factory` commands

State resolves from `$env:FACTORY_HOME`, else `<main checkout>/.factory-runs` (found through
`git rev-parse --git-common-dir` from this repo; the runner sets both for agents in a work directory) in a checkout
install, and `<profile>/state` in a tool install, wherever it is run from ([Installs](#installs-a-checkout-or-the-dotnet-tool)). Writes to `board.json` are
atomic (a temp file, then a rename; the rename is retried for up to 2 s while a reader such as
the server holds the file). Every command holds the board lock, a mutex named for the state
directory, for its whole run, except around a long step (a gate command, a deploy or canary poll,
or `checkout`'s clone and fetch of the job's work directory, which nothing else touches while the
job is in an active stage), after which it re-takes the lock and re-reads the board. A command that cannot take the lock within
30 s (`FACTORY_BOARD_LOCK_SECONDS`) is refused (`board lock refused: another factory has held
the board for over <n> s`) rather than run unlocked, where its save could overwrite another
command's. With `sqlite` and `sql` there is no board lock: each save is a version-checked transaction instead
(see [Database](#database-sqlite-and-sql)). A refused command exits non-zero with a one-line reason on
stderr and leaves the board unchanged.

### Implementations

The control plane is the .NET CLI, **`factory`** (`src/factory/Factory.Cli`). Spec 12 retired the
PowerShell it was ported from (`factory.ps1`, `runner.ps1`, `serve.ps1`, `idea-turn.ps1`, `idea.ps1`
and `hook-event.ps1`), and this contract's command names are the CLI's. `Factory.Store` holds the state
backends; `Factory.Data` holds the EF Core model and migrations the `sqlite` and `sql` backends use. `dotnet build src/factory` builds
it as `artifacts/bin/Factory.Cli/debug/factory` (`factory.exe` on Windows) beside `factory.dll`; a human
puts that folder on `PATH`. The runner and the dashboard server run it as `dotnet <factory.dll>`
(`FACTORY_CLI` overrides the path, else it is the CLI's build folder beside their own), and put its folder
first on the `PATH` of the claude processes they start (and so its agents and hooks: the plugin's
`SubagentStart` and `SubagentStop` hooks run `factory event`), so `factory` there is this build. Off Windows, they also set `DOTNET_ROOT` for those processes, when it is
unset, to the .NET they run on, so the CLI's launcher finds a user-local install. Every detached start
(`merge`, `sync-prs` and `discard` destroying a preview that is still up, `sweep`'s destroys, `canary`'s
`canary-destroy`, the server's startup `sweep`, PR sync, idea turns, the runner) is `dotnet <factory.dll>
<command>` with none of the caller's stdio (on Windows, in a hidden window). The CLI finds this repo's
checkout (`factory/plugin`, `factory/templates`, the deploy code the canary hashes, and the template
workspace beside the repo) above its own build folder, or through `FACTORY_SCRIPTS` (the checkout's
`factory/scripts`).

#### Installs: a checkout or the dotnet tool

The CLI runs from one of two installs, decided by where it finds the **factory root**: the nearest folder, from the
host's own folder upward (the CLI's, the runner's or the server's), holding `factory/plugin/.claude-plugin/plugin.json`,
or the folder `FACTORY_SCRIPTS` names the `factory/scripts` of. When the root is the host's own folder it is a tool
install; otherwise a checkout install.

| | Checkout install | Tool install |
| --- | --- | --- |
| How | `dotnet build src/factory` in a clone or fork of this repo | `dotnet tool install -g ai-factory` (NuGet); `dotnet tool update -g ai-factory` updates it |
| Factory root | above the CLI's build folder (`artifacts/bin/Factory.Cli/<config>/`) | the CLI's own folder |
| Runner and server | `artifacts/bin/Factory.Runner/<config>/`, `artifacts/bin/Factory.Server/<config>/` | `Factory.Runner.dll` and `Factory.Server.dll` beside `factory.dll` |
| Profile | none | `FACTORY_PROFILE`, else `<user home>/.ai-factory` |
| The .env file | `<main checkout>/.env`, `.env.example` beside it | `<profile>/.env`, created from the package's `.env.example` |
| State (`FACTORY_HOME` unset) | `<main checkout>/.factory-runs` | `<profile>/state`, wherever the CLI is run from |
| Template workspace (`FACTORY_TEMPLATES` unset) | `<parent of this repo>/template-projects` | `<profile>/template-projects`, cloned by `init` |
| The agents' `factory` command | the CLI's build folder | the global tools folder (`<DOTNET_CLI_HOME, else user home>/.dotnet/tools`), where `dotnet tool install -g` puts the `factory` command |

Only a global install (`-g`) is a tool install; a local tool (a tool manifest) is not supported. `FACTORY_HOME`,
`FACTORY_ENV_FILE` and `FACTORY_TEMPLATES` win over both columns, as `serve --state-dir --env-file` do. The package
(`ai-factory`, its version from `src/factory/Directory.Build.props`) holds the CLI, the runner and the server built
together (one set of dependencies), and under `factory/` the plugin, `templates`, `dashboard`, `github-app.json` and
`scripts/signin-smoke.mjs`, `factory/infra/cloud` (a deployed factory, applied by hand; see
[Cloud mode](#cloud-mode-deployed)), and `factory/infra/previews` (the one-time preview setup, applied by hand; see
[Deploy](#deploy)), with `.env.example` at its root. Previews and `canary` run from either install (spec 16); a tool
install's canary `deploy` input names the package version in place of the deploy code's sources ([Canary](#canary)).
**"Use this template"** on `kamabery/ai-factory` makes
a fork, whose own plugin and agents run from a checkout install.

#### Host: the local factory as a Windows service (spec 25)

A checkout install can **host** the local board: a published copy of the factory, outside the checkout, run by a
Windows service, so a build in the checkout never touches the files the board runs from. Windows only; anywhere else
every `host` command is refused (`host refused: the factory host is a Windows service; Linux is a follow-up`).

- **Where.** `%LOCALAPPDATA%\ai-factory\host\`: `app\` is the published copy and `host.json` its settings. `app\` has
  the tool install's layout (the `ai-factory` package's `tools/<tfm>/any/` files, so its factory root is its own
  folder) plus the CLI's `factory.exe` launcher, and `app\bin\` holds only `factory` (an sh script) and `factory.cmd`,
  each running `..\factory.exe`: Git Bash resolves `factory` on a `PATH` entry to the `factory\` folder beside
  `factory.exe` and stops (exit 127), so the agents' `factory` command is `app\bin` once publish has written it. `host.json` is `{ app, port, checkout, branch, commit, publishedAt,
  environment }`; `environment` holds `FACTORY_HOME`, `FACTORY_ENV_FILE` and `FACTORY_TEMPLATES` as the checkout
  resolved them at install, so the hosted board keeps the checkout's state, `.env` and template workspace, and
  `NODE_PATH`, the checkout's `factory/tests/dashboard/node_modules` (set again by every publish), since the published
  copy has none and the sign-in smoke finds Playwright through it, as a tool install's does.
- **Its environment.** A CLI, server or runner whose own folder is `host.json`'s `app` sets each `environment` value
  that is not already set in its process environment, before anything reads it, so its children inherit them. So the
  installed `factory` and the agents' `factory` resolve the same state as the service.
- **The service.** `ai-factory` ("AI Factory"), automatic start (it runs after a reboot, before sign-in), as the
  installing user's own account, whose password Windows stores, so the claude sign-in, the secret store, git and az
  keep working. It runs `dotnet <app>\Factory.Server.dll --port <port>` (no `--parent-pid`), and the server answers the
  service control manager while it runs. The installing user may start and stop it without elevation.
- **PATH.** The installed copy is the `factory` command: `install` puts `app` first on the user `PATH` and removes
  user `PATH` folders that hold another `factory.exe`; `uninstall` removes `app`. The agents' `factory` command
  (`CommandDir`) is the CLI's own folder whenever that folder holds the `factory` launcher, else the global tools folder.
- **Publishing.** `install` and `publish` run from a checkout install's build (they publish that checkout, on whatever
  branch and however dirty) and are refused from any other install (`host publish refused: run it from the checkout's
  build (dotnet run --project src/factory/Factory.Cli -- host publish)`). In order, any red step refusing with its
  output and leaving `app` as it was: the dashboard's `npm test`, then `npm run build` (in `src/factory/Factory.Dashboard`),
  then `dotnet pack src/factory/Factory.Cli -c Release` into a temp folder; the package's tool files and the release
  `factory.exe` are put in `app.new`, which replaces `app` (`app` renamed to `app.old`, `app.new` to `app`, `app.old`
  deleted). When `app` is in use (a `factory` command from it still running), publish is refused (`host publish
  refused: <app> is in use: <reason>`, then ` held by PID <pid> (<name>, started <HH:mm:ss>)` for each process
  Windows' Restart Manager names as holding the app's top-level `.dll` and `.exe` files, comma-separated, or `(a
  factory command from it may still be running)` when it names none; `host stop` sees jobs, the canary, the runner
  and idea turns, not a child an old copy left behind) and `app.new` deleted. A virus scanner can hold the fresh `app.new`, so its rename
  is tried for up to 10 s; if it never goes, `app.old` becomes `app` again and publish is refused (`host publish refused:
  <app>.new could not become <app>: <reason> (the old app is back)`). An `app.old` with no `app` (a swap cut short) is
  renamed back to `app` before anything else. Then `host.json` records the branch, the short commit
  (`+dirty` when `git status --porcelain` is not empty) and `publishedAt`.
- **Busy.** `stop` and `uninstall` are refused while the factory is busy, naming the first holder (`host busy: <holder>`),
  in this order: a job in a building stage (`J-045 is building`), the canary (`canary.json` `running`: `the canary is
  running`), a live `runner.lock` (`the runner is draining the queue`), and a live `turn.lock` under `sessions/`
  (`S-0007 has a turn running`). Nothing is killed.

- **`factory host install [--port <n>]`**: Elevated, once (`host install refused: run it from an elevated terminal, once`); refused when the service exists. Asks for the user's password (hidden), publishes, writes `host.json` (port default **41317**), grants the user the right to log on as a service, creates the service, grants the user start and stop on it, sets `PATH`, starts it as `start` does, and prints `factory host: running on http://localhost:<port>/`.
- **`factory host status`**: `factory host: running on http://localhost:<port>/`, `factory host: stopped` (also `starting` and `stopping`), or `factory host: not installed`; then `published <branch> <commit> at <publishedAt> from <checkout>`. Exit 0.
- **`factory host stop`**: The busy guard, then stops the service and waits (up to 60 s) until it is stopped and `serve.lock` is gone from the state dir. `factory host: stopped`. A no-op when already stopped.
- **`factory host publish`**: Refused unless the service is stopped (`host publish refused: the factory is running; factory host stop first`); otherwise publishes as above and prints `factory host: published <branch> <commit>`.
- **`factory host start`**: Starts the service and waits (up to 60 s) until `GET http://localhost:<port>/` answers 200; `factory host: running on http://localhost:<port>/`. A service that stops or never answers is refused with what it last said.
- **`factory host uninstall`**: Elevated. The busy guard, then stops and deletes the service and removes `app` from the user `PATH`. Leaves `%LOCALAPPDATA%\ai-factory\host` and the state alone.

Every refusal exits 1 with its one line on stderr. The `republish` skill (`.claude/skills/republish/SKILL.md`) runs
`factory host stop`, then `dotnet run --project src/factory/Factory.Cli -- host publish`, then `factory host start`,
and reports `factory host status`; on a refusal it reports the line and stops. It never kills a process.

The CLI calls `az`, `node` (the sign-in smoke) and the canary's scaffold commands (`dotnet`,
`aspire-addon`) as programs from `PATH`, with no shell between. **The test overrides**
(`FACTORY_AZ_CMD`, `FACTORY_SIGNIN_CMD`, `FACTORY_CANARY_SCAFFOLD_CMD`, `FACTORY_BROWSER_CMD`, `FACTORY_IDEA_CLAUDE_CMD`
and `FACTORY_CLAUDE_CMD`) name a program and its leading arguments to run in place of the real one, with the real
one's arguments after them and no shell between: a JSON array of strings (`["dotnet", "<dir>/Factory.TestHost.dll",
"tool"]`), or else a path or program name, which is the program alone. The tests' fakes are Factory.TestHost's
`claude`, `tool` and `signin` modes. A real job needs no PowerShell: gates run with no shell, and `FACTORY_GATE_SHELL`
only finishes jobs approved before that rule (see [Gate](#gate)). The one-time preview setup is Terraform
(`factory/infra/previews`), so the factory has no PowerShell.

**`factory runner`** starts the runner (`artifacts/bin/Factory.Runner/debug/Factory.Runner.dll` beside the
CLI's build, or `FACTORY_RUNNER`) and returns its exit code. Its run mode is `FACTORY_MODE` from the
environment, else `.env`, else `Factory:Mode` from its configuration; `factory runner` passes
`Factory:Mode=local`, this contract's default, and a runner started with no mode from any of them refuses
to start rather than default to a subscription. `factory runner --one` takes at most one job (or one canary and
then one job), then starts the runner again if `next` still returns a job, and exits (`exit one`): a deployed
factory's job execution ([Cloud mode](#cloud-mode-deployed)).

**`factory serve [--port <n>] [--state-dir <dir>] [--env-file <path>] [--watchdog-seconds <n>]
[--pr-sync-seconds <n>] [--require-signin]`** starts the dashboard server (`artifacts/bin/Factory.Server/debug/Factory.Server.dll`,
or `FACTORY_SERVER`) with those arguments and `--parent-pid` with its own PID; the server stops (releasing
`serve.lock`) within about a second of that process ending, so stopping `factory serve` never leaves an
orphaned server, and a reused PID with a different start time does not count as the parent. Started without
`--parent-pid` (the AppHost), it does not watch. Without `--port` it takes a free localhost port and prints it.
It keeps the [Dashboard API](#dashboard-api): static reads (`/state`, `/assets`, the page) are served
and `/api` reads concurrently, writes one at a time (Dashboard API, "Order"), and each write is one `factory` call. The AppHost
(`src/factory/Factory.AppHost`) runs the server on port 4317 and a runner, and passes `FACTORY_HOME`,
`FACTORY_ENV_FILE` (as `--env-file`), `FACTORY_MODE`, `FACTORY_FOUNDRY_RESOURCE` and `FACTORY_WORK` through
when they are set.

**`factory check file <path> [--heading <re>]... [--contains <text>]... [--matches <re>]...`** is a gate's file check
(see [Gate](#gate)), with `<path>` from the current directory: the file exists, has a Markdown heading (`#` to `######`
and a space) whose text matches each `--heading`, contains each `--contains` text, and has a line matching each
`--matches`, every comparison without case and each `<re>` a .NET regex. It prints nothing and exits 0, or prints one
`check failed: <path> <what>` line per failed check (`does not exist`, then nothing else; `has no heading matching
'<re>'`, `does not contain '<text>'`, `has no line matching '<re>'`) and exits 1. A usage error (no `file`, no path, an
unknown option, an option with no value, an invalid regex) prints `check refused: <reason>` and exits 2. It reads no
state and takes no board lock.

**`factory check flags [--flag <key>]...`** (spec 28) is a gate's check of the target's feature flags, from the
current directory (the clone's root). The manifest is `flags.json` there: a JSON array of flags, each an object with a
non-empty string `key` and a boolean `default` (template-projects' `description`, `owner` and `created` are not checked
here). A key is used in code when a file under the directory, outside `.git`, `bin`, `obj`, `node_modules` and `dist`,
with the extension `.cs`, `.razor`, `.ts` or `.tsx`, and not a test, has one of these calls with the key as a string
literal. A test is a file under a `test` or `tests` folder or a project folder ending in `Tests` after a dot
(`Api.Tests`, `Api.UnitTests`), or one named `*Tests.cs`, `*.test.ts(x)` or `*.spec.ts(x)`: a
test may read a key made up for it, and a key only tests read is still unused (template-projects found both). The calls (the
OpenFeature .NET and web SDKs, the React SDK and template-projects' `IFlagClient`):
`GetBooleanValueAsync("<key>"`, `GetBooleanValue("<key>"`, `getBooleanValue("<key>"`, `useBooleanFlagValue("<key>"`,
`IsEnabledAsync("<key>"` (a `'` quote too, spaces allowed after the `(`). A key built at run time is not seen, so a
flag read only that way is an orphan. It prints nothing and exits 0, or prints one `check failed: flags.json <what>` line per failed
check and exits 1: `is not valid JSON: <reason>` or `is not an array of flags` (then nothing else); `flag <n> has no
key` or `flag '<key>' has no boolean default` (n counted from 1); `has '<key>' more than once`; `has no '<key>', used in
<path>:<line>` (the first use, its path relative and with `/`); `has '<key>', used nowhere`; `has no '<key>', which
--flag names`. With no `flags.json` it prints `flags: no flags.json, nothing to check` and exits 0, unless a
`--flag` is given (`check failed: flags.json does not exist`, exit 1). A usage error (an unknown option, an
argument that is not an option, a `--flag` with no value) prints `check refused: <reason>` and exits 2. It reads no
state and takes no board lock.

**`factory check events [--event <type>]...`** (spec 29) is a gate's check of the target's integration events, from the
current directory (the clone's root). The document is `events/asyncapi.yaml` there, and each message under
`components.messages` is an event. It is not a whole AsyncAPI or JSON Schema validator: it checks what the template's
generator and the rules below rely on, and the build refuses what the generator cannot map. The generated contracts are
made on every build and never committed, so there is no stale copy to check for. It prints nothing and exits 0, or prints
one `check failed: events/asyncapi.yaml <what>` line per failed check and exits 1:
- `is not valid YAML: <reason>` or `is not an AsyncAPI 3 document` (then nothing else);
- for each message: `message '<name>' is not named <resource>.<past-tense>.v<n>`; `message '<name>' has no type, source and
  dataschema consts in headers.properties` (naming those missing); `message '<name>' has the type '<type>'` when its type is not its name;
  `declares the type '<type>' more than once`; `message '<name>' has no payload $ref`; `message '<name>': <path> does not
  exist`, `is not valid JSON: <reason>`, `is not an object schema with properties`, or `requires '<p>', which it does not declare`;
- `breaks '<type>': <change>; a breaking change is a new .v<n+1> message`, against the commit the branch
  left its base at (`git merge-base HEAD <base>`, the base being `factory/base` in a job's clone, else `origin/main`). The changes are `'<p>' was removed`, `'<p>' changed type`, `'<p>' is
  now required` (a new property or an old one) and `'<p>' is no longer required`. A property's type is everything in its
  schema but `title`, `description`, `examples`, `default` and `$comment`. A new optional property passes. With neither base, or no document there
  that can be read, nothing is compared;
- `'<type>' is written as a string in <path>:<line>; use CloudEventTypes` for a C# or Razor string literal that is exactly a
  declared type, in the files `check flags` scans (tests may write one out: they pin the wire);
- `has no '<type>', which --event names`.
A declared event whose generated record (`todo.completed.v1` is `TodoCompletedV1`) appears in none of those files is an
orphan: `check warning: events/asyncapi.yaml has '<type>', published and consumed nowhere`. An event the base has and this document does not is
`check warning: events/asyncapi.yaml no longer has '<type>'; nothing may still consume it`. A warning does not fail the check. With no
`events/asyncapi.yaml` it prints `events: no events/asyncapi.yaml, nothing to check` and exits 0, unless an `--event` is
given (`check failed: events/asyncapi.yaml does not exist`, exit 1). A usage error prints `check refused: <reason>` and
exits 2. It reads no state and takes no board lock.

**`factory scaffold-events`** (spec 29) is the scaffold command after `aspire-addon add events`: the template leaves
`include_events = false` in `IaC/envs/<env>.tfvars`, and the events app's precondition refuses to plan without it. From
the current directory (the scaffold's root), in every `IaC/envs/*.tfvars` it sets `include_events = true`: the line that
sets it is replaced, and a missing one is added at the end. The file keeps its line endings. It prints `scaffold-events:
<path> set` per file (the path relative, with `/`) and exits 0. It exits 2 with `scaffold-events refused: no
IaC/envs/*.tfvars here; run it in the scaffold's root after dotnet new`, or, for any argument, `scaffold-events refused:
usage: factory scaffold-events`. It reads no state and takes no board lock; run again, it changes nothing.

**`factory scaffold-hosting appservice-free`** (spec 28) is the last scaffold command of a target whose
[scaffold options](#targets) say `hosting: appservice-free`: the template sets hosting in `IaC/envs/<env>.tfvars`, not
through a `dotnet new` option. From the current directory (the scaffold's root), in every `IaC/envs/*.tfvars` it sets
`hosting = "appservice-free"` and `location = "westus2"` (App Service F1 quota is zero in centralus, eastus and
eastus2): each line that sets the variable is replaced, and a missing one is added at the end, after the comment
`# App Service F1 (factory scaffold-hosting): F1 quota is zero in centralus, eastus and eastus2.` when hosting is
added. The file keeps its line endings. It prints `scaffold-hosting: <path> set` per file (the path relative, with
`/`) and exits 0. With no `IaC/envs/*.tfvars` it prints `scaffold-hosting refused: no IaC/envs/*.tfvars here; run it in
the scaffold's root after dotnet new` and exits 2, as it does for any argument but `appservice-free`
(`scaffold-hosting refused: usage: factory scaffold-hosting appservice-free`). It reads no state and takes no board
lock; run again, it changes nothing.

**`factory scaffold-entra`** (spec 28 step 5i) is the scaffold command after `aspire-addon add auth`: a target with
auth plans its previews only with the previews' External tenant in `IaC/envs/ephemeral.tfvars` (J-050's first preview
failed without it; before, a human committed it after the bootstrap). From the current directory (the scaffold's root)
it sets `entra_external_tenant_id`, `entra_external_subdomain` and `entra_external_user_flow_id` in
`IaC/envs/ephemeral.tfvars` from `.env`'s `FACTORY_ENTRA_TENANT_ID`, `FACTORY_ENTRA_SUBDOMAIN` and
`FACTORY_ENTRA_USER_FLOW_ID` (`factory previews-env` writes them; an agent finds `.env` through `FACTORY_ENV_FILE`):
each line that sets one is removed, and the three are added at the end, after the comment
`# The previews' External tenant (factory scaffold-entra; factory/infra/previews: terraform output target_tfvars).`
when it is not already there. The file keeps its line endings. It prints `scaffold-entra: IaC/envs/ephemeral.tfvars set`
and exits 0. It exits 2 with `scaffold-entra refused: ` and `no IaC/envs/ephemeral.tfvars here; run it in the
scaffold's root after dotnet new`, `.env lacks FACTORY_ENTRA_TENANT_ID, FACTORY_ENTRA_SUBDOMAIN or
FACTORY_ENTRA_USER_FLOW_ID (factory previews-env writes them)`, or, for any argument, `usage: factory scaffold-entra`.
It reads no state and takes no board lock; run again, it changes nothing. The canary skips it: it writes the same
three ids from the same `.env` values itself, after its scaffold commands.

**`factory check telemetry <J-NNN>`** (spec 26) re-runs [deploy step 7b](#deploy), the telemetry proof, against the
job's live preview, by hand or for an agent: it reads the [preview's outputs](#deploy),
writes nothing to the board, and prints the step's lines, then `telemetry: pass`, `telemetry: miss: <why>` or
`telemetry: skipped: <reason>`. It exits 0 on a pass or a skip and 1 on a miss. A job with no preview (`deploy.status`
not `up`) is refused. `-Read <path>` (spec 27) proves a page the caller names instead of `trace_page_path`, with its
own resource (`trace_resource` goes with `trace_page_path` only) and miss read: how the SRE agent reads the job's own pages. A path without its leading `/` gets one
(`-Read notes` reads `/notes`, and `-Read .` reads `/`), which is how an agent writes it: Git Bash rewrites an argument starting with `/` into a
Windows path before the CLI sees it. A path that is a drive path (`C:/Program Files/Git/notes`) is refused: `check
telemetry refused: -Read '<path>' is a file path, not a page (Git Bash rewrites a leading /): write it without the
/, as -Read notes, or -Read . for the page at /`.

`-Event <type> -Writes <file>` (spec 29, C11) proves one integration event instead: the CLI makes the write that publishes it,
and the event's producer and consumer must share one trace. The agent never writes over HTTP itself. `<file>` is a JSON
array of 1 to 10 writes, sent in order: `{ "path": "/api/events/todos/{todoId}/complete", "method": "POST", "body": { } }`, where
`path` starts with `/api/` (the front end's way to the API), `method` is `POST` (the default), `PUT`, `PATCH` or `DELETE`,
`body` is optional JSON, and `{todoId}` is that top-level property of the latest answer that had one. The steps:
1. The read step runs as above (on `-Read`'s page, else `trace_page_path`), so the writes carry the signed-in user's
   authorization header. Then it sends the writes to the front end's origin, all under one new trace id. One that does not answer 2xx is a
   miss: `read step: write POST <path> answered <status>`.
2. Application Insights is polled, as step 7b does, for the spans of that trace whose `cloudevents.event_type` is `<type>`:
   `dependencies` are producers, `requests` are consumers. It passes when one of each has the same `cloudevents.event_id`, and
   prints `event: <type> <event id>: <producer role> -> <consumer role>`. Two consumer rows for one delivery (the Functions host
   and its worker) are not a fault.
3. At the deadline the miss says which end is absent: `no producer span for <type> in trace <id>`, or `no consumer span for
   <type> <event id> in trace <id>`, after a `row:` line per span seen.
The skips are step 7b's, so an app with no front end has no event proof. Either option without the other, a type that is not
`<name>.v<n>`, or a file that is missing or not of that shape is refused: `check telemetry refused: <reason>`.

**`factory query telemetry <J-NNN> -File <kql>`** (spec 27) runs the KQL in the file once against the job's
Application Insights (the preview's `application_insights_app_id` output), through the same `az rest` post to `/v1/apps/<id>/query`
as step 7b, and prints the rows as a JSON array of objects, one per row, keyed by column. It is read-only by
construction: it only ever posts to the query API. It writes nothing to the board. It exits 1 with `query failed:
<az's first line>` when `az` fails, and is refused (`query telemetry refused: ...`) for a job with no live preview, a
preview without `application_insights_app_id`, or a missing file.

**`factory probe dependency <J-NNN> [-Restore]`** (spec 27) is the SRE stage's advisory resiliency probe: how the
job's API behaves with its database gone. It is the only command an agent runs that writes to Azure, and it always puts
back what it changed. Against the job's live preview (refused otherwise, as `check telemetry` is), it:

1. finds the container app in the preview's `resource_group_name` whose secrets (`az containerapp secret list`)
   include `appdb-connection`, and saves that secret's `keyVaultUrl` and `identity` to `jobs/<id>/probe-secret.json`.
   With nothing changed, it prints `probe: skipped: <reason>` and exits 0 when `database_provider` is not `postgres` or
   `sqlserver` (a SQLite preview has no server to lose), no app has the secret, or the secret is not a Key Vault
   reference;
2. sets the secret to a connection string for TEST-NET-1 (`192.0.2.1`, never routable) in the provider's form
   (`postgres`: `Host=192.0.2.1;Port=5432;Database=probe;Username=probe;Password=probe;Timeout=5`; `sqlserver`:
   `Server=tcp:192.0.2.1,1433;Database=probe;User ID=probe;Password=probe;Connect Timeout=5;Encrypt=True`), and
   restarts the app's latest revision, then **waits for the restart to take over** (below);
3. runs the read step on `trace_page_path`, as deploy step 7b does, with `--seconds 60`, and records its lines and exit
   code: the API's behaviour with no database, which is what the SRE agent judges. If the restart never took over, it
   makes no read (`probe: no read: a replica from before the restart still serves`): the read would only reach the old
   replica, which still has its database (J-048);
4. **always** (a `finally`), sets the secret back to `keyvaultref:<keyVaultUrl>,identityref:<identity>`, restarts the
   revision again, waits for it to take over (a timeout is logged, not a failure), and runs the read step until it passes (the sign-in seconds), then deletes `probe-secret.json`.

**Waiting for a restart to take over.** `revision restart` returns before a new replica exists, and Container Apps
keeps the old one serving until the new one is ready (J-048: the read 10 s after the restart reached the old replica).
So after a restart the probe polls `az containerapp replica list -n <app> -g <rg> --revision <rev> -o json --only-show-errors` every
10 seconds, for up to 300, until every replica listed was created at or after the restart (`properties.createdTime`)
and is `Running` (`properties.runningState`); no replica at all (scaled to zero) also counts, as the next request
starts one with the new secret. It logs `settled: <n> replica(s) after <s>s`, or `unsettled: <n> replica(s) from
before the restart after 300s`. An `az` error on a poll (`replicas: az failed: <first line>`) or an answer that is not
a JSON array (`replicas: unreadable: <first line>`; without `--only-show-errors` the containerapp extension's warning
follows the JSON, J-048) is logged and the polling goes on.

It prints, and writes to `jobs/<id>/resilience-<round>.log`, a line per step (`app:`, `saved:`, `dead:`,
`restarted:`, `settled:`, `start: <iso>` for the agent's own queries, the read step's lines, `probe: read exited <n>`,
`restored:`), then `probe: done` and exits 0, whatever the read did: nothing it finds blocks the job. A restore that
fails (an `az` error, or the read step not passing again) prints `probe: restore failed: <why>`, keeps
`probe-secret.json`, and exits 2; in `sre`, that blocks the job with flag `environment` (the preview is broken until a
human runs `probe dependency <id> -Restore` or the next apply). `-Restore` runs step 4 alone from `probe-secret.json`
(`probe refused: no saved secret for <id>` without one). It never touches the shared platform's Postgres firewall.

**`factory idea [<owner/name> | I-NNN]`** is the CLI door to an idea (see [Ideas](#ideas)): an interactive
`claude --plugin-dir factory/plugin "/factory:idea <arg>"` session in this repo, with the CLI's folder first
on `PATH`. For a resumed idea it sets `FACTORY_IDEA`, so the spec-writer's hook events go to it. An existing
target is cloned with `clone-target` into `<work>\cli\<owner>-<name>` and passed as `--add-dir` and
`clone=<dir>`, and the clone is deleted when the session ends.
`factory idea <owner/name> --feature <k> [--epic <I-NNN>]` (spec 22, 32) starts feature `k` of a list epic on that
target: it runs `product` on the target's one `drafting` repo or epic idea (`--epic` names it when there are several,
and without it the command refuses and lists them), refuses when there is none, no feature `k`, or `k` already has an idea,
and passes `feature=<k> from=<I-NNN>` to `/factory:idea`, whose Confirm step runs `new-idea -From -Feature`. A new
target's `/factory:idea` grills to a product (the New repo idea) and stops at the bootstrap. An existing target's
grill that the human confirms as an epic (spec 32) runs `new-idea <name> -Target <repo> -Epic <file>` and stops there:
it writes no specs.

| Command | Used by |
| --- | --- |
| `new-idea <text> -Target <path> [-Scaffold <json> [-Product <file>]] [-Base <J-NNN>] [-From <I-NNN> -Feature <heading>] [-Epic <file>]` · `add-spec <ideaId> <file>` · `idea-done <ideaId> [-Failed -Reason]` · `idea-abandon <ideaId>` · `product <I-NNN>` · `prototype-approve <I-NNN>` (spec 30) · `edit-feature <I-NNN> -Feature <heading> (-File <path> \| -Delete)` | `/factory:idea`, the server (idea sessions, **Abandon**, the epic's page, a prototype's **Approve**) |
| `check-target <owner/name>` (prints `new` or `existing` from the GitHub API, or refuses as `new-idea` would) · `clone-target <owner/name> <dir> [-Base <J-NNN>]` (replaces `<dir>` with a `--depth 1` clone of `main`, or of `factory/<base>`) | the server (idea sessions), idea.ps1 |
| `list-repos` (prints a JSON array of the token user's own repos, `owner/name`, newest push first, at most 100) | the server (New idea) |
| `edit-spec <id> -File <path>` (`backlog`, or `blocked`: a human correcting the spec of a job that blocked on it, as J-053 did on a gate line that could never pass, then **Rework**. A blocked job's spec keeps its target, `edit-spec refused: <id> is blocked; its spec must keep the target <owner/name>`, and its gate gets approve's no-shell check, `edit-spec refused: <id>'s gate runs with no shell (contract, "Gate"): ...`) | the server |
| `approve <id>` | `/factory:idea` (on the human's yes), the server (human drag) |
| `rework <id> <note>` · `discard <id>` (both from `ready` or `blocked`; `discard` also from `backlog` and `canary`) · `merge <id>` · `purge [<id>...]` | the server (human drags, the blocked card's buttons, and **Clear**) |
| `gate-check <id> [<name>]` (runs the spec's gate commands, or the one named, in the job's work directory exactly as `gate` does, and records nothing on the board; prints the output and exits with the first non-zero code; see [Gate and merge](#gate-and-merge)) · `provenance <id>` (prints this round's template-sourced paths) | the builder, the reviewers, the approver, `/factory run` |
| `sync-prs` (moves each `ready` job whose PR was merged on GitHub to `done`; prints their ids) | the server (PR sync) |
| `next` (prints the next runnable approved id, or nothing; nothing while `FACTORY_MAX_JOBS` jobs are in Building, nor at all while any job is flagged `usage-limit`, since the limit holds for every job until that one is resumed; `next -NeedsCanary` prints `canary` while `canary.json` says `retry`) · `checkout <id>` (creates the GitHub repo if needed, then clones or reuses `<work>\jobs\<id>` on `factory/<id>`, fetches, and points `factory/base` at the base branch; prints the work directory. It builds on a `factory/<id>` already on GitHub only when the job has a PR, that is, when this board published it; otherwise the branch is another board's job of the same id, and checkout fails with `<owner/name> already has factory/<id>, which this board never published (another board's job?); delete or rename that branch, then approve the job again`, before anything is built or pushed) · `publish <id>` (`ready` or `blocked`: pushes `factory/<id>` and opens the job's PR if it has none; prints the PR url) · `set-cost <id> <usd> <ms>` | the runner |
| `skips <id>` (`build` and `review` only; see [Nothing to look at](#nothing-to-look-at)) | `/factory run` |
| `deep-review <id>` (`review` only, once per job; see [The deep review](#the-deep-review-spec-44)) | `/factory run` |
| `checklist ...` (see [The checklist](#the-checklist-spec-44)) | the server (the **Checklist** tab), the runner (`record`), a human |
| `set-stage <id> <to> [-By] [-Reason] [-Detail] [-File] [-Session]` · `set-review <id> <role> <state>` · `read-reviews <id>` · `read-sre <id>` (spec 27; see [The SRE stage](#the-sre-stage)) · `read-decision <id>` · `gate <id> [-Loop]` (`-Loop`: a red gate starts the next [pass](#passes) while one is left) | `/factory run` |
| `deploy <id>` (deploy only) · `deploy-log <id>` (prints the last failed attempt's log) · `deploy-fix <id> -File <diagnosis>` · `block <id> -Detail <line>` (both deploy only, after a failed attempt) | `/factory run`, the devops agent (`deploy-log` also the approver) |
| `redeploy <id>` (`blocked` from `deploy`, or `ready` from `deploy` before `blocked` existed: back to Approved with `resume: deploy` and a fresh attempt budget once the cause is fixed; the runner resumes it at deploy) | the server (**Retry deploy**), a human |
| `resume <id> [-By watchdog]` (`ready` or `blocked` with flag `usage-limit`: back to Approved, to continue its claude session in the stage it stopped in) | the server (**Resume**, and its watchdog after `resetsAt`), a human |
| `canary [-Force] [-Full] [-Retry] [-Due]` (see [Canary](#canary)) | the runner (a queued retry), the server (**Run canary**; `-Due` for the due chip), a human; `deploy` runs the same in process |
| `destroy <id>` (any stage; a no-op without a preview) · `qa-login <id>` (prints the preview's QA user and password) | the server (**Tear down**, **QA login**), and `merge`/`discard` |
| `check telemetry <id> [-Read <path>] [-Event <type> -Writes <file>]` (re-runs [deploy step 7b](#deploy) against the job's live preview, writing nothing to the board; see `factory check telemetry` above) · `query telemetry <id> -File <kql>` (one read-only query of its Application Insights) · `probe dependency <id> [-Restore]` (the advisory dependency probe; see above) | a human, the SRE agent (spec 27) |
| `screens <id> [-Local] -File <json>` (spec 38; `-Local`, spec 43: the job's app started on this machine in place of the preview, for a job in `review`; see [The app before the deploy](#the-app-before-the-deploy)): signs in to the live preview as the QA user and takes each screen of the file ([The SRE stage](#the-sre-stage)) there and in the job's prototype, into `round-<n>/screens/`; prints `screen: <path>` for each picture and `problem: <name> <side>: <why>` for a step it could not take (the picture is taken all the same). It writes nothing to the board. Refused without a prototype, a live preview with a front end, or a well-formed file; exit 1 when the sign-in fails | the ui-reviewer |
| `platform status\|start\|sleep` (see [The platform](#the-platform)) | the server (the platform chip), `deploy` and `canary` (start), a human |
| `sweep` · `canary-destroy` (see [Deploy](#deploy) and [Canary](#canary)) | the server at startup and the runner when it drains; `canary` and `sweep` start `canary-destroy` |
| `event <json \| -Job -Idea -Kind -Agent>`, or `event` alone: a `SubagentStart` / `SubagentStop` hook payload on stdin, which appends `agent-start` or `agent-stop` for `FACTORY_JOB` (else `FACTORY_IDEA`; neither set, nothing), the plugin's `factory:` prefix stripped and an empty `agent_type` (Claude Code's internal agents) skipped; `agent-start` adds `agentId` and `transcript` (`<transcript_path without .jsonl>/subagents/agent-<agent_id>.jsonl`). The hook form prints nothing and always exits 0, so a hook never breaks a session | the plugin's hooks |
| `eval <id> -File <path> [-By factory -Cost <usd>]` | the runner (`-By factory`), or a human session evaluating a finished job (see [Evaluations](#evaluations)) |
| `next -Eval` (prints the job whose evaluation is due, or nothing) · `next -Proposal` (the issue whose proposal is) · `eval-mark <id> running\|failed\|limited` | the runner, the server's watchdog (see [Evaluations](#the-factorys-evaluation-spec-36)) |
| `feedback <id> -File <path>` | the server (the human's feedback on an evaluation) |
| `issue ...` | the runner, the server, a person (see [Issues](#issues-spec-46)) |
| `status [-Json]` | anyone |
| `state-migrate` (`azure` only: uploads everything in `FACTORY_HOME` that is not already in the container, then writes `.sync.json`; refuses when the container already has a `board.json` newer than the local one) · `state-pull [<prefix>]` (pulls the container, or one prefix such as `jobs/J-019/`) · `prune` (runs the cap now and prints `<used> of <cap> bytes`); both run while files are shared (`azure`, or `sql` with `FACTORY_BLOB_URL`), and refuse otherwise with `FACTORY_STATE shares no files (azure, or sql with FACTORY_BLOB_URL)` | a human; the server (`state-pull jobs/<id>/` when a job is opened) |
| `state-import [-Azure]` (`sqlite` or `sql` only: the one-time move of `board.json` and `events.jsonl`, or with `-Azure` the container's, into an empty database; see [Database](#database-sqlite-and-sql)) | a human |
| `allow-ip` (`azure` only: adds this machine's public IP to `FACTORY_STORAGE_ACCOUNT`'s firewall through `az storage account network-rule add`, and removes the IP it added last time, recorded in `%LOCALAPPDATA%\ai-factory\allowed-ip.txt`) | a human, after the public IP changes |

`read-reviews` and `read-decision` exit 2 when a verdict line is missing or malformed; the job
does not move. `set-stage` only performs `approved → build`, `build → review` and
`Building → ready -Reason escalated`, which it turns into `→ blocked` for a deployable job outside
`approve` and `gate`; every other transition has its own command.

Overrides, for tests: `$env:FACTORY_GATE_CMDS` (JSON `[{ "name", "cmd" }]`; wins over the spec's
`## Gate` and runs by the same rule, so tests can use `git --version` to pass and `git no-such-command` to fail),
`$env:FACTORY_WORK` (the work root), `$env:FACTORY_ENV_FILE` (the `.env` holding the GitHub settings) and
`$env:FACTORY_REPO` (this repo's main checkout). For [Deploy](#deploy):
`$env:FACTORY_AZ_CMD` (a program and its leading arguments in place of `az`; see
[Implementations](#implementations)), `$env:FACTORY_DEPLOY_POLL_SECONDS` (default 15) and
`$env:FACTORY_DEPLOY_TIMEOUT_MINUTES` (default 60).

## Agents

| Agent | Model | Reads | Writes |
| --- | --- | --- | --- |
| spec-writer | opus | idea.md, brief.md, the target repo | ideas/<id>/spec-1.md .. spec-N.md (N ≤ 5) |
| builder | opus | spec.md, previous round's reviews, rework note, deploy-fix diagnosis; for a `- Design:` line, the job's `prototype/` or the template workspace's `aspire-starter:frontend-design` skill (spec 30) | source on the job branch, round-n/build.md |
| security-reviewer | opus | spec.md, the diff, build.md | round-n/review-security.md |
| code-reviewer | sonnet | same | round-n/review-code.md |
| (deep-reviewer) | sonnet | not an agent of the plugin: the claude `deep-review` starts (spec 44); the diff, spec.md, the checklist | nothing; the CLI writes round-n/review-deep.md |
| ux-reviewer | sonnet | same | round-n/review-ux.md |
| ui-reviewer | sonnet | same + the target's docs/DESIGN.md, if any, and the job's `prototype/`; for a `- Design:` line, `CHANGES` when build.md has no `## Design` or the screens leave the prototype (spec 30). A second pass in the SRE stage compares the live preview with the prototype (`screens`; spec 38), and before the deploy it uses the app on this machine (`screens -Local`; spec 43) | round-n/review-ui.md, round-n/review-ui-preview.md |
| devops | sonnet | spec.md, the diff, build.md, `deploy-<a>.log`; loads the template workspace's `aspire-starter:deploy-app` skill | `IaC/` and `.github/workflows/` on the job branch, round-n/deploy.md, round-n/deploy-fix.md (the diagnosis it hands `deploy-fix`) |
| sre | sonnet | spec.md, the round's build.md, the diff, `deploy-<a>.log`, `telemetry-<a>.log` and `flags-<a>.log`; reads the job's own pages live with `check telemetry -Read`, queries with `query telemetry` (and, behind a `- Flag:`, finds the flag's evaluation; spec 28), runs `probe dependency`; Bash limited to those and read-only `az containerapp show` / `logs show` | round-n/sre.md |
| approver | opus | spec.md, every build.md, review, deploy.md and sre.md in the job; smoke-tests the preview | decision.md |
| evaluator | opus | after the merge, on its own: the job folder, the idea's folder, `eval-facts.json`, `merged.diff`; Read, Grep, Glob and Write only (spec 36) | eval.md |
| issue-fixer | opus | when a person asks for a fix: `facts.json` and a clone of the repo that gets it, with its history; Read, Grep, Glob, Write, and Bash for `git log`, `show` and `blame` only (spec 46) | proposal.md, spec.md |

Every agent works in the job's work directory and follows the target's `CLAUDE.md`, if it has one.
Its author pass runs `terraform init -backend=false -lockfile=readonly` (spec 38), so checking the infrastructure never edits
`IaC/.terraform.lock.hcl`. When that stops with `Provider dependency changes detected`, the lock file is out of step with the
configuration: the agent runs it once without the flag and commits the lock file, so the clone stays clean either way.
The devops agent runs twice per round, unless the job has no preview ([skips](#nothing-to-look-at)): after the builder (author: `aspire-addon infra adopt` /
`infra check`, so the reviewers see the infrastructure the round needs), and in `deploy` (operate:
`factory deploy`, and on a failure `deploy-log` and a diagnosis; see [Deploy](#deploy)). It edits
the target's `IaC/` and workflows, never this repo's, and never the app's source: a fault in the app
goes back to the builder.
Reviewers inspect the diff (`git diff main...HEAD`) and re-run the spec's Gate commands themselves,
through `factory gate-check <id> [<name>]`, never by typing the command. They treat `build.md`'s
claims as claims, not as evidence. The builder runs `gate-check` before it hands on. A gate command
that the builder could not run, or that `gate-check` reports red, means the builder must not hand
on: J-022's round-10 builder shipped a `terraform test` run it could not execute, and the gate
failed it.

The builder keeps the telemetry proof's read working (deploy step 7b): when its change makes the page at
`trace_page_path` call a different `/api/` resource (a feature that takes over the page, even behind a flag, since
previews turn every flag on), that resource answers `<path>/0` with a 404 that logs at Information inside an entity
scope (`entity.type`, `entity.id` the id asked for), as the template's `GET /<resource>/{id}` does. J-051 put a list
with no `/{id}` route on `/apps`: its miss read was a routing 404 with no log, and the preview failed twice.

The page and its resource are two outputs in the target's `IaC/outputs.tf`, `trace_page_path` and `trace_resource` (spec 42). A spec
that moves or removes the page, or changes what it reads, lists `IaC/outputs.tf` in Scope: In, and the builder sets both. J-068 moved its
tasks to `/` with `IaC/**` out of scope, so no agent could keep the read working. Before the deploy, `aspire-addon infra check` reports
a `trace_page_path` that no front-end route answers.

## Gate and merge

`factory gate <id>` runs the gate commands in the job's work directory on `factory/<id>`, in
order (cloning it again first if it is gone). It writes the output to `gate.log` and records the exit
codes and the branch head `sha`. The commands come from `$env:FACTORY_GATE_CMDS` if set, else from
the spec's `## Gate`.

**`factory gate-check <id> [<name>]`** is the same run for agents, so the agents check exactly
what the gate will check. The headless allowlist's prefix rules cannot match a compound gate command
(`Set-Location IaC; terraform init ...; terraform test ...`), and the `factory *` rule
already lets agents call it. It differs from `gate` in four ways:
- It takes a job in `build`, `review`, `deploy` or `approve`.
- It never changes `gate`, the stage or the flag, and appends no event.
- It holds `jobs/<id>/gate-check.lock` while it runs, so the four parallel reviewers do not run
  `dotnet build` in one work directory at once. A second caller waits for the lock, up to
  `$env:FACTORY_GATE_CHECK_WAIT_MINUTES` (default 20).
- It caches each command's exit code and output in `gate-check.json` by (head sha, name). A repeat
  call on the same head prints the cached result, marked `(cached at <sha>)`, and does not re-run.
  A dirty work tree is never cached.

`factory publish <id>` (job in `ready`) pushes `factory/<id>` from the work directory to the
target and opens a pull request into `main` titled `<id>: <title>`, unless the job already has an
open one; it records `pr` and appends a `note` event. The runner calls it whenever a pass leaves the
job in `ready`, so the human can read the diff on GitHub. A rework pushes to the same branch, which
updates the same PR.

**Merged on GitHub.** The human may accept the job by merging its PR on GitHub instead of dragging to
Done. That merge is the acceptance, so the factory records it rather than refusing it:
`factory merge <id>` first asks GitHub for the job's PR, and if it is merged, does step 4 below
with the PR's `merge_commit_sha` and merges nothing. It appends a `note` event "PR #N merged on
GitHub", adding "at <head>, not the gated <sha>" when the merged head is not the gated one. That is
noted, not refused, because the code is already in `main`. `factory sync-prs` does the same for
every `ready` job with a PR that GitHub reports merged, and prints each one's id. The dashboard runs it
(see [Watchdog](#runner)).

`factory merge <id>` otherwise runs in the job's work directory, after `git fetch origin`:

- **Never built (spec 38).** It refuses a job flagged `escalated`, `decision` or `usage-limit` whose `history` never went from `build` to
  `review`: `merge refused: <id> was never built (<the flag's detail>); Rework it`. No gate runs, and the job keeps its flag,
  so the card still names the first cause (J-061's "GitHub 502" was replaced by `gate-failed`).

0. It refuses a branch with no commits beyond `origin/main` (`merge-blocked`, "nothing to merge"),
   and a work directory with uncommitted changes (`merge-blocked`, naming the paths), since they
   would not be in the PR.
   Then the re-check (spec 31): when `origin/main` has commits the branch does not, it merges `origin/main` into
   `factory/<id>` in the work directory, so the gate below runs on the two together. A conflict is undone
   (`git merge --abort`) and leaves the job in `ready` with flag `merge-blocked`, naming the files; the human reworks it, and
   the builder's first step resolves it.
1. If no all-zero gate is recorded for the current head sha of `factory/<id>` (a re-check always moves it), it runs `gate`
   first. If `main` moved again while that gate ran, the merge is refused (`merge-blocked`, "main moved while the gate ran;
   merge again"). A red gate leaves the job in `ready` with flag `gate-failed`. A human can overrule a
   reviewer flag by dragging to Done, but cannot skip the gate.
2. It runs `publish` (push, and the PR if there is none yet).
3. It merges the PR through the API with `merge_method: merge` and `sha` set to the gated head, so
   GitHub refuses it if the branch moved. GitHub works out whether a PR can merge in the background after each push, and
   answers 405 until it has (J-065, right after a re-check): while the PR's `mergeable` is null the merge waits, up to
   60 s with the board lock released, then asks once more. A refusal (a conflict, branch protection, a moved head)
   leaves the job in `ready` with flag `merge-blocked` and GitHub's message as the detail.
4. On success it deletes the branch `factory/<id>` on GitHub, fetches the merge commit to fill
   `merged`, moves the job to `done`, appends a `merge` event, and deletes the work directory. A
   work directory it cannot delete (a locked file) is a `note` event, never a failed merge; `purge`
   tries again.

`factory discard <id>` closes the job's open PR, deletes `factory/<id>` on GitHub if it was
pushed, and deletes the work directory.

### Stacked jobs

A job can build on another job's work before that work is merged: a fix found while reviewing a
`ready` job, or a follow-up to it. The idea session's **base** names that job, and the idea's jobs
are **stacked** on it (`base` on the idea and on each job).

- **A base** is a job on the same target that is not `done` or `discarded` and has a PR. `new-idea
  -Base` and `clone-target -Base` refuse anything else (`base refused: <why>`). A new target cannot
  have one.
- **`checkout`** starts a new `factory/<id>` from `origin/factory/<base>` while the base is unmerged,
  and from `origin/main` once the base is `done` (its commits are in `main` by then).
- **`publish`** opens the PR into `factory/<base>` while the base is unmerged, so the PR shows only
  this job's diff; otherwise into `main`.
- **`merge`** refuses while the base is not `done` (`merge refused: J-021 is stacked on J-020; merge
  J-020 first`). If the PR still points at `factory/<base>`, it is retargeted to `main` first.
- **Merging the base** (step 4 of `merge`, and a merge recorded from GitHub) retargets the open PR
  of every job stacked on it to `main` before deleting `factory/<base>`, because GitHub closes a PR
  whose base branch is deleted. Merges are merge commits, so the retargeted PR still shows only its
  own diff.
- **`discard`** refuses a job that has live stacked jobs (not `done` or `discarded`): discard those
  first, or merge the base.
- A rework of the base does not move a stacked job. It stays on the head it branched from, and a
  conflict shows up as `merge-blocked` when it merges.

## Deploy

Between review and approve, every job's branch is deployed to an **ephemeral preview** in Azure:
environment `j<NNN>` (the job id, e.g. `j012`), resource group `rg-<project>-j012`, Terraform state
`<repo name>/j012.tfstate` in the state account's `previews` container. The approver smoke-tests it,
and the human QAs it from Ready for review. Production is never deployed: the target's
`IaC/guards.tf` refuses it, and the locked workflow accepts only `j<NNN>` (dev and staging have no route
yet, roadmap spec 34).

**On or off.** Deploys are on when `.env` has `FACTORY_DEPLOYS=on` (any other value, or none, is off). Off, `read-reviews`
moves an all-PASS job straight to `approve` and appends a `note` event "deploy skipped: deploys are off (FACTORY_DEPLOYS in
.env)". On, every job deploys; a target with no `IaC/` gets it from the devops agent's author pass. A job is **deployable**
when deploys are on and it is not a bootstrap.

**Nothing to preview.** A target whose job clone has neither `IaC/` nor `.aspirestarter.json` (a plain
console app or library) has nothing the author pass can deploy. With deploys on, `read-reviews` moves
its all-PASS job straight to `approve` and appends a `note` event "deploy skipped: the target has no
IaC/ and no .aspirestarter.json (nothing to preview)". A job on `FACTORY_TEMPLATES_REPO` skips it too: the templates
have no preview of their own ([Issues](#issues-spec-46)).

**Settings** (`.env`, read like a secret: into a local variable, never into the environment of
anything but the one child process that needs it, never logged):

| Key | What |
| --- | --- |
| `FACTORY_DEPLOYS` | `on` turns deploys on |
| `AZURE_GH_CLIENT_ID` · `AZURE_TENANT_ID` · `AZURE_SUBSCRIPTION_ID` | the app registration GitHub Actions signs in as (OIDC), for image builds and schema steps |
| `TF_STATE_ACCOUNT` | the storage account that holds previews' Terraform state (container `previews`) |
| `AZURE_APPLY_CLIENT_ID` | the apply identity, which the locked workflow signs in as |
| `TF_PLATFORM` · `TF_DEPLOYER_OBJECT_ID` | the Terraform variables `platform` (an HCL object, on one line) and `deployer_object_id`, given to every preview |
| `ENTRA_APPLY_CLIENT_ID` | the app a preview's Terraform signs in to the External ID tenant as |
| `FACTORY_PLATFORM_SERVER_ID` | the resource id of the shared platform's Postgres server (`psql-factory-<suffix>` in `rg-factory-platform`), which [`platform`](#the-platform) starts and stops; `previews-env` writes it (spec 24) |

**One-time setup** is Terraform, applied by a human (`docs/DEPLOY.md`), never by `factory`: `factory/infra/previews`
holds the Azure identities, their roles and federated credentials, the External tenant's user flow and app, the shared
platform and the budget, with its state in the state account's `roots` container. It runs under the human's `az login`, and
adopts what an earlier setup made through `import` blocks. The External tenant itself is made by hand.

**Terraform state and the apply identity** (roadmap spec 34) are `factory/infra/tfstate`, applied by a human first, under
their own `az login`: one storage account (Entra sign-in only, versioned, locked against deletion) with the container
`previews` for targets' state and `roots` for the hand-applied roots' own, and the Entra app that runs previews'
`terraform apply` and `destroy`. Azure trusts that app only from the locked workflow
(`kamabery/ai-factory/.github/workflows/preview-terraform.yml` on `main`), called from a repo of the same GitHub owner.
It is Contributor on the subscription, can grant and remove only the data roles the templates use, and has no role on `roots`.

**The locked workflow** runs every `terraform` command a preview needs, for a target's `deploy.yml` (`registry`, `apply`,
`outputs`) and `destroy.yml` (`destroy`). It takes nothing from its caller on trust: the state file's name comes from the calling
repo, the environment must be `j<NNN>`, and Terraform that would run a program is refused. It reads the calling repo's own
variables (deploy step 3). After a clean destroy it deletes the state file.

**A preview's outputs** are read from its state file, `<repo name>/<env>.tfstate` in `previews`, with `az storage blob download
--auth-mode login`. No such file means the preview does not exist. A sensitive output is read only when it is the one asked
for (`qa_password`). The reader needs Storage Blob Data Reader on that container: locally the human's `az login` has it, and
a deployed factory's managed identity is granted it (`factory/infra/cloud`).

**`factory previews-env [--from <file>]`** copies that setup's results into `.env`. It reads the `dotenv` output of
`terraform -chdir=<factory root>/factory/infra/previews output -json` (or of the JSON in `<file>`, in the same shape):
a map of setting to value. Each of `AZURE_GH_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`,
`TF_STATE_ACCOUNT`, `AZURE_APPLY_CLIENT_ID`, `TF_PLATFORM`, `TF_DEPLOYER_OBJECT_ID`, `FACTORY_PLATFORM_SERVER_ID`,
`ENTRA_APPLY_CLIENT_ID`, `FACTORY_ENTRA_TENANT_ID`, `FACTORY_ENTRA_SUBDOMAIN` and
`FACTORY_ENTRA_USER_FLOW_ID` in the map is
written by init's rule (the live line, else a commented-out one, else appended) and printed `<NAME>: set` or
`<NAME>: unchanged`; any other name is ignored. It never writes `FACTORY_DEPLOYS`, so it never turns deploys on. With no
`dotenv` output, or output that is not JSON, it refuses with `previews-env refused: <why>; run terraform apply in
factory/infra/previews first` and exits 1, changing nothing.

**`factory deploy <id>`** (job in `deploy`), in order; any step's failure is a failed attempt:

0. A bootstrap job never deploys: GitHub dispatches only workflows on the default branch, and the
   bootstrap is what puts `deploy.yml` there. `deploy` moves it to `approve` with a `note`, whatever
   its attempts, and does nothing else, except that a `deploy` record left by earlier attempts is
   set to `status: down` (no preview), so the card stops showing a stale failure. Its first feature
   job is the first preview.
0a. A target still on HCP Terraform is not deployed. When the clone's `deploy.yml` does not call the locked workflow
   (`preview-terraform.yml@`), or GitHub answers 404 for the target's `destroy.yml` (`GET
   /repos/<t>/actions/workflows/destroy.yml`: it dispatches only what is on the default branch), `deploy` uses up no attempt,
   moves the job to `blocked` with flag `environment` and the detail `<target> still deploys through HCP Terraform: run
   aspire-addon infra adopt in it and merge that to main (docs/DEPLOY.md, "Moving a target off HCP Terraform")`, and exits 1.
0b. When the preview is `destroying` and that destroy started less than 90 minutes ago, `deploy` waits for it, with the board
   lock released: `sweep` may have just taken an expired preview.
0c. Runs the [canary](#canary) first when "When one runs", case 1, says so. No attempt is counted for it.
1. Refuses when `deploy.attempts` is already 5. Increments `attempts`, sets `status: applying`.
   **Wake (spec 24):** when [`platform status`](#the-platform) is not `awake`, it sets `status: waking` instead,
   runs `platform start` within the attempt, and then sets `status: applying`. A start that fails is a failed attempt (step 9). A `status` of `waking`, like
   `applying`, means the last attempt's process died, and is resumed.
   When `status` is already `applying`, the last attempt's process died before recording a result
   (the caller's shell timed out; a full apply takes about an hour), and this call **resumes that
   attempt**: no refusal, no increment. A resumed attempt takes the newest `deploy.yml` run of the
   pushed head even when that run has finished (it finished after the process waiting on it died,
   J-023), and dispatches a run only when there is none.
2. Pushes `factory/<id>` (as `publish` does, without the PR).
3. GitHub, first, so a missing permission fails before anything is dispatched: ensures the
   environment `preview` and its variables `AZURE_CLIENT_ID` (`AZURE_GH_CLIENT_ID`), `AZURE_TENANT_ID` and
   `AZURE_SUBSCRIPTION_ID`, which the build signs in with; and the repo variables `TF_STATE_ACCOUNT`,
   `AZURE_APPLY_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `TF_PLATFORM`, `TF_DEPLOYER_OBJECT_ID` and, when
   `.env` has it, `ENTRA_APPLY_CLIENT_ID`, which the locked workflow reads. (They are the repo's and not the environment's,
   because a job that calls a reusable workflow cannot name an environment.) Any other missing one is a failed attempt, naming it.
   Azure: ensures the federated credential `preview-<owner>-<name>` on `AZURE_GH_CLIENT_ID`
   (`az ad app federated-credential`, under the human's own `az login`; in a deployed factory, the managed identity's,
which owns that app and holds Graph's `Application.ReadWrite.OwnedBy`, so it can change that app and no other) for the subject GitHub
   presents: `<prefix>:environment:preview`, where `<prefix>` is the repo's `sub_claim_prefix` from
   `GET /repos/<t>/actions/oidc/customization/sub` when it has `use_immutable_subject` (the
   default for new repos: `repo:<owner>@<id>/<name>@<id>`), else `repo:<owner>/<name>`. A
   credential of that name with another subject is updated in place.
4. Records `destroyAt`, 24 hours ahead, whether the attempt then passes or fails: `sweep` destroys the preview after it.
5. Dispatches `.github/workflows/deploy.yml` on `factory/<id>` with `environment = j<NNN>`, finds
   that run (the first newer than every run the branch listed before the dispatch), and polls it until it completes or
   the timeout passes. A list before the dispatch that does not answer 200 fails the attempt, and nothing is
   dispatched: read as no runs, it made an old finished run "that run" (canary 45, which then looked for outputs of a
   preview that had never applied). A run on that branch for the
   same head sha that has not completed is polled instead, and nothing is dispatched.
   When the preview was `up` before this attempt and the branch's `deploy.yml` declares a `since`
   input, the dispatch also passes `since = <deploy.sha>`, the head that preview was applied at.
   The workflow uses it to deploy only the front end when nothing outside `src/ui/` changed since
   then (Phase 6, J-022 lessons plan). Otherwise `since` is not sent: GitHub refuses a dispatch
   with an input the workflow does not declare.
6. Applied: reads the preview's outputs - `react_url` or `blazor_web_url` as `urls.frontend`,
   `api_url` as `urls.api`, and as `urls.health` the address a browser reaches `/health` by:
   `<react_url>/api/health` when there is a React front end, else `<api_url>/health`. React's Static
   Web App links the API as its backend, which puts the API behind the Static Web App's own auth, so
   `<api_url>` itself answers 401 to anything else.
   When the preview has a `telemetry_workbook_url` output, it is kept as `urls.workbook`, the
   dashboard's Open observability button.
   Under the template's `appservice-free` hosting (App Service F1, set in `IaC/envs/<env>.tfvars`), `react_url` and
   `blazor_web_url` equal `api_url`: the API serves the UI from its `wwwroot`, so `urls.frontend` is the API's root.
6a. Flags (spec 28): the factory registers the job's flags in the preview's flag store. **The factory writes the rows
   itself**, with `az`, and never runs the job's own `flags register` verb: that is the job's code, and it would run
   with the factory's Azure credential. When the clone has no `flags.json`, the step does nothing and logs `flags:
   skipped: no flags.json`. The store is the `flags_table` object in the clone's `IaC/envs/ephemeral.tfvars` (its
   `storage_account_id` and `name`), the file the preview's own apply reads, so the API reads the table registered here.
   With no `flags_table` there (absent, `null` or commented out), the step logs `flags: skipped: no flags_table in
   IaC/envs/ephemeral.tfvars` and passes, and the attempt's pass appends a `note` event, `flags register skipped: no
   flag store (no flags_table in IaC/envs/ephemeral.tfvars)`. It never fails the attempt.
   With a store, for each flag in `flags.json` and each environment of `preview`, `dev`, `staging` and `prod`, the row
   (`PartitionKey` the environment, `RowKey` the key, `Enabled` a boolean: `true` on `preview`, the flag's `default`
   elsewhere) is added with `az storage entity insert --auth-mode login --account-name <account> --table-name <name>
   --entity PartitionKey=<env> RowKey=<key> Enabled=<true|false> Enabled@odata.type=Edm.Boolean --if-exists fail
   --only-show-errors --output none`, where `<account>` is the last segment of `storage_account_id`. An answer of
   `EntityAlreadyExists`, or `The specified entity already exists` (the az CLI prints only that, J-051), keeps the row's `Enabled` as it is: a value a human set survives. A flag with a non-empty
   string `description` in `flags.json` also carries it (flagboard shows it, spec 28 step 5g): the insert adds
   `Description=<description>`, and a kept row gets it with `az storage entity merge --auth-mode login --account-name
   <account> --table-name <name> --entity PartitionKey=<env> RowKey=<key> Description=<description> --only-show-errors
   --output none`, which writes only that column, so the description follows the manifest and `Enabled` is never
   touched. These are the rows template A's `FlagRegistrar` writes (a `j<NNN>` preview reads `preview`). Each row logs `flags: added <env>/<key> = <value>` or
   `flags: kept <env>/<key>`, then `flags: <added> added, <kept> kept in <name>`. A `flags.json` that does not parse,
   or any other `az` error, fails the attempt, and `deploy-<a>.log` ends with a `## Flags` section (`Error: flags:
   <why>` and the lines so far). A pass or a skip leaves the lines in `jobs/<id>/flags-<a>.log`.
   `az` runs as the factory's own identity (locally the human's `az login`, in a deployed factory its managed
   identity), which needs Storage Table Data Contributor on that table; flagboard's Terraform grants it (spec 28 step
   5). No agent holds that credential.
7. Smoke: `GET <urls.health>` and, when there is one, `GET <urls.frontend>` must both answer
   200. A freshly started container can take a while, so each is retried every 10 seconds for up to
   `$env:FACTORY_SMOKE_SECONDS` (default 300), and each request is allowed 90 seconds: an App Service F1 app's first
   request after a start takes 35-45 s (template B's spike). The front end is requested with `Accept: text/html`, as a
   browser's navigation is: under `appservice-free` the API answers its root with the UI only for an HTML navigation,
   and 404 otherwise. A probe that never answers 200 is a failed attempt,
   and `deploy-<a>.log` ends with a `## Smoke` section: each url, its last status, how long it took,
   its `Server` header and the start of its body. A pass leaves the same lines in
   `jobs/<id>/smoke-<a>.log`. (The templates map `/health` in every environment, not only in
   Development, and serve every route with and without the `/api` prefix.) An idle preview scales to
   zero, and the first request through its Static Web App then answers 500 `Backend call failure`
   after about 45 s, so an agent checking a preview retries too.
7a. Sign-in smoke, when the preview outputs `qa_user` and `qa_password` (the auth add-on's, the
   ones `qa-login` reads) and there is a front end. `factory/scripts/signin-smoke.mjs` (Playwright,
   headless Chromium) opens `<urls.frontend>`, clicks the header's **Sign in** (a page may have a button of that name too; spec
   38), completes the identity
   provider's form as the QA user (Entra External ID: email, then password; Keycloak: username and
   password), and passes when the browser is back on the front end's origin with the header showing
   **Sign out** and the app's own `GET /api/me` (which it sends with the access token; `/api/me` is
   `[SignInRequired]`, so a request without one answers 401) answering 200. The password is passed to the
   child on stdin, never as an argument or in the log. `AADSTS9002326` is Entra still replicating a
   new app's SPA client type, which took about 90 s on J-025, so the whole smoke is retried, up to five
   tries, `$env:FACTORY_SIGNIN_RETRY_SECONDS` apart (default 30). Any other error page on the way (an `AADSTS` code,
   an `error=` on the redirect, a timeout of `$env:FACTORY_SIGNIN_SECONDS`, default 120) is a failed
   attempt, as are five of those. `deploy-<a>.log` then ends with a `## Sign-in smoke` section: each step reached, the
   final url without its query, the page's error text, the browser's console errors (`console:`) and each request that failed or
   answered 400 or more (`failed: <method> <address without its query> <status>`; spec 38), and a screenshot path under
   `jobs/<id>/`. No line holds a token, a query or the password.
   A pass leaves evidence too: `jobs/<id>/signin/smoke-<a>.log` holds the steps (never the
   password), and the smoke saves a screenshot of the signed-in page under `jobs/<id>/signin/`.
   The smoke runs on every apply, not only when auth changed: J-022's sign-in worked on the round-8
   preview and broke on a later apply, which cleared the app's identifier URI. `$env:FACTORY_SIGNIN_CMD`
   replaces the script in tests.
7b. Telemetry proof (spec 26), when the preview outputs `application_insights_app_id` and `trace_page_path` and
   there is a front end; otherwise `## Telemetry` says `skipped: no <output>` (or `skipped: no front end`) and the
   step passes. It proves the Azure wiring only (the connection string, the exporter and ingestion; the template's
   AppHost test proves the spans at build time): the read step runs `signin-smoke.mjs` with `--read <trace_page_path>`,
   signed in as the QA user when there is one, which loads `<urls.frontend><trace_page_path>` and waits for the
   browser's `/api/` call for the page's resource (a path containing `<resource>`, without case) to answer 200.
   `<resource>` is the preview's `trace_resource` output (spec 42), passed on as `--resource`, else the last segment of
   `trace_page_path`. An app whose trace page is `/` needs `trace_resource`: with neither, the step is a miss before anything runs,
   `trace_page_path / names no API resource: set the trace_resource output in IaC/outputs.tf to the one the page reads`. A
   `trace_resource` that is not one path segment (letters, digits, `-` and `_`) is a miss too; other `/api/` calls (`/api/auth/config`, `/api/me`) do not count. A
   server-rendered front end, whose browser asks for no `/api/` call at all, passes on the page's own 200. A call asked
   for but not yet answered is waited for, up to the sign-in seconds, never taken for none: an API scaling from zero can
   take longer than 15 seconds to answer (J-046). The page load itself is also allowed what is left of the sign-in
   seconds (default 120), so an App Service F1 app's first request (35-45 s) fits. A read step that fails is a miss, with no query. Then the CLI polls the preview's Application
   Insights every 30 seconds, for up to `$env:FACTORY_TELEMETRY_SECONDS` (default 600; ingestion is usually 1-5 minutes,
   once over 10 on J-043), with `az rest --method post --resource https://api.applicationinsights.io --url
   https://api.applicationinsights.io/v1/apps/<application_insights_app_id>/query --body @<file>` and this KQL, where
   `<start>` is when the read step started, less a minute, and `<resource>` is as above:

   ```kusto
   requests
   | where timestamp > datetime(<start>) and url has "<resource>"
   | project timestamp, operation_Id, name, resultCode, cloud_RoleName
   | take 1
   ```

   A row proves the request: only the read asks for the resource (canary 42 passed on a probe of the traced
   `/openapi/v1.json` while the query took any request, so it names the resource).

   **Logs (spec 27).** The list read logs at Debug, which a preview does not store, so the read step also makes a
   **miss read**: after the resource call answered 200, it replays that call's path with `/0` appended, with the same
   request headers (a signed-in read's bearer token too), expects a 404, and prints `step: miss <path> 404`. The
   template logs a not-found at Information inside the action's entity scope. After the request row, the CLI polls,
   on the same deadline, where `<miss>` is the miss read's path from its last segment but one (`/Items/0`):

   ```kusto
   let op = toscalar(requests | where timestamp > datetime(<start>) and url endswith "<miss>"
       | top 1 by timestamp desc | project operation_Id);
   traces
   | where operation_Id == op
   | project timestamp, severityLevel, message,
       entityType = tostring(customDimensions["entity.type"]),
       entityId = tostring(customDimensions["entity.id"]),
       endUser = coalesce(tostring(customDimensions["enduser.id"]), user_AuthenticatedId)
   | take 20
   ```

   `user_AuthenticatedId` is where the Azure Monitor exporter may put `enduser.id` instead of `customDimensions`
   (canary 49 saw the log but no `enduser.id` there).

   It logs `poll <n>: traces <count>` and, for a row that qualifies, `log: <message> (entity <type> 0[, enduser])`.
   The step passes on a row with `entityId` `0` and an `entityType`, and, when the read step signed in, an `endUser`.
   By the deadline, no such row is a miss: `no log under the miss read's request` (no rows), `no log with entity.id 0
   and entity.type`, or `no enduser.id on the signed-in log`. A read step that printed no `step: miss` line (a
   server-rendered front end, whose browser makes no call to replay) logs `traces: skipped: no /api/ call from the
   browser` and passes on the request alone. A miss read that does not answer 404 fails the read step. A logs miss ends
   with each row of its last poll, `row: <message> (severity <n>, entity.type <t>, entity.id <i>, enduser.id <u>)`
   (`-` for an empty field), as the preview may be destroyed before anyone looks. No row by the deadline is a miss, and so a failed attempt; an `az` error on a poll is logged and the polling goes on.
   On a miss the CLI runs one more query, every request since `<start>`,
   `requests | where timestamp > datetime(<start>) | summarize n = count() by name, cloud_RoleName | order by n desc | take 10`,
   and logs a line `arrived: <n> <name> (<role>)` for each row, `arrived: nothing` for none, or `arrived: az failed: <line>`.
   It tells a resource that got nothing from one that got only other requests (canary 44).
   `deploy-<a>.log` then ends with a `## Telemetry` section: the app id, the read step's lines, each poll's result and
   the elapsed time. A pass or a skip leaves the same lines in `jobs/<id>/telemetry-<a>.log`. Locally `az` runs as the
   signed-in user; the cloud board's identity has `Monitoring Reader` on the subscription (`factory/infra/cloud`).
8. Success: records `status: up`, the head `sha`, `appliedAt`, the deploy code's hash as `code`, appends a `deploy`
   event, **moves the job to `sre`** when it qualifies for [the SRE stage](#the-sre-stage), else **to `approve`** with
   a `note` (`sre skipped: <why>`), and prints the urls.
9. Failure: writes `deploy-<a>.log` (the failed GitHub jobs' logs, Terraform's among them, then the smoke results if it got that far), records
   `status: failed`, keeps the last `sha` that was pushed (a `destroy` needs it),
   appends a `deploy` event, runs the canary when "When one runs", case 2, says so, and exits 1 - or, when that was attempt 5, moves the job to `blocked`
   with flag `deploy-failed`. The preview is left up either way, for diagnosis, except in step 9a.
9a. **A half-made preview (spec 45).** A create that fails can leave its resource in Azure and not in the Terraform state, and then no
   later apply can work (J-070). So before the canary of step 9, `deploy` takes the job's preview down, as `factory destroy` does,
   and makes the next attempt in the same call, when all of these hold:
   - the log has Terraform's `a resource with the ID "<id>" already exists - to be managed via Terraform this resource needs to be imported`,
     and every such `<id>` is in the job's own resource group, `rg-<project>-j<NNN>`;
   - `deploy.appliedAt` is empty: the preview has not been up since it was last taken down;
   - `deploy.teardownRound` is not the job's round: it is the round of the last such teardown, so there is one a round;
   - it was not attempt 5.

   The failed attempt counts, and keeps its log. A `note` event says `taking the half-made preview down before the next attempt: <id> was left behind`. When the
   teardown fails, step 9 goes on as for any failed attempt. A call whose process died during that teardown finishes it when `deploy`
   runs again, and does not wait for it as step 0b would.

**The shell limit.** A deploy can run for up to an hour, and Claude Code cuts a shell call off at 10
minutes by default (J-023). The runner's headless settings raise that with `BASH_MAX_TIMEOUT_MS` (90
minutes), and the devops agent asks for it. A call that is cut off anyway is resumed by running `deploy`
again, as step 1 says.

**The deploy loop.** After every failed attempt the devops agent reads `deploy-log` and diagnoses
the first real error as one of three, and acts:

| Diagnosis | Examples | Action |
| --- | --- | --- |
| infrastructure | Terraform, the workflow, a module input, an image build step | fix `IaC/` or `.github/workflows/`, commit, `deploy` again |
| the change | a migration that fails, an API that crashes on start, a `/health` that is not 200 | write `round-<n>/deploy-fix.md` (the error, the evidence, what the builder should change) and `deploy-fix <id> -File` it. The job goes back to `build` as a new round, and that round is built, fully reviewed and deployed again |
| the environment | a federated credential, a quota, a region outage, a factory bug | `block <id> -Detail "<one line>"`. No agent can fix these; a human fixes the cause and retries |

`deploy-fix` and `block` are refused unless the job is in `deploy` and its last attempt failed, so
an agent cannot skip the deploy. A deploy-fix round is a [pass](#passes) like any other.

**A missing GitHub App permission is not a failed attempt.** When GitHub answers 403 with an
`X-Accepted-GitHub-Permissions` header, the error reads `the GitHub App needs <permission> (add it in the App's settings, then accept it on the installation)`. `deploy` then gives the
attempt back, writes `deploy-<a>.log` as usual, and moves the job to `blocked` with flag
`github-permission` and that sentence as the detail. No agent can widen the App's permissions: a human adds the
permission (GitHub requires their 2FA for it) and clicks **Retry deploy** (`redeploy <id>`), which
queues the job in Approved to resume at `deploy`. The factory never grants itself permissions.

Every new round starts with `attempts` back at 0. A rework or a deploy-fix round leaves the old
preview up, and the next `deploy` applies over it.

**`factory destroy <id>`** takes the job's preview down, records `status: down` and a `destroy` event, and clears `appliedAt`. Without a `deploy`,
or when it is already `down`, it does nothing. It never moves the job.
- With no state file there is nothing to destroy, so nothing is dispatched.
- Otherwise it dispatches the target's `destroy.yml` on its default branch, with `environment = j<NNN>` and `commit = <deploy.sha>`,
  finds that run and waits for it as step 5 does. The run is told from other jobs' by its name, `destroy j<NNN>`; one of that
  name still going is waited on, and nothing is dispatched. Any conclusion but `success` is a failure, with the first error in
  its log.
- A failure puts `status` back as it was (or `failed`, when it was `destroying`), records
  `destroyError`, adds one to `destroyFailures`, and appends a `destroy` event.

**`factory sweep`** reconciles the previews that outlived their work. It starts a detached `destroy` for:
- each job in `done` or `discarded` whose preview is not `down`;
- each job in `blocked` or `ready` whose preview is past its `destroyAt`.

It also starts a detached `canary-destroy` for a canary whose teardown failed. It skips anything on its fifth failure, which
waits for the human, and a destroy that started less than 90 minutes ago, which may still be running.
It prints what it started and does nothing with deploys off. The server runs it at startup and the
runner when it drains; with the factory off nothing expires, and the budget email is the backstop. A job in any other stage is
left alone: its next `deploy` applies over the preview, and a destroy there is the J-022 race.

**`factory shutdown [--yes]`** is the emergency stop, for when GitHub or Terraform cannot be used. It lists every resource group
named `rg-<project>-j<NNN>` in the subscription (previews and the canary), and the platform, and changes nothing. With `--yes` it
deletes each group (`az group delete --yes --no-wait`), then puts the platform to sleep, without its guard. It reads and
writes no board state and takes no lock, so it works while the board is stuck, and it stops nothing that is running: a deploy in
progress may make its group again. The state files, the shared platform's databases and the External ID apps stay until each
preview's own `destroy`. A group az refuses is printed and the rest go on; it exits 1 when any was refused.

### The platform

The [shared platform](DEPLOY.md#the-shared-platform) has one resource with a real idle cost: its Postgres flexible
server, about $13 a month while it runs. Stopping it is how the factory saves that money, and nothing else on the
platform is stopped (spec 24).

**`factory platform status|start|sleep`** (with deploys off it refuses `platform refused: deploys are
off`) finds the server by `FACTORY_PLATFORM_SERVER_ID` (refused with `platform refused: no FACTORY_PLATFORM_SERVER_ID
in .env; run factory previews-env` when it is missing) and calls `az postgres flexible-server show|start|stop --ids
<id>` (az where it fits better than Terraform, as for Postgres roles). An az failure is a refusal,
`platform refused: az <verb> failed: <first error line>`.

- `status` prints one word: `awake` (`Ready`), `asleep` (`Stopped`), `starting` (`Starting`), `stopping`
  (`Stopping`), or the server's own state in lower case for anything else (`updating`, `disabled`).
- `start` does nothing and prints `platform: awake` when it is awake. Otherwise it starts the server and waits for
  `Ready` (az waits; when the server is `stopping`, it waits for `Stopped` first), then prints `platform: awake`.
- `sleep` does nothing and prints `platform: asleep` when it is asleep. Otherwise it applies the **guard**, then stops
  the server without waiting (`--no-wait`) and prints `platform: stopping`.

`destroy` and `canary-destroy` wake it too, before the destroy (which drops the preview's database and role
on it), so a sleeping platform never fails a teardown; a start that fails is the destroy's error. Found by spec 24's
live proof: a failed teardown does not hold Sleep, and its retry then needs the server.

`deploy`, `canary`, `destroy` and `canary-destroy` wake the server only when the platform is **configured**: deploys on and
`FACTORY_PLATFORM_SERVER_ID` set. An `.env` from before spec 24 deploys as it did, and doctor's `previews` check names
the missing setting.

**The guard.** `sleep` is refused, `platform busy: <holder>`, while anything uses the server, naming the first of:
- a canary is running (`canary.json` `status: running`): `the canary is running`;
- the canary's teardown is `destroying`: `the canary is tearing down`;
- a job is in `canary` or `deploy`: `J-NNN is in <stage>`;
- a job's preview is `waking`, `applying`, `up` or `destroying` (and its `destroyAt` has not passed): `J-NNN's preview
  is <status>`.

### Canary

The deploy path is tested against stubs, and stubs encode our assumptions about GitHub, Azure and
Terraform. The **canary** tests the real thing: it deploys a fresh scaffold of the current templates
end to end, records the result, then tears it down. Every deployable job proves itself on its own preview, so the canary
runs only when it can tell more than that: see "When one runs" below. (J-019 used up all three of its attempts on three bugs - an OIDC subject format, a
credential that already existed, provider auth in the template - and a canary would have found each
one before any real job paid for it.)

**Settings** (`.env`): `FACTORY_CANARY_REPO` (`owner/name`; default `<GITHUB_OWNER>/factory-canary`)
and `FACTORY_CANARY_SCAFFOLD` (scaffold options as in [Targets](#targets); default
`{"name":"canary","resource":"Item","db":"postgres","ui":"react","events":false,"auth":true}`, so
every canary runs the sign-in smoke, deploy step 7a, against a real Entra External ID sign-in).
A scaffold with auth also needs `FACTORY_ENTRA_TENANT_ID`, `FACTORY_ENTRA_SUBDOMAIN` and
`FACTORY_ENTRA_USER_FLOW_ID` in `.env` (`factory previews-env` writes them): the canary appends them to
its scaffold's `IaC/envs/ephemeral.tfvars` as the `entra_external_*` variables, which a target
commits itself, and refuses before anything deploys when one is missing (canary 15 failed its
apply, and then its destroy, without them).

**Inputs.** Three SHA-256 hashes say what a canary proved. All are read from this machine:

- `infra`: the templates' infrastructure. The entries of the template packs (`artifacts/nupkg/*.nupkg`, which is what gets
  installed) under `IaC/`, `.github/workflows/` and `.github/scripts/`, and each `Dockerfile`; not Markdown, not tests
  (`*.tftest.hcl`, `*.test.sh`).
- `templates`: every entry of those packs but NuGet's own metadata and debug symbols.
- `deploy`: the factory's deploy code (`src/factory/Factory.Cli/DeployService.cs`, `CanaryService.cs`, `TelemetryProof.cs` and
  `FlagRegister.cs`, `src/factory/Factory.Store/PreviewState.cs`, `GitHubClient.cs` and `ToolRunner.cs`), each hashed with its line
  endings as LF, so a checkout on Windows and one on Linux agree; a tool install, which has no sources, has the one line
  `factory <package version>` in their place.

A pack is hashed by its entries' names and contents, never as a file: a `.nupkg` holds its build times, so a rebuild with nothing
changed would differ. `fingerprint` in `canary.json` is `sha256:` and a hash of the three. A changed `previews-env` setting changes
none of them: run `factory canary -Force` after one.

**When one runs (spec 41).** Nothing waits for a canary before it builds. `factory deploy` runs one in two cases:

1. **Before a new app's first deploy, when the templates' infrastructure is not proven:** the target's `deploy.yml` has no
   successful run (`GET /repos/<t>/actions/workflows/deploy.yml/runs?status=success`, a 404 included), and `infra` differs from the
   newest pass's. Any other job goes straight to its deploy, one that adds a resource included.
2. **After a failed attempt that may be the factory's fault:** the deploy code is not proven (`deploy` is neither the newest pass's nor
   the `deploy.code` of any job on the board, which a successful attempt records); or `templates` differs from the newest pass's and
   the job uses the templates, which is so for an app's first deploy and for a job whose diff touches `IaC/` or `.github/`.

While it runs the job stays in `deploy` with `deploy.status: canary`, and `canary.json` names the job and the reason (`job`, `why`).
**It passes:** in case 1 the attempt starts; in case 2 the attempt counts as failed and the devops agent goes on. **It fails,** or is
refused: the job moves to `blocked` with flag `canary-failed` and the canary's error, no attempt used (case 2 gives its attempt back).
The human fixes the cause and clicks **Retry deploy**.

One canary at a time: a job that needs one while another runs waits for that run and takes its result. A deploy whose process died while its
canary ran (`deploy.status` still `canary`) runs the canary again when it is resumed, and `deploy.canaryFor` (`deploy` or `failure`)
says which of the two cases it was in.

A canary runs on the [shared platform](DEPLOY.md#the-shared-platform), as a real job's preview does.
**`-Full`** adds `use_platform = false` to the scaffold's `ephemeral.tfvars`, so it builds the whole
stack. That is the only thing that still proves a from-scratch create, which dev and staging rely on.
Run it by hand after changing template IaC. It takes about 61 minutes (31 before its result), runs
even when up to date, and records `full: true`. If it fails, no job waits for it.

**`factory canary -Due`** runs nothing and takes no lock: it prints `{ due, reasons, typicalMinutes }` as JSON (see "Why
it is due" above) and exits 0.

**`factory canary [-Force] [-Full]`** - one run at a time (`canary.lock`, as `runner.lock`):

1. Computes the inputs. Without `-Force`, when `canary.json` already records a pass for the same `fingerprint`,
   prints `canary: up to date` and exits 0. Otherwise it waits for the last canary's teardown, which
   still holds `j000`; a teardown that started over 90 minutes ago is taken to have died.
1a. Wakes the platform when it is not `awake` (phase `wake`), as `deploy` does.
2. Scaffolds into `<work>\canary` (emptied first): `dotnet new aspire-base -n <name> -o .
   --dbProvider <db> --resource <resource>`, then `aspire-addon add ui-<ui>` (and `add auth` when
   the options say so, `factory scaffold-events` for `events`, and `factory scaffold-hosting appservice-free` for that hosting, both run in process) - the commands a bootstrap job runs, with no agent.
3. Creates the repo if it is missing (private, as `checkout` does) and force-pushes the scaffold to
   its `main`, where GitHub looks for `deploy.yml`.
4. Deploys it as environment `j000` through the same steps as
   `deploy` 3-7 - GitHub and Azure preparation, dispatch, outputs, smoke check - with the
   dispatch on `main`.
5. Writes `canary.json` and `canary-<n>.log` (the same sections as `deploy-<a>.log`), appends a
   `canary` event (`pass` or `failed: <first error line>`), and deletes the work directory. A passing
   canary has proved the deploy, and a destroy takes as long again, so nothing waits for it.
6. Releases `canary.lock`, starts `factory canary-destroy` detached, and exits 0 on a pass, 1
   otherwise.

**`factory canary-destroy`** takes `canary.lock`, destroys `j000` as `destroy` does, at the canary's own `sha`, pass or fail,
and confirms its state file is gone. It appends `## Destroy` to the log, records the outcome under
`teardown`, and appends a `destroy` event with `job: "canary"`. A teardown that fails **does not** fail
the canary: the deploy path it tested is proven. It still matters, since discarding a job relies on
the same teardown and `j000` is left standing, so the dashboard shows it in the banner and `sweep`
retries it.

```json
{ "fingerprint": "sha256:...", "status": "running" | "pass" | "failed", "error": null | "<first error line>",
  "repo": "kamabery/factory-canary", "sha": "<scaffold commit>", "urls": { "frontend": "...", "api": "...", "health": "..." },
  "log": "canary-3.log", "startedAt": "...", "finishedAt": "...", "n": 3, "full": false,
  "teardown": { "status": "destroying" | "down" | "failed", "error": null | "<first error line>", "startedAt": "...", "failures": 0 },
  "version": "0.4.2", "phase": null | "wake" | "scaffold" | "deploy" | "smoke" | "signin" | "telemetry",
  "deploy": null | { "done": 1, "total": 3 }, "run": null | "<the deploy workflow run's html_url>",
  "job": null | "J-012", "why": null | "a new app's first deploy, and the templates' infrastructure changed",
  "inputs": { "infra": "<sha256>", "templates": "<sha256>", "deploy": "<sha256>" },
  "passes": [ { "n": 3, "version": "0.4.2", "inputs": { ... }, "startedAt": "...", "finishedAt": "..." } ] }
```

**Why it is due (spec 22).** `version` is the factory package version that ran. `passes` is the last five passes, newest first, carried over
from the last record by each run and prepended on a pass. A canary is **due** when deploys are on, none is running, and `infra` differs
from the newest pass's: the next new app's first deploy will run one. `reasons` says why: `no pass on record`, or `the templates'
infrastructure changed since pass #<n>`. A pass from before spec 41 recorded no `infra`, so it reads as changed once.
The **typical duration** is the median of `finishedAt - startedAt` over `passes`, in whole minutes, or 15 with fewer than three passes.

**Phases (spec 22).** While a canary runs, `phase` says where it is: `wake` (spec 24: only when
[`platform status`](#the-platform) is not `awake`; `platform start` runs, and a start that fails fails the canary),
`scaffold` (the scaffold and its push),
`deploy` (the workflow run; `deploy` counts its jobs, `done` finished of `total`, from the run's jobs list on each
poll, and `run` is the run's URL once it is found), `smoke`, then `signin` (only when the scaffold has sign-in),
then `telemetry` (spec 26: deploy step 7b against j000; for the canary a skip is a failure, since the templates always
output what the step needs, and the log gets the same `## Telemetry` section).
The canary saves `canary.json` at its start and at each change of phase or of `deploy.done`, and `phase` is null
once it finishes. The teardown that follows shows in `teardown`. With shared files (`azure`, or `sql` with
`FACTORY_BLOB_URL`) each save also uploads `canary.json` at once (the session's `Share`), not only when the command
ends, so a dashboard in another container sees the phases; an upload that fails is ignored, since the next save or
the command's own push sends it again.

**A failed canary is not retried automatically,** because each run costs real Azure time. **Run canary** on the banner runs
`canary -Force`. In a deployed factory ([Cloud mode](#cloud-mode-deployed)) it runs `canary -Retry` instead, then starts the runner: the
canary runs in a runner execution, never in the dashboard's container. `canary -Retry` runs nothing: when `canary.json` records a
failure it sets `status` to `retry` and prints `canary: retry queued`, else `canary: nothing to retry`. `next -NeedsCanary` prints
`canary` while `status` is `retry`, and the runner then runs it before taking a job.

**The `canary` stage (spec 22) is retired.** No job enters it. A job an older factory left there is taken from the queue as one in
`approved` is.

**`factory qa-login <id>`** works while the preview is `up` or its last deploy `failed` (spec 38: a failed sign-in is when a
human needs it; the card then offers **Launch** and **QA login** too, if the attempt got as far as the addresses). It prints `qa_user` and `qa_password` from the preview's outputs (the
auth add-on's), or refuses when the preview has none. Only the dashboard calls it, for the human.

## Dashboard API

The server listens on localhost only, except under `--require-signin` ([Cloud mode](#cloud-mode-deployed)). GETs serve the dashboard, a React SPA built into `factory/dashboard/`
(`index.html` at `/`, its bundle under `factory/dashboard/assets/` at `/assets/...`), and read-only files under the
state dir: it rejects `..`, and serves `.md` as text/plain. The SPA's source is `src/factory/Factory.Dashboard`, and
`npm run build` there writes `factory/dashboard/`, which is committed, so neither install needs Node. Every write is a thin
wrapper over one `factory` call. The response is `{ "ok": bool, "message": "<stderr or stdout>" }`,
and a refused move puts the card back and shows the message.

**Order (spec 38).** Reads are answered at once, whatever else runs. Writes run one at a time, in the order they arrive,
since a session write reads, changes and writes `session.json`. A merge is the exception, because its gate takes minutes:
it waits for the write before it, then holds only its own job. Meanwhile any other write to that job is refused (409,
`<id> is merging`), every other write runs, and the card is shown in Done from the drop on, says **Merging…** (and `re-testing first, <id> merged before it`
when `baseMoved` names one) and cannot be dragged. The job is still `ready`: a refused merge puts its card back in Ready for review with the reason on it.
A drop on Building does the same for a rework: the card stays there while its note is written (`data-needs-note`) and sent, and goes back when the
window is closed without one or the rework is refused.

| Request | Calls | Then |
| --- | --- | --- |
| `GET /api/jobs/<id>/files` | (read-only) | the job's artifact paths, relative to `jobs/<id>/` |
| `GET /api/ideas/<I>/prototype/<path>` | (read-only) | a file of `ideas/<I>/prototype/` (spec 30), by its extension's type, with `Content-Security-Policy: sandbox allow-scripts; default-src 'self' 'unsafe-inline' data:`; the SPA opens `index.html` in a window of its own (`target="_blank"`, `rel="noopener noreferrer"`) from **Open prototype** beside **Abandon** in the session's detail modal, as a job's **Open preview** is; the policy's `sandbox` holds at the top level, so it runs in an opaque origin |
| `POST /api/sessions/<S>/prototype/approve` | `prototype-approve <I>` | **Approve** on a submitted prototype (spec 30); answers the pending `submit_prototype` and starts the next turn, as Confirm does a brief. Without one: "there is no prototype to approve" |
| `GET /api/agents/<agentId>/transcript` | (read-only) | the `transcript` file named by that agent's `agent-start` event; no other path is served |
| `PUT /api/jobs/<id>/spec` (text/markdown) | `edit-spec` | |
| `POST /api/jobs/<id>/move` `{ "to": "approved" }` from backlog | `approve` | starts the runner |
| `POST /api/jobs/<id>/move` `{ "to": "approved", "note" }` from ready or blocked | `rework` | starts the runner. The rework dialog has the factory-fault hint (see [Blocked](#blocked)) |
| `POST /api/jobs/<id>/move` `{ "to": "done" }` | `merge` | sweeps the sessions: a merged bootstrap starts its spec turn (see [Idea sessions](#idea-sessions-dashboard), "Advancing and notices") |
| `POST /api/jobs/<id>/move` `{ "to": "discarded" }` | `discard` | |
| `POST /api/jobs/<id>/redeploy` | `redeploy` | **Retry deploy** on a blocked card; starts the runner |
| `POST /api/jobs/<id>/resume` | `resume` | **Resume** on a card flagged `usage-limit`; starts the runner |
| `POST /api/canary` | `canary -Force`, started detached | **Run canary** on the canary banner; 409 while `canary.lock` is held. The banner reads `/state/canary.json` and shows the error and the log link |
| `GET /api/canary` | `canary -Due` | `{ due, reasons, typicalMinutes }` (see [Canary](#canary), "Why it is due"): the due chip. The inputs hash a few hundred files, so the server caches the answer for 60 s; with deploys off `canary -Due` prints `{ due: false, reasons: [], typicalMinutes }` without computing one |
| `GET /api/platform` | `platform status` | `{ ok, message }`, the message being the status word: the platform chip. Cached 30 s, and dropped by the two writes below; with deploys off `{ ok: false }` and the chip is not shown |
| `POST /api/platform/start` | `platform start`, started detached | **Start** on the chip; answers at once, and the chip shows `starting` until the status says `awake` |
| `POST /api/platform/sleep` | `platform sleep` | **Sleep** on the chip; a `platform busy` refusal is shown sticky, as a refused approval is |
| `POST /api/purge` | `purge` | |
| `POST /api/ideas/<I>/feature` `{ "feature", "heading", "text" }` or `{ "feature", "delete": true }` | `edit-feature`, then `idea-done` when no feature is left to start | **Edit** and **Delete** on the epic's page; refused while an open session works on that feature |
| `POST /api/jobs/<id>/destroy` | `destroy`, started detached | **Tear down** on a card with a live preview; answers at once, the card shows `destroying` until the board says `down` |
| `GET /api/jobs/<id>/qa-login` | `qa-login` | `{ ok, message }` with the user and password; the card's **QA login** shows it, never stores it |
| `GET /api/merging` | (read-only) | the ids of the jobs this server is merging now, as a JSON array; empty after a restart |
| `GET /api/checklist` | `checklist.json` over the standard items, as `checklist -Json` prints it | the **Checklist** tab |
| `POST /api/checklist` `{ action, name?, text?, app?, reason?, id? }` | `checklist <action>`: `add`, `reword`, `on`, `off`, `remove`, `accept` or `reject` | |
| `GET /api/issues` | (read-only) | `issues.json` |
| `POST /api/issues` `{ action, id?, into?, text?, reason?, kind?, app?, job? }` | `issue` | add, propose, say, reject, approve, fixed, dismiss, reopen, join |
| `GET /api/evals` | (read-only) | every `evals/<id>.json`, newest job first; the markdown is at `/state/evals/<id>.md` |
| `PUT /api/evals/<id>/feedback` (text/markdown) | `feedback` | the feedback is at `/state/evals/<id>.feedback.md` |
| `GET /api/ideate/config` | (read-only) | `{ enabled, model, owner, templatesRepo, deploys, maxJobs, mode, provider }`; `enabled` means the mode can run idea turns (always locally; cloud mode needs `FACTORY_FOUNDRY_RESOURCE`) (see [Idea sessions](#idea-sessions-dashboard)); `mode` and `provider` are the [run mode](#run-mode-and-providers) and its provider, shown in the dashboard header; `owner` is `GITHUB_OWNER`; `templatesRepo` is `FACTORY_TEMPLATES_REPO`; `deploys` means deploys are on (`FACTORY_DEPLOYS`; Approved cards' wait reasons); no key is ever returned |
| `GET /api/sessions` | (read-only) | every session that is not `closed`: `{ id, target, text, status, idea, bootstrap, costUsd, newTarget, notices, phase, kind, from, feature, pending }`; `pending` is the name of the UI tool that waits for the human, or null |
| `GET /api/sessions/<S>` | (read-only) | that session's summary, the same shape, `closed` or not: the panel's stepper reads it |
| `GET /api/repos` | `list-repos` | the JSON array, for the New idea picker |
| `POST /api/sessions` `{ target, text, base? }` or `{ new: true, text }` | `check-target` (not for `new`, which needs `GITHUB_OWNER`), then `clone-target [-Base]` | allocates `S-NNN`, writes `session.json` (with `base`) and the first message, which tells the model the clone is the base's unmerged branch, and starts a turn. The panel's **Base** list is `main` plus every job on the target that is not `done` or `discarded` and has a PR |
| `POST /api/sessions/<S>/reply` `{ text, scaffold? }` | (session write); `check-target` when the session has no target | answers `pending` (or adds user text), stores `scaffold`, starts a turn; with no target, `scaffold.repo` sets it and must name a new repo; empty text with no pending retries a failed turn |
| `POST /api/sessions/<S>/brief` | `new-idea`, then writes `brief.md`; new target: then `approve <bootstrap>`; a repo session: `new-idea -Scaffold -Product` and `approve <bootstrap>`, no `brief.md`; a feature session: `new-idea -From -Feature`, then `product`; a brief with `epic`: `new-idea -Epic`, then writes `brief.md` | existing target: answers `submit_brief` and starts the spec turn (with `epic`: closes the session instead); new target: records the bootstrap job and starts the runner, or, when `approve` refuses, leaves it in `backlog` and answers the refusal; a repo session answers `submit_product`; a feature session's repo idea gets `idea-done` when `product` has no `next` |
| `POST /api/sessions/<S>/write-specs` | (session write) | after the bootstrap merge (the idea is `drafting`): starts the spec turn and sets `specsStarted`. The server's sweep does the same by itself; the panel has no button for it |
| `POST /api/sessions/<S>/specs/<k>` `{ decision }` | `add-spec` (+ `approve`); for a spec left as Not yet, `approve` or `discard` | `approved` starts the runner; `rejected` calls nothing for a spec not on the board. The last approval or rejection closes the session (`idea-done`) |
| `PUT /api/sessions/<S>/specs/<k>` (text/markdown) | (session write); `edit-spec` for a spec left as Not yet | the human's direct edit of `spec-<k>.md` |
| `POST /api/sessions/<S>/close` `{ failed, reason? }` or `{ abandon: true }` | `idea-done [-Failed -Reason]`, or `idea-abandon` (only once there is an idea, and not when the idea is already `done` or `abandoned`, or no longer on the board because `purge` removed it: then any close only closes the session) | the session becomes `closed`; the default reason is "every spec rejected in session". `abandon` is the session card's **Abandon**, refused while a turn is running |
| `POST /api/ideas/<I>/abandon` | `idea-abandon` | **Abandon** on an idea card |
| `GET /api/ideas/<I>/session` | (read-only) | `{ "id": "S-NNN" \| null }`: the idea's open session, else its last one; a closed one is not given while the idea is `drafting` |
| `POST /api/ideas/<I>/session` | `clone-target` as `POST /api/sessions` | **Talk to Claude** (spec 40, U3): a new session for a `drafting` idea with a brief; answers its id. Refused for a repo or an epic, and when a session is already open for the idea |
| `GET /api/ideas/<I>/product` | `product` | a list epic's features, `next` and Home, cached 60 s per idea (a GitHub read), and dropped by the two writes below; a refusal is `{ ok: false, message }`, which the epic's page shows |
| `POST /api/ideas/<I>/implement` | `product`, then `clone-target` as `POST /api/sessions` | **Implement** on an epic's page: opens a feature session (the dashboard goes to the board and opens it there, spec 37) for `next` (`from`, `feature`, `home` for a repo idea's first feature), refused when there is no `next` or an open session already has that feature; answers the session id |
| `POST /api/ideas/<I>/dismiss` | `idea-done` | **Dismiss** on an epic's page; closes the idea's open repo session |

**The session window (specs 37 and 40).** On the left is what the phase asks for: the questions, the scaffold form, the
brief or product, the prototype's summary, or the specs. Its buttons are in a bar under it (`data-bar`), always in sight.
On the right is the conversation (`data-log`) with one message box under it (`#s-msg`), which answers in the human's own
words whatever is pending: a correction to the brief, a change to the prototype or a spec. Each side scrolls on its own, up
and down only; on a phone they are one page with one scroll. In the prototype phase **Open prototype** is the bar's main
button; it is hidden there and on the card while a turn runs, since it would open the version being changed. The conversation leaves out what the tools tell the model (`Shown to the human...`, `your turn ended with...`).

**The job window (spec 40, U4)** has the same two sides: the tab (spec, artifacts, output, timeline) on the left, and on the
right why it stopped, the open notes, the reviews, the final checks and the cost, over the bar with its buttons and the
rework note. On a phone the right side comes first. **From the idea I-NNN** opens the idea's window.

**One window for an idea (spec 40).** Whatever opens an idea (its card, a spec's title or **Edit** on that card, a job's
link) opens its session's window when `GET /api/ideas/<I>/session` names one: the conversation, open or closed. Only an
idea with none opens on what is known of it, with **Talk to Claude** when it can start one.

Session reads use `/state/sessions/<S>/...`. An idea with no session opens on its brief; with specs waiting for
approval it opens on the first of them, one tab each, with **Approve** and **Edit** for the one shown, and the Brief tab is
left out when there is no brief. Such a card reads `specs to approve` where it would say `spec it: ...`, and a spec's title
on it opens that spec. An idea card from the
CLI session shows the command that resumes it.

"Starts the runner" means: spawn `factory runner` detached, unless `runner.lock` is held. The
[watchdog](#runner) also starts it when a job is `approved` (or left in `canary`) and no live runner holds the lock. The claude
command is taken from `$env:FACTORY_CLAUDE_CMD` (a program and its leading arguments, see
[Implementations](#implementations)) when it is set, so tests spend no tokens.

**The platform chip (spec 24).** With deploys on, the header shows `platform: awake`, `asleep`, `starting` or
`stopping` beside the canary's due chip, from `GET /api/platform`: **Start** when asleep, **Sleep** when awake, and
the moving marker while starting or stopping. The canary's phase list shows `wake` as `waking the platform`.

**The installable app (spec 25).** The page links `manifest.webmanifest` (name `AI Factory`, `display: standalone`,
`start_url` `/`, 192 and 512 px PNG icons) and registers `/sw.js`, a service worker that caches nothing (`/api` and
`/state` always go to the server), so Edge or Chrome offers Install. The server serves those four files
(`/manifest.webmanifest`, `/sw.js`, `/icon-192.png`, `/icon-512.png`) from the dashboard folder. While the page is
open, minimised or covered included on a board on this machine (a hidden page of a deployed board stops reading, so that its container and database can sleep;
[CLOUD.md](CLOUD.md)): the app badge (`navigator.setAppBadge`) counts what waits on the human, cleared at 0: the jobs in
`ready` and `blocked`, the issues in `proposed` and `asking` (the Issues tab's **Your move**), and the idea sessions whose card says it is the human's turn
(a question, a brief, a product, a prototype or specs; not a scaffold to merge, whose job is counted, nor `start a feature`); and, once the human allows it with the header's **Notify** control (shown only while the permission has not been
asked; the page never asks on load), an OS notification is shown, once per transition and never for what the first
read of the board already showed, when a job reaches `ready` (`J-045 is ready for review`), a job reaches `blocked`
(`J-045 is blocked`), or `canary.json` shows `failed` for the run last read as `running`, or for a newer run (another
`startedAt`) than the last one read, since a canary can fail in seconds, between two reads (`The canary failed`). A
failure with no earlier read of `canary.json` is not notified: it can be read after the board's baseline. So does an issue that reaches
`proposed` (`ISS-176 has a proposed fix to approve`, or `ISS-3 has a proposal for you` when no job may make the fix or it suggests closing) or `asking`
(`ISS-7 has a question for you`), and a session that submits a brief, a product or a prototype (`The brief in S-040 is ready for you`); its specs have the
notice above, and its questions only the badge. Issues are read every 30 seconds. Nothing notifies while no page is open.

The header's **Board**, **Epics** and **Evaluations** tabs switch the page. Evaluations lists every
evaluation with its rating, the human's rating if given, and snapshot facts, and opens one to its
markdown, saying whether the factory or a session wrote it (`data-by`) and what the factory's cost. It also lists every `done`
job on the board that has no evaluation yet, rated `eval pending`, `evaluating`, `eval failed` or `not evaluated`, newest job
first with the rest; opening one says what happens next, with the `factory eval` command that evaluates it by hand. Below the markdown, **Human feedback** is a rating and a note that **Save feedback** sends
as `Rating: <r>`, a blank line, then the note.

The job modal's **Output** tab tails `run-<n>.jsonl` (the orchestrator) and each agent's
`transcript`. It shows narration, tool calls and results. Claude Code writes thinking blocks with
empty text, so a thinking block shows only as a marker.

### The Epics page (spec 32)

The header's **Epics** tab, between **Board** and **Evaluations**, shows a table of the epics' features (`#epics`), and each
feature has a detail page of its own (`#epics/I-NNN/<k>`). Both are URL hashes, so Back, a reload and a link work; the other views have
none. The page reads `board.json`, `GET /api/sessions` and each list epic's
`GET /api/ideas/<I>/product`.

**In flight.** An idea goes `done` when its specs are decided, not when they are built, so the page never takes `done`
for finished work. An idea is in flight while it is `waiting` or `drafting`, or a job of its own is short of `done` or
`discarded`. An epic is **open** while a list epic is `drafting` or a feature of it is in flight, or while a spec epic
is in flight or `failed`; otherwise it is closed. A spec whose job `purge` removed reads `cleared` and counts as done.

- **The table** has the columns Feature, Status and Specs, and a group per open epic (`data-epic="I-NNN"`). The group's
  heading row has the epic's name (the repo's for a repo idea, the idea's text otherwise), its id and target, how many of
  its features or specs are done, and the actions the repo card had while a list epic is `drafting` (see [Idea
  sessions](#idea-sessions-dashboard), "New repo and its features"): **Implement \<heading\>**, the open feature session,
  and **Dismiss**. An epic whose prototype is approved has **Open prototype** too (`data-open-prototype`). When `product` refuses, it shows the refusal. **Show closed** (off by default) adds the closed epics
  still on the board.
- **A list epic's rows** are its features in order (`data-feature="<k>"`): the heading, a link to the feature's page; its
  state; and its specs, each opening its job, with its PR. The states: `not started`; `next` (the one Implement
  starts); `in session` (an open session with that `from` and `feature`); `in flight` (its first job past `backlog` and
  short of `done` or `discarded`, with its stage); `idea` (`waiting` or `drafting` otherwise); `abandoned`, `failed`;
  `discarded` (every spec was); or `done` (also when `purge` removed the idea).
- **A spec epic's rows** are its specs (an idea with 2+ specs and no `from`), each opening its job; its heading opens the
  idea.
- **A feature's page** (`data-feature-page="<k>"`) has a breadcrumb back to the table (Epics / the epic / the feature), the
  feature's text, its state and its specs. The `next` one has **Implement**. While the epic is `drafting`, a `next` or
  `not started` feature has **Edit** (its heading and text) and **Delete** (asked twice, then back to the table); see
  [Ideas](#ideas), "Changing a feature".
- **Waiting on you.** A `drafting` list epic is waiting on the human when `product` has a `next`, no open session has
  its `from`, and no feature of it is in flight. Its group is marked (`data-wait="you"`), and the tab reads `Epics (N)`,
  N being how many are waiting (plain `Epics` at 0), on every page.

## Runner

**How many at once (spec 31).** `FACTORY_MAX_JOBS` in `.env` is how many jobs may be in Building at the same time on this
board, whatever their targets: two jobs on one repo may build side by side. It is 1 when unset or not a whole number above
0. `next` prints nothing, and `set-stage` refuses to take a job from the queue, while that many are in Building. It is one runner
process with that many slots, so `runner.lock` still holds one PID:

- While a slot is free and a job is running, the runner asks `next` again every 10 seconds, so a new approval starts beside it.
- A `usage-limit` starts nothing new. The jobs already running finish, or are flagged themselves, and then the drain ends. Each
  flagged job is resumed on its own.
- The canary runs one at a time ([Canary](#canary)): a job's deploy runs it beside the other jobs, and a queued retry takes nothing new until it ends.
- A take refused while another job runs is logged (`take <id> refused`) and asked again; with none running it ends the drain.
- The runner exits only when every job it started has ended.
- `runner --one` (a deployed factory's job execution) has one slot whatever the setting.

The runner drains the Approved queue, oldest approval first, then the evaluations that are due
([Evaluations](#the-factorys-evaluation-spec-36)). It exits at once if it cannot create
`runner.lock` (an exclusive file create holding its PID). It takes over a lock whose PID is no
longer running. Otherwise it loops:

1. `factory next -NeedsCanary`. If it prints `canary` (a queued retry), the runner runs `factory canary`,
   logs the outcome and goes back to step 1, with plain `next` from then on. If nothing comes back, it deletes the lock and exits.
2. It calls `factory set-stage <id> build -By runner` (or the stage named by the job's `resume`), then `factory checkout <id>`, which
   creates the GitHub repo if needed and clones or reuses `<work>\jobs\<id>` on `factory/<id>` (the
   pushed branch when the job is reworked, otherwise a new one from `origin/main`). It then fetches
   `origin` and points `refs/remotes/factory/base` at the job's base branch as it is now (`main`, or
   an unmerged base job's branch), and records the branch head as `roundStart`. The builder's first step is `git merge --no-edit factory/base`,
   resolving any conflicts and noting them in build.md, so a branch cut before other work merged
   is reviewed, previewed and gated with that work in it (J-022).
3. It sets `FACTORY_JOB=<id>`, `FACTORY_HOME=<this repo>\.factory-runs`, `FACTORY_REPO=<this repo>` and
   `FACTORY_ENV_FILE=<its .env>` (agents run `factory` in the target's clone, where no `.env` is found by walking up;
   without it `read-reviews` took deploys for off, local J-037),
   writes `<stateDir>/headless-settings.json`, and runs this in the job's work directory:
   `claude -p "/factory:factory run <id> <stateDir> <this repo>/factory/templates" --plugin-dir <this repo>/factory/plugin --plugin-dir <template workspace> --settings <stateDir>/headless-settings.json --add-dir <stateDir> --output-format stream-json --verbose --permission-mode acceptEdits`
   with the CLI's folder first on `PATH` (see [Implementations](#implementations)).
   - `headless-settings.json` `permissions.allow` lets agents run the toolchain (`dotnet`, `npm`,
     `npx`, `node`, `aspire`, `aspire-addon`, `terraform init -backend=false`, `terraform validate`,
     `terraform test`, `terraform fmt`, each also as `terraform -chdir=<dir> …`, `curl` for the approver's smoke test, and `az containerapp show` and `az containerapp logs show`, the SRE agent's read-only look at the preview (spec 27); no other `az`), git reads and commits (`add`, `commit`, `rm`, `revert`), one merge (`git merge --no-edit factory/base`,
     and `git merge --abort`), and read-only shell commands, in both the Bash and the
     PowerShell tool; any other merge is unmatched and so refused, and `deny` blocks `git push`, `git merge main`/`origin…`, `rebase`, `reset --hard`, switching to
     `main` and `git worktree`, `terraform … apply`/`plan`/`destroy` (a `-chdir=*` rule's wildcard would
     otherwise match `terraform -chdir=x apply … validate`), and reading the environment (`printenv`, `env`, and
     `Get-ChildItem`/`Get-Item`/`Get-Content` on `env:`), which may hold credentials the human never meant an agent to read. `additionalDirectories` makes `factory/templates` and the template
     workspace readable. The allowlist also holds `factory *`, in both tools: the skill and the agents call
     `factory` by name, with no `$VARIABLES`, because a headless permission check can't approve a variable
     it can't see.
   - `permissions.deny` is the fence: `Edit` on `/factory/**`, `/.claude/**` and
     `/docs/FACTORY-CONTRACT.md` in the work directory, the same three by absolute path in this repo,
     `<stateDir>/jobs/*/spec.md`, and the template workspace; and `Read` of this repo's `.env`.
     Agents never push: only `factory` holds the token.
   - `claude` runs with its mode's child environment (see [Run mode and providers](#run-mode-and-providers)).
   - claude's output is read as UTF-8 whatever the console's codepage.
   - stderr goes to the same log, so a reader skips lines that are not JSON.
4. It appends each stdout line to `jobs/<id>/run-<n>.jsonl` as it arrives, through one stream opened for the whole pass and shared for reading and writing (and the server reads state files shared the same way), so a reader can never fail the job. It calls `set-cost`
   with `total_cost_usd` and `duration_ms` from the final `"type":"result"` line; a refused
   `set-cost` is an error finishing that job (logged, the job escalated, the queue moves on). If the job is
   in `gate` afterwards, the approver has approved and only the gate is left, so the runner runs
   `factory gate <id>` itself. A claude that dies at that point (out of credit, say) costs
   nothing. If the job is still in Building (and not `blocked`) after that, whether claude exited
   non-zero or not, it escalates the job (`set-stage <id> ready -Reason escalated`, which lands a
   deployable job outside `approve` and `gate` in `blocked`). That way the queue never stalls. When claude's
   result line is an error (`is_error`), its text ends the flag detail (`claude exited with exit 1:
   Credit balance is too low; see run-<n>.jsonl`), so the card says why. A **usage limit** is not an
   escalation: when the result line has `api_error` `usage_limit_reached` (the subscription's limit)
   or `api_error_status` 429 (a Foundry quota), the runner flags the job `usage-limit` with the
   result text and its `session_id`, skips `publish` for it (the job is unfinished), and
   ends the drain (`exit usage-limit`); `next` then holds the queue until the job is resumed. The reset time is
   `rate_limit_info.resetsAt` (Unix seconds) of the run's last `rate_limit_event` whose `status` is `rejected`, five-hour and
   weekly alike; a run with none (a Foundry 429) waits for the human. A job
   queued by `resume` runs as `claude -p --resume <resumeSession> "<continue prompt>"` with the same
   plugins and settings, in the same work directory, so the orchestrator picks up where it stopped.
   Once the job is
   in `ready` or `blocked`, it calls `factory publish <id>`; a failed publish is logged (`publish <id>:
   <message>`) and leaves the job as it is, since `merge` publishes again. The runner runs
   every command as a child `dotnet <factory.dll>`, so it can read the refusal the CLI writes to stderr.
5. An error while handling one job does not end the runner. It logs the error, moves the job to
   `ready` with flag `escalated` if it is still in Building (detail `runner error: <message>`), and
   goes back to step 1.
6. It appends to `<stateDir>/runner.log`, one timestamped line each: `start pid=<pid>`,
   `take <id>`, `checkout <id> failed: <message>` (the job is then escalated with detail
   `work dir: <message>`), `claude <id> exit=<code> result=<yes|no>`, `cost <id> usd=<usd> ms=<ms> in=<tokens> out=<tokens>`, `stage <id> <stage>`,
   `error <id>: <message>` followed by the stack, and how it ended: `exit drained`, `exit usage-limit`, `exit fatal: <message>`,
   `exit one` (`runner --one`), or `exit stopped` (interrupted, e.g. its console closed, before the loop finished).

**Watchdog.** The server checks the board every 10 seconds (`--watchdog-seconds`). If a job is in
`approved`, or `next -Eval` names one, and `runner.lock` is missing or names a PID that is no longer running, it starts
`factory runner` detached and logs `watchdog: started runner`. A runner that died, or one that was
never started (an approval made outside the dashboard), costs one interval, not a stalled queue.
It first runs `resume <id> -By watchdog` for each `usage-limit` job whose `resetsAt` passed two minutes ago (spec 38), unless
that job is merging or another dashboard write is running; then it looks again at the next check.
Each check also sweeps the idea sessions (see [Idea sessions](#idea-sessions-dashboard), "Advancing and notices"),
so a bootstrap that PR sync recorded as merged starts its spec turn within one interval.

**PR sync.** Every 30 seconds (`--pr-sync-seconds`), if a `ready` job has a PR, the server starts
`factory sync-prs` detached. A PR the human merged on GitHub then lands its job in Done within
one interval, with no drag.

The `/factory:idea` session doesn't use the runner or the lock. It writes only under `ideas/` and
through `factory`, so it can run while a job builds. After it approves a spec, the dashboard's
watchdog starts the runner; with no dashboard running, the session tells the human to run `factory runner`.

## Cloud mode (deployed)

A **deployed factory** is the same CLI, server and runner, as one container image on Azure Container Apps, with no
machine of the human's in the loop. It is set up once by Terraform (`factory/infra/cloud`, applied by hand) and
`factory init cloud`; the runbook is `docs/CLOUD.md`. Local development keeps the AppHost; `aspire publish` is not
used, because its Bicep would sit outside the Terraform state everything else is in.

**What runs where.** One managed identity is the deployed factory's only credential to Azure. It has Foundry User on
the Foundry account (assigned by `factory/infra/cloud`, not `factory/infra/llm`), is the Entra admin of its own Azure SQL
server (Entra-only, so no database user is made by hand), owns the previews' GitHub deploy app (`AZURE_GH_CLIENT_ID`) with Graph's `Application.ReadWrite.OwnedBy` (for the
deploy step's federated credentials), and has Storage Blob Data Owner on the artifacts container, Key Vault Secrets Officer on the factory's vault (it writes the refreshed user
token back), the right to start its own runner job, and, with previews on, a custom role on the platform's
Postgres server that can only read, start and stop it (spec 24). No key, connection secret or subscription login exists anywhere in it.

| Part | Is | Environment |
| --- | --- | --- |
| The dashboard | a Container App, ingress on, scaling to zero, behind Easy Auth | `factory container serve` |
| The runner | a Container Apps job, manual trigger, one execution at a time: each execution is one job, in its own container, deleted when it exits | `factory container job` |

Both set `FACTORY_MODE=cloud`, `FACTORY_FOUNDRY_RESOURCE`, `FACTORY_STATE=sql` with `FACTORY_SQL`
(`Authentication=Active Directory Default`) and `FACTORY_BLOB_URL` (the artifacts, [Database](#database-sqlite-and-sql)),
`FACTORY_SECRET_VAULT`, `AZURE_CLIENT_ID` (the identity), `FACTORY_RUNNER_JOB` (the runner job's resource id),
`GITHUB_OWNER`, and the deploy settings (`FACTORY_DEPLOYS` and the `previews-env` settings) when previews are on. The factory
reads its settings from `.env`, so `factory container` writes the container's (the profile's) from its environment
before it starts anything. The secrets (`GITHUB_APP_*`, `GITHUB_USER_*`) are in the vault.

**The image** is `ghcr.io/<owner>/ai-factory:<package version>`, public, built from `factory/container/Dockerfile`:
the package installed as a tool install, with `git`, `node`, `claude`, `az`, `gh` and `terraform` on `PATH`, and the
template workspace's pack (`AspireStarter.Templates`, so `dotnet new aspire-base`), its `aspire-addon` tool and the
`aspire` CLI installed, which scaffolds and the canary run, and Playwright with Chromium for the sign-in smoke
(global, found through `NODE_PATH`, since a tool install has no `factory/tests/dashboard/node_modules`); running as
a non-root user. It is built and pushed by hand (the repo has no workflows); the tag is the package version, so a
deployed factory runs exactly one release.

**`factory container serve|job`** is the image's entry point and does nothing outside a container:
1. With `IDENTITY_ENDPOINT` set (a managed identity), `az login --identity --client-id <AZURE_CLIENT_ID>`, so every
   `az` the factory runs (Foundry tokens for idea turns, `az rest`) acts as the identity. The identity endpoint can
   answer empty while a container starts, so a failed login is tried again, up to 3 times in all, 10 s apart. It refuses with
   `container refused: no managed identity (IDENTITY_ENDPOINT is unset)` otherwise.
2. It writes `.env` (the tool install's, `<profile>/.env`): one `NAME=value` line for each environment variable named
   `GITHUB_*`, `AZURE_*`, `ENTRA_*`, `TF_*` or `FACTORY_*` that is not one of the secrets above, sorted by name, replacing the
   file.
3. The template workspace as `init` step 4 clones it, when missing.
4. `serve`: the server on `0.0.0.0:<PORT, else 8080>` with `--require-signin`. `job`: `factory runner --one`, whose
   exit code is the container's. The container then lives until no `factory` command the runner started detached
   (`canary-destroy`, `sweep`'s destroys) still runs, checked every 15 s for up to 2 hours, since a container's exit
   ends every process in it.
It sets `FACTORY_CONTAINER=1`, under which each runner log line is also written to stdout (`runner <line>`). After
`set-cost` the runner logs `cost <id> usd=<costUsd> ms=<ms> in=<input tokens> out=<output tokens>` from the result
line's `usage` (0 when it has none), so the environment's Log Analytics workspace holds the runs and their token use beside the account's own
metrics (`docs/CLOUD.md` has the query).

**Starting the runner.** With `FACTORY_RUNNER_JOB` set, everything that starts the runner (an approval, **Retry
deploy**, **Resume**, the watchdog, `runner --one` itself) starts one execution of that job instead,
`az rest --method post --url https://management.azure.com<FACTORY_RUNNER_JOB>/start?api-version=2025-01-01`, and logs
`started runner execution <name>`. The watchdog then counts the runner as alive while the `runner` lease is held (a
row in `Leases`), or for 3 minutes after it started an execution (a container's start), not by `runner.lock`'s PID,
which is in another container. Nor does it start one while `next -NeedsCanary` prints nothing (a job held by a
usage limit, say): an execution would only drain and exit, each one billed. A second execution that finds the lease
held exits 0, as a second runner does.

**Sign-in.** Easy Auth (Microsoft Entra, an app registration with assignment required) stands in front of the
dashboard: only the users assigned to the app reach it, and Container Apps strips any `X-MS-CLIENT-PRINCIPAL*`
header a request brings. `serve --require-signin` refuses (401, `{ "ok": false, "message": "sign-in required" }`)
every request without `X-MS-CLIENT-PRINCIPAL-ID`, so the port is never open without Easy Auth in front. Without the
flag the server keeps listening on localhost only.

**Limits.** The dashboard scales to zero when no one has it open, and so do its watchdog, PR sync and any detached
command it started: a PR merged on GitHub lands in Done the next time the dashboard is opened, and a preview destroy
cut short is finished by the startup `sweep`. A job execution has no Docker, so a gate that needs Testcontainers fails
in cloud mode. A deployed factory's board is its own: its job ids start at `J-001`, so on a target another board has
used, checkout refuses that board's branches ([checkout](#factory-commands)).

**`factory init cloud [--from <file>]`** connects this machine to a deployed factory after `terraform apply` in
`factory/infra/cloud`. It reads that Terraform's outputs as `previews-env` reads its own, then:
1. copies each secret above that this machine's store holds into the vault (`set` or `unchanged`, never printing a value);
2. prints the dashboard's URL.
It refuses (`init cloud refused: <why>; run terraform apply in factory/infra/cloud first`, exit 1) when the outputs
lack the vault. It changes nothing in this machine's `.env` or board: the local factory and the deployed one are two
boards.
