# 42: The telemetry check works for an app whose main page is `/`

**Status:** grilled (T1 to T4) and built 2026-12-24; merged (ai-factory PR #70, template-projects PR #32); done: proven live on J-069 (taskgantt, 2026-12-24), whose check read `/` and followed `GET /api/Tasks`. **Branch:** `feature/42-telemetry-check-home-page`, here and in template-projects. **Depends on:** 26 (the telemetry proof), 27 (the miss read).

## Why

Found on J-068 (taskgantt, "Tasks and My tasks", 2026-12-24), before its deploy. The spec moves the tasks to `/` and removes `/tasks`.
After every preview deploy, step 7b signs in, opens the page `trace_page_path` names and follows its API call. For this app neither
value works:

- **`/tasks`, as the template wrote it:** the page is gone, so nothing asks for `/api/Tasks` and the check fails.
- **`/`:** the check takes the resource's name from the page's last segment, and `/` has none. Any `/api/` call then matches,
  so most likely the first one, `/api/auth/config`. Its miss read (`/api/auth/config/0`) logs nothing about an entity, so the check
  fails later, with a misleading reason. This is from reading `signin-smoke.mjs` and `TelemetryProof.cs`; it has not been run.

Nobody in the job could fix it either. `trace_page_path` is in `IaC/outputs.tf`, the spec had `IaC/**` out of scope, and the devops
agent could not tell whether the check signs in (it does).

**The workaround on J-068:** `/tasks` stays as a redirect to `/`. An app should not need a route only for the factory's check.

## Decided (Kurt, 2026-12-24)

| | Decision | Not chosen |
| --- | --- | --- |
| T1 | A template output, `trace_resource`, names the resource; without it, the page's last segment as today | Working it out from the page's calls |
| T2 | `/` with no resource named fails at once and says which output to set | Skipping the check |
| T3 | The spec writer puts `IaC/outputs.tf` in scope when the page moves, and the builder sets it | `IaC/outputs.tf` in scope for every job |
| T4 | `aspire-addon infra check` reports a trace page that no route answers | Leaving it to the deploy |

`check telemetry -Read <page>` ignores `trace_resource` unless it names the trace page itself.

## As drafted

1. **Name the resource apart from the page.** A template output beside `trace_page_path`, such as `trace_resource = "Tasks"`: the check opens
   the page and waits for that resource's call. Without the output it takes the page's last segment, as today.
2. **`/` with no resource named fails at once,** saying which output to set, instead of matching any call.
3. **The spec-writer and the builder know about it.** A spec that moves or removes the page in `trace_page_path` puts
   `IaC/outputs.tf` in its Scope, and the contract's builder rule ("keeps the telemetry proof's read working") covers a page that moves.
4. **Caught before the deploy.** `aspire-addon infra check` reports a `trace_page_path` that no front-end route answers
   (the devops agent's suggestion on J-068).

Other users of the same page: `factory check telemetry -Read`, `check events`, and the SRE agent's dependency probe.

Two halves: the factory (the check, the contract, the agents), and template-projects (the output, `infra check`). Existing apps have no new
output, so they keep today's behaviour until they need it.

## Done when

- An app whose resource is on `/` passes the check, signed in, with no extra route.
- `/` with no resource named fails with the output to set.
- An app without the new output is checked as today.
- Each test is seen red, then green, and it is proven on one live preview.
- The redirect in taskgantt can go.
