# 26: Telemetry proof: `factory check telemetry` on a preview, and the canary runs it

**Status:** done. Merged in PR #42 (2026-12-01). Live-proven 2026-12-01 on the local board: J-046's deploy (`check telemetry J-046`: `GET Notes 200`) and canary 48 (`GET Items 200`, pass in 3 s). Cloud board: ai-factory 0.4.5 (PR #43) applied, `@cloud` 4/4 (2026-12-02). **Branch:** `feature/26-telemetry-proof`. **Depends on:** 25,
and template-projects #13 (Workbook and proof outputs), #15 (`/alive` probes, AppHost telemetry test) and #16 (events
host telemetry), all merged. Observability spec 2 of 3; 27 (the SRE agent) reads what this writes.

## Why

The template now proves its instrumentation at build time: `tests/template.apphost.tests` drives the `aspire` CLI and
asserts on a server span, a DB span and an entity log (template-projects #15, #16). What nothing proves is the Azure
wiring: the connection string, the Azure Monitor exporter and ingestion into the preview's Application Insights. J-043
proved it once, by hand, with KQL through `az rest`. Kurt wants that proof standing and repeatable: on every preview,
and on every canary, so a template change that breaks it is caught before a real job pays for it.

template-projects' `aspire-telemetry-test` D9 slimmed this spec to the Azure wiring only. The full browser, API and DB
transaction stays in the Workbook for a person to look at, and with the SRE agent (27).

## Decisions

Grilled 2026-11-30.

| Topic | Decision | Not chosen |
| --- | --- | --- |
| What it proves | **A request arrived**: one `requests` row in the preview's App Insights with a timestamp after the read step started. Probes hit `/alive`, which is untraced (template D8), so nothing else makes such a row. | Request + DB span under one `operation_Id`; the full browser→API→DB KQL from the Workbook spec |
| What makes the request | **A Playwright read step**: load `<urls.frontend><trace_page_path>` and wait for the page's `GET /api/...` to answer 200. It signs in first when the scaffold has auth (the canary does). | A plain HTTP GET from the CLI (an auth scaffold answers 401, and it would never give a browser span) |
| When, and what a miss does | **Deploy step 7b on every preview, and the canary after its smoke. Both block.** A miss after the wait is a failed attempt, like a smoke failure, and `deploy-<a>.log` ends with a `## Telemetry` section. | Canary only; advisory on jobs until 27 |
| The wait | **Poll every 30 s for up to `$env:FACTORY_TELEMETRY_SECONDS` (default 600).** Ingestion is usually 1–5 minutes and was once over 10 (J-043). | 5 or 15 minutes |
| A workspace without the outputs | **Skip, noted.** With no `application_insights_app_id`, no `trace_page_path` or no front end, `## Telemetry` says `skipped: <reason>` and the deploy passes. Older scaffolds (todoapp, recipebox) skip. The canary always has all three, so for the canary a skip is a failure. | Failing every deploy without them |
| The query | **`az rest --resource https://api.applicationinsights.io`** against `/v1/apps/<application_insights_app_id>/query`, as J-043 ran it. No az extension, no new package. | `Azure.Monitor.Query` in process |
| Who may read | Locally the CLI runs as the signed-in `az` user. **The cloud board's identity gets `Monitoring Reader` at subscription scope** (previews are resource groups HCP makes per job), test-first. **Correction to the grill:** the grill said "via `factory/infra/previews`", but the cloud identity (`azurerm_user_assigned_identity.factory`) is in `factory/infra/cloud`, where spec 24 put its platform role too, so the grant goes there. Kurt confirmed (2026-12-01). | A role per preview resource group |

### Changed from the grill (live, canary 42, 2026-12-01)

Canary 42 passed for the wrong reasons. Its scaffold came from a template pack installed before template-projects #15,
so its probes still hit the traced `/openapi/v1.json`, and "any request" matched a probe. Its read step also passed on
`GET /api/auth/config`, not the items list. So the query now asks for the read's own resource, `url has "<resource>"`
(the last segment of `trace_page_path`), and the read step waits for that resource's `/api/` call. A probe can no
longer pass the proof, even on a scaffold older than the `/alive` probes.

### Changed from the grill (live, J-046, 2026-12-01)

`factory check telemetry J-046` ran against a preview whose API had scaled to zero. The browser asked for its `/api/`
calls, but none answered within 15 seconds, so the read step took the page for server-rendered and passed. Nothing
reached Application Insights, and the proof missed after 600 seconds. A hand-sent `/api/notes` landed in about 10
seconds, so the wiring was fine. The read step now counts the calls the browser asks for, not the answers, and waits
for an unanswered one up to the sign-in seconds.

### Changed from the grill (live, canary 44, 2026-12-01)

Canary 44 signed in, read `GET /api/Items 200`, and no request for `items` reached its Application Insights in 600
seconds. The log could not say whether the resource got nothing or only other requests, and the stack was destroyed. A
local scaffold of the same pack, exporting to a live Application Insights, landed anonymous and signed-in requests. So
a miss now runs one more query, every request since the start by name and role, and logs it as `arrived:` lines.

Canary 46 then missed with `arrived: nothing`: not one request, of any name, reached the resource. Its Log Analytics
workspace had a `createdDate` weeks old. Destroying a preview soft-deletes the workspace for 14 days, and the next
same-name create recovers it; Application Insights on a recovered workspace recorded nothing. The template now deletes
a `j<NNN>` preview's workspace for good on destroy (template-projects #17). Canary 48, on a purged workspace, passed
on its first poll.

### Changed from the grill (live, canary 45, 2026-12-01)

The runs list taken before the dispatch came back empty, so the factory took an old successful run for the new one. A
runs list that does not answer 200 now fails the attempt (contract, "Deploy" step 5).

## Scope

Contract first (`docs/FACTORY-CONTRACT.md`, "Deploy", "Canary", "factory commands"):

- **`factory check telemetry <J-NNN>`**: reads the job's preview outputs (`application_insights_app_id`,
  `trace_page_path`, the front end) from its deploy record. It runs the read step, then polls the KQL below until a
  row comes back or the wait runs out. It prints `pass`, `miss` or `skipped: <reason>`, with the elapsed time and the
  row's `operation_Id`, `name` and `resultCode`. It exits 0 on a pass or skip and 1 on a miss. Deploy step 7b and the
  canary call the same service, so a person or the SRE agent (27) can re-run it by hand.
- **The KQL** (`<start>` is when the read step started, less a minute for clock skew):

  ```kusto
  requests
  | where timestamp > datetime(<start>) and url has "<resource>"
  | project timestamp, operation_Id, name, resultCode, cloud_RoleName
  | take 1
  ```

- **The read step:** `factory/scripts/signin-smoke.mjs` gains `--read <path>`. After a sign-in passes (or at once,
  with no `--user`, for a scaffold without auth), it loads `<url><path>` and waits for a `/api/` response with status
  200. Then it prints `step: read <path> 200` and the time it started. One script keeps the sign-in steps in one
  place. `$env:FACTORY_SIGNIN_CMD` still replaces it in tests.
- **Deploy step 7b**, after 7a: it runs `check telemetry`. A miss is a failed attempt, recorded as smoke failures are
  (`deploy-<a>.log`'s `## Telemetry`: the app id, the read step's lines, each poll's row count, the elapsed time). A
  pass leaves the same lines in `jobs/<id>/telemetry-<a>.log`.
- **Canary:** a new phase, `telemetry`, after `signin`. A miss or a skip fails the run, with the same section in its log.
  The dashboard's canary banner phase list gains `proving telemetry`.
- **Cloud board:** `factory/infra/cloud` assigns `Monitoring Reader` at subscription scope to the factory identity,
  test-first. The runner image already has `az` and Playwright.
- **Docs:** DEPLOY.md (step 7b, the setting, what a miss means and how to re-run it), CLOUD.md (the role),
  TERMINOLOGY ("Telemetry proof"). The README's last-green line when it lands.

### Out

- The SRE agent, resiliency probing, and reading the check's result in an agent prompt (27).
- DB or browser spans in the check (the AppHost test proves them at build time; the Workbook shows them in Azure).
- Copying the template's Workbook and outputs into old scaffolds.

## Tests

Seen red before green, per `docs/TESTING.md`:

- Unit (the check's service, with a faked tool runner): a pass on the first poll and on a later one; a miss after the
  wait (`FACTORY_TELEMETRY_SECONDS` honoured, with no real sleep); skipped for each missing output; the canary turning a
  skip into a failure; the KQL's `<start>` taken from the read step less a minute; an `az rest` error that is a miss
  (not a crash) and is logged; a read step failure that is a miss, with no query run; the `## Telemetry` section's
  lines.
- Deploy: step 7b runs after 7a, a miss fails the attempt (and on attempt 5 blocks with `deploy-failed`), and a pass
  writes `telemetry-<a>.log`. Canary: the `telemetry` phase and its failure.
- Integration: `factory check telemetry` against a stubbed `az` (`FACTORY_AZ_CMD`) and a stubbed read step
  (`FACTORY_SIGNIN_CMD`).
- The script: `--read` with and without `--user`, against a local page (a Playwright test beside the sign-in smoke's,
  if one exists; otherwise one in `factory/tests/dashboard`).
- Vitest: the banner shows `proving telemetry`.
- Terraform: `factory/infra/cloud`'s `Monitoring Reader` assignment, `terraform test`.
- Live, on the local board (Kurt's yes first): `canary -Full`, which must pass with the `telemetry` phase, then one
  deployable job whose deploy log shows `## Telemetry: pass`. Cloud board: the release applied and `@cloud` green.

## Done when

Every preview with the proof outputs, and every canary, shows a request arriving in its Application Insights. A miss
fails the deploy or the canary with a log that says what was looked for. `factory check telemetry <id>` re-runs it by
hand. The cloud board's identity can run it. DEPLOY.md says what it proves and what it does not.

## Follow-ups

- 27: the SRE agent reads `telemetry-<a>.log` and investigates a miss.
- **27: logs, not only a request** (Kurt, 2026-12-01). This spec proves a `requests` row arrived; it does not prove the
  Playwright smoke produced any logs. 27 adds it, blocking like the rest of telemetry: the read's request has `traces`
  rows under its `operation_Id` (the API's log records, with the structured-logging fields: `entity.type`/`entity.id`,
  `enduser.id` when signed in), and a request with none is a miss the agent investigates. Whether the deterministic
  check (`factory check telemetry`) or the agent queries `traces` is 27's grill to decide.
- **Concurrent applies collide on the shared user flow** (canary 43, 2026-12-01): the canary and J-046 applied at once, and
  linking the canary's app to the External ID user flow failed with `400 AADB2C: IncludeApplication list should have
  disctinct appIds`. Two previews applying together can clash there. Not this spec's; a devops follow-up.
- **Provider downloads flake in `terraform init`** (J-046 attempt 1, canary 47): `microsoft/msgraph v0.6.0: github.com:
  bad response code: 618`. A retry passed both times. A devops follow-up: retry `init` on a provider install failure.
