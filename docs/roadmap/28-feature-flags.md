# 28: Feature flags: OpenFeature in the templates, a flag gate, and flagboard built by the factory

**Status:** **done 2026-12-14.** Steps 1-5n merged with spec 34 in PR #46; flagboard's four features built by factory jobs J-049 to J-055 and live in prod; the close-out (this Status, 5o, the proofs below) in its own PR. **Branch:** `feature/28-feature-flags`. **Depends on:** 27, and
template-projects specs `feature-flags-openfeature.md` (A) and `appservice-free-hosting.md` (B) merged.
Proven on the local board only (README, "Both boards at the end").

## Why

A factory job merges a whole feature or nothing. Kurt wants features to ship dark: merged behind an
[OpenFeature](https://openfeature.dev/specification/) flag, then turned on by a human per environment. The flag work
is driven by template-projects (specs A and B), so every scaffold has it. Flags are managed from an admin app,
**`kamabery/flagboard`**, in its own repo, separate from the templates and the factory, hosted as cheaply as Azure
allows. The factory builds flagboard, which proves the factory on a real product that uses its own flags.

## Decisions (Kurt, 2026-12-03)

| # | Decision | Not chosen |
| --- | --- | --- |
| F1 | **The factory builds flagboard**: a New repo idea (spec 22) on the local board, then PRODUCT.md, the bootstrap and feature jobs. | A human session; human scaffold + factory features |
| F2 | Apps read flag values **directly from Table Storage** through a custom OpenFeature provider (template A). Flagboard only writes. | OFREP served by flagboard; flagd |
| F3 | Flagboard runs on **App Service F1 (Linux) + Table Storage**. | ACA scale-to-zero; SWA Free |
| F4 | v1: **boolean flags per app × environment** plus a code default. | Targeting; variants and rollouts |
| F5 | The template gains **`appservice-free` hosting** (template B), and flagboard's previews use it. | Previews on ACA, F1 home by hand |
| F6 | Flagboard's only store is **Table Storage** (`--dbProvider none`, template B). | SQLite + Table |
| F7 | UI flags go through **`/api/flags`**. | Server-side only |
| F8 | Flags are **code-first**: `flags.json` in each repo, a register step, and flagboard toggles but does not create. | Created in the UI |
| F9 | **A central storage account, one table per app**, with each app's identity a reader scoped to its own table. | One table; per-app accounts |
| F10 | Previews read a shared **`preview` environment**, and a new flag is ON there and OFF elsewhere. | Per-`j<NNN>` environments |
| F11 | **The factory's own part**: (a) the grill asks "behind a flag?" and writes a `- Flag:` line; (b) a gate line, `factory check flags`; (c) flag evaluations on the trace, readable by `factory check telemetry` and the SRE agent. | Nothing in v1 |
| F12 | **Spec 28, after 27.** | Before 27; templates only |
| F13 | **Flagboard's Terraform owns the central account.** A scaffold with no store runs manifest-only, and locally Azurite. | The previews platform; the template bootstrap |
| F14 | Flagboard uses **the template's auth plus a `FlagAdmin` role**; Kurt is the only user. | Easy Auth |
| F15 | The repo is **`kamabery/flagboard`, public, MIT**. | |
| F16 | **Flagboard manages every environment, prod included, and only a human toggles.** Factory jobs never write flag values, so nothing in the factory changes prod. | Prod out of scope |

## Scope

Contract first (`docs/FACTORY-CONTRACT.md`: "Gate", "factory commands", the spec/idea format, "Deploy", "Agents").

### 1. The `- Flag:` line (F11a)

- The idea grill (the dashboard idea session and `/factory:idea`) asks, for each feature spec on a scaffold that has a
  `flags.json`: "Ship this behind a flag?" The spec gets `- Flag: <key>` or `- Flag: none`. `submit_specs` refuses
  a feature spec on such a scaffold that has no `- Flag:` line (the `- Home:` pattern from spec 23).
- The builder's instructions: with `- Flag: <key>`, add the key to `flags.json`, guard the feature server-side and in
  the UI, and test both states. The approver checks the line was honoured.

### 2. `factory check flags` (F11b)

- A shell-free gate check, like `factory check file`. It reads `flags.json`, scans the job's clone for flag keys used in
  code (`GetBooleanValueAsync("…")`, `useBooleanFlagValue("…")`, `IFlagClient` calls; the pattern list lives in the
  contract; test files are not scanned, step 1b), and fails on: a key used but not in the manifest, a manifest key used
  nowhere (orphan), a duplicate key, or bad JSON.
  If the spec has a `- Flag: <key>` line, that key must be present. Repos with no `flags.json` pass with a note.
- The template's gate gets the line once template A has merged, so every scaffold inherits it.

### 3. Flags in telemetry (F11c)

- `factory check telemetry` does not require flags (a read may evaluate none). The SRE agent's instructions (27) add:
  for a job with `- Flag: <key>`, the feature's read on the preview carries a `feature_flag.evaluation` event for that key,
  with the value ON (F10). Through `factory query telemetry`, read-only as before.

### 4. Deploy: register flags on previews

- After the apply and before the smoke, deploy runs template A's register step against the app's table, when the
  scaffold has `flags.json` and a flag store is configured. With no store, it skips with a note and never fails. The
  register identity is a Table Data Contributor scoped to that table, and its credential stays with the `factory` CLI or HCP,
  never with an agent.
- If template B's spike found that F1 previews need factory changes (the preview URL, the telemetry check on App Service,
  a shared F1 plan), they are done here.
- **Done 2026-12-07** (contract, "Deploy" step 6a). Kurt's call: **the factory writes the rows itself** with
  `az storage entity insert --auth-mode login` (template A's FlagRegistrar's rows: `preview` on, `dev`/`staging`/`prod`
  at the default, an existing row kept), and never runs the job's `flags register` verb, which would be the job's own
  code holding the factory's Azure credential. The store is `flags_table` in the clone's `IaC/envs/ephemeral.tfvars`,
  the file the preview's apply reads; none is a skip with a `note` event. A store whose write fails fails the attempt.
- F1 items from template B: the smoke asks for the front end with `Accept: text/html` (the API answers `/` with the UI
  only for an HTML navigation; without it every F1 smoke was a 404) and allows each request 90 s; the read step already
  gave the first page load the sign-in seconds (120). The SRE agent compares `feature_flag.result.value` with `=~`
  (App Service writes `True`), and ignores `GET /robots933456.txt` 404, App Service's warm-up probe. Previews get an F1
  plan each (template B), so nothing here shares a plan.
- Not proven live: no target has a flag store until flagboard's Terraform (step 5) makes one and grants the factory's
  identity Table Data Contributor; `EntityAlreadyExists` is az's error code as documented, not yet seen.

### 5. Flagboard, built by the factory (F1, F13-F16)

- **New repo idea** on the local board: `kamabery/flagboard`, public, MIT, `--dbProvider none`, `appservice-free`. The
  grill produces PRODUCT.md: apps (one per table), environments, and the flag list per app × environment, with a toggle,
  who and when (an audit row in Table), and the manifest description shown. There is no create/delete in the UI (F8).
  Flagboard's own features are behind its own flags.
- **Its Terraform owns the central flag storage account** (F13): the account, one table per registered app, and the RBAC grants
  (reader for each app's identity, contributor for the register identity). This is the long-lived home on F1; prod
  is applied by hand, never by the factory.
- Registering an app with flagboard: an app is added by a Terraform variable (app name + identity principal id), not
  through the UI. The UI lists what Terraform created.

**Before the idea (Kurt, 2026-12-07).** Five blockers, each settled:

| # | Blocker | Decision |
| --- | --- | --- |
| 5a | The factory refused `db: none` | Allowed (contract, "Targets"); refused with `events`, which has no event store to pair with it. |
| 5b | Hosting was not a scaffold option | A **scaffold option**, `hosting` (`containerapps` / `appservice-free`), refused with `events` or `sqlite` as the template's guards refuse them. `appservice-free` adds a last scaffold command, `factory scaffold-hosting appservice-free`, which sets `hosting` and `location = "westus2"` in every `IaC/envs/*.tfvars` (the canary runs it in process). Not chosen: the bootstrap spec's agent editing the tfvars. |
| 5c | Template auth on App Service, and a `FlagAdmin` role | A template-projects PR first: `Auth__*` wired into `appservice.tf`, plus **generic app-role support** (an `app_roles` variable on the Entra app registration and a role policy in the API), so flagboard only declares `FlagAdmin`. Not chosen: the role built by a flagboard job. |
| 5d | The self-hosted board runs what was last published | **Republish from `feature/28-feature-flags`** before the idea; spec 28 stays one PR. Not chosen: merging steps 1-4 first. |
| 5e | Flagboard's previews need the account its own Terraform creates | A **separate root, `IaC/flagstore`**, in flagboard's repo (the account, a table per registered app, reader and contributor RBAC), applied by hand once after the bootstrap merges. Until then flagboard's previews run manifest-only (step 4 skips with a note); then a human commit points `ephemeral.tfvars` at it, and each preview's identity gets Table Data Contributor on the account. Not chosen: an account made by hand with `az` and imported later; the previews platform owning it. |
| 5f | `--resource Flag` does not build (found by template-projects PR #20's matrix row): the sample's `WidgetsController` becomes a second `FlagsController` | **The factory refuses `resource: Flag`** in the scaffold check, and the grill is told. Not chosen: renaming the template's feature-flag controller. |
| 5g | Flagboard shows each flag's manifest description (S-023 grill: a `Description` column on the row) | Deploy step 6a writes `Description` with the insert and merges it alone into a kept row (`az storage entity merge`), so `Enabled` is never touched. |
| 5h | J-049's merge was refused: the gate's `npm run build` re-sorted `routeTree.gen.ts`, leaving the work dir dirty | Bootstrap AC4b: `git status --porcelain` prints nothing after every Gate command; the builder commits what a command regenerates. |
| 5i | J-050's first preview failed: no bootstrap writes the previews' External tenant (`entra_external_*`), so a human had committed it (sreproof) | `factory scaffold-entra`, a scaffold command after `aspire-addon add auth`, writes the three ids into `IaC/envs/ephemeral.tfvars` from `.env`'s `FACTORY_ENTRA_*`; the canary skips it and writes them itself. |
| 5j | J-051's redeploy was blocked at step 6a: `az storage entity insert --if-exists fail` answers only "ERROR: The specified entity already exists." (read live on `stflags0a5sdp`), never `EntityAlreadyExists` | Both now mean a kept row (contract, "Deploy" 6a). `a1285f6`. |
| 5k | J-051's preview failed twice at step 7b: it put a list with no `/{id}` route on the traced page (`/apps`, behind `apps-list`, which previews turn on), so the miss read was a routing 404 with no log | `builder.md` and the contract's Agents section: a resource the traced page calls answers `<path>/0` with a 404 that logs at Information in an entity scope. J-051 was reworked to add `GET /registered-apps/{name}`. `4af271a`. |
| 5l | Closing S-001 was refused ("no idea I-006"): purge had removed its idea | A close of a session whose idea is gone only closes it, as for a done or abandoned idea (contract, session endpoints). `a65da51`. |
| 5m | `host publish` was refused twice on a locked app folder by a child the old copy started just before `host stop`, which `host stop` does not see | The refusal names each holder from Windows' Restart Manager, `held by PID <pid> (<name>, started <HH:mm:ss>)` (contract, "Host"; SELF-HOST.md). `78cea36`. |
| 5n | J-053 blocked in build: its spec's gate line `terraform -chdir=IaC test` dropped `-var-file=envs/ephemeral.tfvars`, so two runs could never pass, and `edit-spec` took only backlog specs | `edit-spec` also takes a `blocked` job (same target, approve's no-shell check), then Rework; the spec-writer copies a suite's documented command, flags included (contract, "Gate"). |
| 5o | Flagboard's permanent home is prod (Kurt, 2026-12-14: one flagboard, in prod, managing every environment's flags), but every scaffold refused `prod`: `guards.tf`, `infra check` and `infra adopt` | A human opt-in in the template: `production = true` in a hand-applied `envs/prod.tfvars` (template-projects PR #23); flagboard's `prod.tfvars`, state `roots/flagboard/prod.tfstate`, FlagAdmin = Kurt (flagboard PR #12). `deploy.yml` still applies `j<NNN>` only; the factory never applies prod. Prod is applied and redeployed by hand. |

### Out

- Targeting, variants, rollouts, OFREP, flag retirement automation, the cloud board (one release at the end),
  and Phase 6.

## Tests

- Contract-first unit tests (seen red, then green): `factory check flags` with each failure case and a pass, the
  `- Flag:` parser, and `submit_specs`' refusal; the deploy's register-or-skip branch (NSubstitute over the runner).
- Integration: a fixture repo with `flags.json` through the gate.
- Playwright: the idea session shows the flag question (`@smoke` if it is cheap).
- `terraform test` lives in flagboard's repo, not here.

## Done when

- `factory check flags` is a gate line in the contract and the template, and green on a scaffold.
- **Flagboard is live on F1**, built by factory jobs on the local board, and toggling a flag there changes what a
  scaffolded app's preview serves within the TTL.
- **A factory job ships a feature behind a manifest flag**: its spec has `- Flag:`, it passes the gate, its preview shows
  the feature ON (preview env), the SRE agent sees the evaluation, and after the merge it stays OFF in dev until Kurt toggles it.
- Suites green locally (Windows; Linux in WSL), with counts in the PR.

## Done (2026-12-14)

- **The gate:** `factory check flags` is a gate line in the contract and the template, and every flagboard feature job
  (J-050 to J-055) passed it.
- **Flagboard is live** on App Service F1 in prod (https://app-flagboard-prod-iv4zq.azurewebsites.net, `rg-flagboard-prod`,
  on flagboard ad5b849), built by factory jobs on the local board: J-049 bootstrap, J-050/J-051 apps list, J-052 flag
  grid, J-053 toggle, J-054 UI polish, J-055 history. Applied and deployed by hand (5o).
- **A toggle changes what an app serves within the TTL (30 s):** Kurt toggled `prod/apps.low-stock-filter` in flagboard;
  the store changed at 21:18:54Z and prod served `true` at 21:18:57Z; off at 21:19:44Z, served `false` at 21:20:01Z; both
  audited as Kurt. Proven on prod flagboard, a scaffolded app reading its flags through the template's TableFlagProvider,
  not on a preview: J-055's preview was destroyed at its merge before the proof ran. The preview path is the same
  provider reading the `preview` rows.
- **A feature shipped behind a manifest flag:** J-051, `- Flag: apps-list`. Its gate ran `factory check flags --flag
  apps-list`; the SRE agent found `feature_flag.evaluation` for `apps-list` = `True` on the preview; after the merge
  `dev/apps-list` stayed `False` (read 2026-12-14) until Kurt toggled it on in flagboard.
- **Suites:** not re-run for this close-out, which changes docs only (Kurt, 2026-12-14). The factory code merged in PR
  #46 carried its local counts.

## Follow-ups

- Targeting by `enduser.id` (the evaluation context is already passed, F4).
- Stale-flag reporting (a flag ON everywhere for N days) as a lesson or a board note.
- **Stale local tooling** (J-055 round 1): after a template-projects merge, nothing tells the human to reinstall the pack
  and `aspire-addon`, and the devops agent acts on the old rules. The canary fingerprint or `factory host status` could
  compare the installed `aspire-addon` build (`+<commit>`) with template-projects main.
- **The devops agent ran `aspire-addon infra adopt` on a feature job** (J-055 round 1; the Scope check blocked it). The
  deploy-app skill should report an `infra check` finding as a template gap and stop, not adopt.
- **`infra adopt` overwrites `IaC/envs/ephemeral.tfvars`**, wiping values written after the scaffold (`hosting`,
  `entra_external_*`, `flags_table`, `auth_app_roles`, `location`). A template-projects fix: seed it only when missing,
  like `staging.tfvars`, or merge the pack's keys.
- `factory check telemetry`'s `/0` miss replay cannot pass for a sub-resource route with no `{id}`
  (`/apps/<name>/history`; J-055's SRE note).
- Prod is redeployed by hand, so a merged flagboard job is not in prod until someone redeploys; the board has no
  "merged, not in prod" signal.
- Flagboard: the apps-list filter box does not follow `q` on browser Back/Forward (J-054's code review); prod refused 9
  unauthenticated `POST /api/otel/v1/traces` (the browser telemetry relay, 401), not yet diagnosed; the template creates a
  QA user in every environment, prod included (no role there).
