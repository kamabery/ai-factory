# 27: The SRE agent: a live stage after deploy, and logs in the telemetry proof

**Status:** built 2026-12-02; live-proven on the local board 2026-12-03 (canary 50, J-048 through `sre`, the fixed probe); PR open. **Branch:** `feature/27-sre-agent`. **Depends on:** 26. Observability spec 3
of 3. Proven on the local board only; the cloud board gets one release after the last spec (README, "Both boards at
the end", 2026-12-02).

## Why

Spec 26 proves the Azure wiring: the template's own read reaches the preview's Application Insights as a `requests`
row. Two things are still unproven. First, nothing proves the read **logged** anything: the API's log records, with
the structured-logging fields (template-projects #14), could be dropped by the exporter and every check would stay
green (Kurt, 2026-12-01). Second, nothing judges the **job's own feature**: a builder can add endpoints and pages that
log nothing, or log without `entity.type`, and the reviewers only see the diff, never the live preview. Kurt wants
that judged on every deployable job, by an agent working against the live preview, before the approver.

## Decisions

Grilled 2026-11-23 (the SRE proof grill, carried) and 2026-12-02 (all the recommended options).

| Topic | Decision | Not chosen |
| --- | --- | --- |
| Where the logs proof lives | **In `factory check telemetry`.** After the `requests` row, the check also requires the not-found log of a miss read (`<resource>/0`) under that request's `operation_Id`, with `entity.type`, `entity.id` and, signed in, `enduser.id` (see Scope 1). Deploy step 7b and every canary prove logs with no LLM. | The SRE agent only (canaries would not prove logs); both (the agent re-proving the check) |
| Where the agent sits | **A new stage, `sre`, after `deploy` and before `approve`.** It runs live against the preview, which the four reviewers never see. `CHANGES` sends the job back to build. Contract first. | A fifth parallel reviewer (every review waits on the deploy); inside the deploy stage (deploy and SRE findings in one log) |
| What it blocks on | **The job's own feature.** Each page the spec adds or changes, read on the preview, must leave a request and `traces` under its `operation_Id`, with `entity.type` (and `enduser.id` when signed in). A check miss still fails the deploy first, so the agent never sees a preview whose wiring is broken. | Only explaining check misses; re-judging the template's fixed read |
| Resiliency | **Advisory, and the CLI does the probe.** `factory probe dependency <id>` points the API's DB connection at a dead host, reads, and restores in a `finally`. The agent reads its output and comments. It never writes to Azure itself, as agents never push. Never the shared platform Postgres firewall. | Deferring the probe; the agent running `az` writes |
| Agent tools | **The `factory` CLI and read-only `az`** (`az containerapp show`, `az containerapp logs show`), set in its `tools:` / allowed list. **Changed from the grill:** App Insights queries go through `factory query telemetry`, not `az monitor app-insights query`, which needs an az extension (26 chose `az rest` for that reason) and an open `az rest` would allow writes. | `factory` only (cannot dig into a miss); any `az` |
| Rounds | **The job's existing round limit.** `CHANGES` at round < 2 goes back to build (round += 1, reviews reset); at round ≥ 2 the job is `blocked` with `max-rounds`. | Its own limit |
| Model and cost | **Sonnet**, as the grill said. About $0.40-1.20 a round and 10-15 minutes a job. | Opus |
| Which jobs | **Deployable jobs whose deploy reached step 8 with `## Telemetry: pass`.** A bootstrap, a deploy with `## Telemetry: skipped` (older scaffolds), or a round whose diff touches only `*.md` and `docs/**` goes from `deploy` to `approve` as today, with a `note` saying why. | Every deployable job (a skip has no telemetry to judge) |

## Scope

Contract first (`docs/FACTORY-CONTRACT.md`: "The flow", "Board columns and stages", "Job transitions", "Blocked",
"Files", "Agents", "Deploy" 7b and 8, "Canary", "factory commands", "Runner"):

### 1. Logs in `factory check telemetry`

- **The miss read.** After the read step passes on the browser's resource call (`GET /api/Items 200`), the script
  replays that call's path with `/0` appended, with the same request headers (so a signed-in read sends its bearer
  token), through the page's request context. It expects a 404 and prints `step: miss <path>/0 404`. The template
  logs a not-found at Information, inside the action's entity scope: `entity.type`, `entity.id = "0"` and, signed in,
  `enduser.id` (template-projects `specs/structured-logging.md`, D15, proven on J-044).
- **The traces query**, polled after the request row, on the same deadline (`<path>` is the miss read's, without
  `/api`):

  ```kusto
  let op = toscalar(requests | where timestamp > datetime(<start>) and url endswith "<path>"
      | top 1 by timestamp desc | project operation_Id);
  traces
  | where operation_Id == op
  | project timestamp, severityLevel, message,
      entityType = tostring(customDimensions["entity.type"]),
      entityId = tostring(customDimensions["entity.id"]),
      endUser = tostring(customDimensions["enduser.id"])
  | take 20
  ```

- **A pass** needs a row with `entityId == "0"` and a non-empty `entityType`, and when the read step signed in, a
  non-empty `endUser` on it. **Verify live:** J-044's read was anonymous, so `enduser.id` on a signed-in log has not
  been seen in Azure yet; if it lands only on the request, the check reads it there and this spec is corrected.
- A miss names what was missing: `miss: no log under the miss read's request`, `miss: no log with entity.id 0 and
  entity.type`, or `miss: no enduser.id on the signed-in log`. The `## Telemetry` section gains a line per traces poll.
- **No browser call to replay** (a server-rendered front end): `traces: skipped: no /api/ call from the browser`, noted,
  not a miss. The canary's scaffold is an SPA, so the canary always proves logs.
- The canary's `telemetry` phase gets this for free. A template whose miss logs nothing now fails its canary.

### Changed from the grill (2026-12-02, building)

The grill put the logs proof on the template's own read, the list. The list logs at Debug (`WidgetsListed`), which
App Insights never stores in a preview (Information and above), so that check would always miss. The template
already decided how logs are proven: a not-found by id, at Information, under the entity scope (D15). The check
replays the read's call with `/0` for that.

### 2. `factory check telemetry <id> -Read <path>` and `factory query telemetry <id> -File <kql>`

(Built with the CLI's `-Name value` options, not the `--read` and positional forms first written here.)

- `-Read <path>` runs the same proof against a page the caller names, instead of `trace_page_path`, with `<resource>`
  as the path's last segment. It writes nothing to the board. This is how the agent exercises the job's own pages
  without a browser of its own.
- `factory query telemetry <id> -File <kql>` runs one KQL query against the job's Application Insights and prints the
  rows as JSON. Read-only by construction: it only ever posts to `/v1/apps/<id>/query`.

### 3. `factory probe dependency <id>` (advisory resiliency)

- Finds the API container app in the preview's resource group (the one with the `appdb-connection` secret), saves the
  secret's Key Vault reference and identity from `az containerapp secret list`, sets the secret to a connection string
  for an unroutable host (`Host=192.0.2.1;...`, TEST-NET-1), restarts the active revision, and runs the read step.
- Records what the API did: the read step's lines and exit code, and a `start:` line from which the agent queries
  `exceptions` and failed `dependencies` itself (`query telemetry`). **Built:** a SQLite preview, no app with the
  secret, or a secret that is not a Key Vault reference is `probe: skipped: <reason>`, with nothing changed (contract,
  "factory commands").
- **Always restores**, in a `finally`: sets the secret back to `keyvaultref:<uri>,identityref:<identity>`, restarts
  the revision, and re-runs the read step until it answers 200 again. A failed restore blocks the job with flag
  `environment` (the preview is broken, and only a human or the next apply fixes it). A restore is idempotent, so
  `factory probe dependency <id> --restore` exists for a human.
- Output goes to `jobs/<id>/resilience-<a>.log`. Nothing it finds blocks the job.
- **Live check first:** whether `az containerapp secret set` with a `keyvaultref:` value restores the reference exactly
  (Terraform must see no drift on the next apply). If it does not, the probe restores by re-running the job's last
  apply instead, and this spec is corrected.

### 4. The `sre` stage

- **Deploy step 8** moves a job that qualifies (see Decisions, "Which jobs") to `sre`, not `approve`.
- **Transitions:**
  - `deploy → sre`: `factory deploy` passed and the job qualifies.
  - `sre → approve`: `round-<n>/sre.md`'s first line is `Verdict: PASS`.
  - `sre → build`: `Verdict: CHANGES` at round < 2. round += 1, reviews reset to `pending`, as from `review`.
  - `sre → blocked`: `Verdict: CHANGES` at round ≥ 2 (`max-rounds`), the runner's claude ending in `sre`
    (`escalated`), a usage limit (`usage-limit`, resumable to `sre`), or a failed probe restore (`environment`).
  - `blocked → approved` with `redeploy` also covers a job blocked from `sre`: a redeploy re-runs the deploy and then
    `sre`.
- **Board:** `sre` is a Building sub-stage. The card shows `sre` and a chip with its verdict.
- **Built:** the verdict is read by `read-sre <id>` (as `read-decision` reads the approver's) and kept in the job's `sre`
  field for the chip; its event is the `stage` move. Docs-only is judged on the job's whole diff
  (`factory/base...HEAD`, as the scope check reads it), not the round's. A failed probe restore in `sre` blocks the job
  from the probe itself. The simulator's preview has no telemetry outputs, so its deploy job takes the skip path to
  `approve`; Vitest covers the card in `sre`.

### 5. The `sre` agent

- `factory/plugin/agents/sre.md`, `model: sonnet`. Reads `spec.md`, the round's `build.md`, the diff,
  `deploy-<a>.log` and `telemetry-<a>.log`. Writes `round-<n>/sre.md`: `Verdict: PASS|CHANGES`, then
  `## Telemetry` (each page it read, its `operation_Id`, the request and trace counts, the fields seen) and
  `## Resiliency (advisory)` (the probe's findings and a config read: resilience handlers, timeouts, DB retry,
  health endpoints, probes).
- Its tools: Read, Grep, Glob, Write, and Bash limited to `factory check telemetry`, `factory query telemetry`,
  `factory probe dependency`, `az containerapp show` and `az containerapp logs show`. It edits nothing on the job
  branch; a finding goes to the builder through `CHANGES`, as a reviewer's does.
- `/factory run` (the orchestrator skill) runs it after `deploy` and before the approver; the approver also reads
  `sre.md`.

### 6. Docs

DEPLOY.md (step 7b's logs, the probe), TERMINOLOGY ("SRE stage", "Dependency probe"), the dashboard's stage legend,
and the README's last-green line when it lands.

### Out

- A feature with no page (an API-only endpoint, a background handler): the agent judges it from the code and the
  fixed read, advisory only. Driving bare API calls is a follow-up.
- The Workbook and DB/browser spans (the AppHost test and the Workbook cover them).
- The cloud board: no per-spec release (README, 2026-12-02). Its identity has `Monitoring Reader` only, so the probe's
  secret write needs a role on preview resource groups; that is for the final cloud release to add.
- Copying the structured-logging template into old scaffolds.

## Tests

Seen red before green, per `docs/TESTING.md`:

- Unit, the check: `traces` found on the first poll and on a later one; no traces by the deadline; traces without
  `entity.type`; signed in, with and without `enduser.id`; the `traces:` log line; `-Read <path>` choosing the
  resource from the path.
- Unit, `query telemetry`: the body posted, the rows printed, an `az` error that exits 1.
- Unit, the probe: the secret saved, swapped and restored in that order; a read failure during the probe still
  restores; a failed restore blocks with `environment`; `--restore` on its own; the log's lines.
- Unit, transitions: every row above, including the qualifying rules (bootstrap, telemetry skipped, docs-only diff)
  and `resume` to `sre`.
- Integration: the three commands against a stubbed `az` (`FACTORY_AZ_CMD`) and read step (`FACTORY_SIGNIN_CMD`); a
  deploy that ends in `sre`.
- Vitest: the `sre` sub-stage and its chip. Playwright: a smoke-tagged card in `sre` (simulator).
- Live, on the local board (Kurt's yes first): `canary -Full`, which must pass with traces; then one deployable job
  whose feature adds a page, through `sre` to Ready for review, with `sre.md` and `resilience-<a>.log`, and `terraform
  plan` showing no drift on the API's secret after the probe.

## Done when

Every deploy and canary proves its read logged, with the structured-logging fields. Every qualifying job passes an
`sre` stage that read the job's own pages live and judged their requests and logs before the approver saw it, with a
resiliency probe that left the preview as it found it. A `CHANGES` goes back to the builder within the job's round
limit.

## Live proof (2026-12-02/03, local board)

- **Canary 49 failed:** the miss read's log arrived (`traces 2` under its operation) but with no `enduser.id` in
  `customDimensions`, and the preview was destroyed before the rows could be read. Fix (b90fe49): the traces query
  coalesces `user_AuthenticatedId`, where the Azure Monitor exporter puts `enduser.id`, and a logs miss prints its rows.
- **Canary 50 passed:** `step: miss /api/Items/0 404`, then `log: Item not found (entity Item 0, enduser)`, pass in 256 s.
- **The job proof** runs on a new target, `kamabery/sreproof` (Postgres, React, sign-in, resource `Note`), from a New
  repo idea (I-038, bootstrap J-047) and its Tags feature. No existing target could carry it (below).
- **J-048 (Tags) through `sre`:** its first deploy blocked on the External tenant (follow-ups); after the fix it went
  deploy → sre → approve → gate → ready in one round. The SRE agent read `/tags` with `check telemetry -Read`, found
  `log: Tag not found (entity Tag 0, enduser)` and wrote PASS. `secret list`'s `keyVaultUrl` / `identity` fields were
  as assumed, and the restore put back the same versionless Key Vault reference and identity Terraform declares (no
  HCP plan was run to confirm zero drift).
- **The probe tested nothing at first.** The agent's run read 10 s after `revision restart`, while the old replica
  (with its database) still served: telemetry showed every read and Postgres call succeeding. The agent reported the
  result as suspect instead of trusting it. Fixed in d5951b4 (wait for the restart to take over) and 6582dc1 (the
  replica poll's JSON was followed by the containerapp extension's stderr warning, so it never settled).
- **The probe, fixed, run by hand against J-048:** settled in 82 s; with the database gone `GET /api/Notes` answered
  **500 after about 92 s** (repeated 5 s connection attempts to `192.0.2.1`, `NpgsqlException`), so the page sat on
  "Loading notes…". Restore settled in 81 s and the read passed. An advisory finding for the template (fail fast when
  the database is down), not for J-048.

## Follow-ups

- **telproof fails every deploy now.** It was scaffolded between template-projects #13 (telemetry outputs) and #14
  (structured logging), so it has `trace_page_path` but its not-found logs nothing: the logs proof misses. It needs
  the structured-logging template brought in (as J-044 did on a branch) before its next job. recipebox and booklist
  (SQLite, before #13) skip telemetry, so they are unaffected and never reach `sre`.
- **A New repo with sign-in cannot deploy until a human adds the External tenant.** J-048's first deploy blocked
  (`environment`) at the auth add-on's precondition: the bootstrap writes no `entra_external_*` into
  `IaC/envs/ephemeral.tfvars`, though the factory has them (`FACTORY_ENTRA_*`, as the canary uses). Fixed by hand for
  sreproof (its PR #3, then `main` merged into the work clone and `redeploy`). The bootstrap spec (or `checkout`, as it
  commits PRODUCT.md) should write them when `auth` is true.
