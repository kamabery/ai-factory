# 35: The cloud release: the cloud root, and one job that proves 27 to 36 on the cloud board

**Status:** roadmap item, written 2026-12-14, not started; the cloud proof job added 2026-12-16 (Kurt). One decision is open:
Docker (below), to settle before the release image is built. It is the last item: it runs with the one cloud release
after every other spec (README, "Both boards at the end"). The HCP token work was pulled (Kurt, 2026-12-15): nothing
in Azure trusts HCP any more, so it no longer waits on HashiCorp.
**Branch:** `feature/35-cloud-release` (the Docker decision and the probe's role change tracked files). **Depends on:** 34 (merged, PR #46), the last spec and
the release image.

33 (native app previews) runs before this one but is not part of it: it stays on the local board (Kurt, 2026-12-24).

## Why

Spec 34 moved previews' Terraform off HCP. One thing could not finish with it (34, Progress, "Follow-ups"):
the deployed (cloud) board still runs ai-factory 0.4.5, which deploys through HCP. Its root,
`factory/infra/cloud`, has its new settings ready but not applied: applying them before a release image would turn
`FACTORY_DEPLOYS=on` on in code that still calls HCP.

The release is also the first time the cloud board runs anything from 27 on. The read-only `@cloud` check would not
notice if flags, events or evals were broken there, and neither would a preview deploy that uses none of them.

## Scope

**The cloud root, at the cloud release.** Kurt's yes to apply was given 2026-12-14, for the release only.

- `factory/infra/cloud/local.auto.tfvars` (gitignored, main checkout) already has `settings` = the `previews` root's
  `dotenv` output plus `FACTORY_DEPLOYS=on`, with `HCP_ORG` and `HCP_AZURE_VARSET` gone. Before the apply, compare it
  with `terraform -chdir=factory/infra/previews output -json dotenv` again (a later `previews` apply may have changed
  it), by key and equality only, never printing values.
- With the release's `image` set, `terraform plan -lock=false` first. On 2026-12-14 the settings alone gave 2 add (the
  `preview_state` reader grant on the `previews` container, the dashboard's `post_creation_update` action re-run),
  2 change (the dashboard's and the runner's env), and no destroy of `azurerm_role_assignment.telemetry[0]`. The image
  adds its own changes. Anything else: stop and show Kurt.
- Apply, then `factory init cloud` if the release needs new secrets, then the `@cloud` Playwright check against the
  deployed board. A cloud job's preview deploy is the proof that the cloud board's managed identity can read preview
  outputs from the state account (the new reader grant).
- Delete the cloud vault's `HCP-TOKEN` and `HCP-TEAM-TOKEN` once nothing deployed reads them (the new image does not).

**What the cloud board lacks (found by reading, 2026-12-16; nothing was run).**

| Spec | Gap | Work |
| --- | --- | --- |
| all template targets | A job execution has no Docker (contract, "Limits"). Every scaffold's gate runs `dotnet test <name>.slnx`, which includes the AppHost tests, and they start containers. So no current scaffold can pass its gate there. | The decision below |
| 27, SRE agent | `probe dependency` writes a Key Vault secret in the preview; the cloud identity has `Monitoring Reader` only (27, "Out"). | A role on preview resource groups, in `factory/infra/cloud`, tested |
| 28, flags | Deploy step 6a writes the flag store's table as the factory's identity, which needs Storage Table Data Contributor on that table. No grant for the cloud identity was found. | One grant, beside the one the local identity has (flagboard's Terraform) |
| 29, events | None found: `check telemetry -Event` reads Application Insights (has `Monitoring Reader`) and preview outputs (the new reader grant). | Prove it |
| 31, 36 | Not built yet. | Their own specs design for both boards; this one proves it |

**Decision: gates that need Docker, on a board without it.**

| Option | For | Against |
| --- | --- | --- |
| A. The board without Docker skips them and says so (recommended) | Small. The same tests run on the local board and on a developer's machine. | A cloud job merges with less proof. The skip must be loud: in `gate.log`, on the card and in the PR. The factory decides it, never an agent. |
| B. The cloud runner gets a container host | The same gate on both boards | Container Apps jobs cannot run Docker, so it is a VM or a remote daemon: cost, a network path and a credential to guard |

With A, still to settle: how a gate line says it needs Docker, and that a scaffold's one `dotnet test` line must first be split
(a template and `BootstrapSpec` change).

**One cloud proof job, after the apply and `@cloud`.** A small feature on a target with events (`ai-factory-events`, or its
successor), run on the cloud board from idea to Done. It is one job so that Foundry is paid for once:

- it ships behind a flag and publishes one event, so the grill's `- Flag:` and `- Events:` lines, `submit_specs`, and
  `factory check flags` / `check events` all run in the cloud;
- its preview deploys, step 6a registers the flag, and the SRE agent runs `check telemetry -Event` and `probe dependency`;
- Kurt merges it, and the factory writes its eval (36) to the cloud state, where the Evaluations tab shows it;
- its epic, if it has one, is right on the Epics page (32).

It is an exception to "no live cloud job and no Foundry spend" (README, 2026-11-22): the one live cloud job of the release. Kurt says yes
before it starts. The target needs a `flags_table` in `IaC/envs/ephemeral.tfvars`, or step 6a skips. Parallel jobs (31) need a second
job, so 31 decides whether its cloud proof is a trivial job beside this one.

## HCP-era secrets (checked 2026-12-14)

| Value | State | Done |
| --- | --- | --- |
| Postgres admin password (`psql-factory-3c2b3241`) | was in HCP state | rotated via az; first preview deploy since proves the login |
| Storage keys: `stfactorymkibsw`, `stflags0a5sdp` | shared-key access off | nothing |
| Cloud SQL admin password | server is Entra-only | nothing |
| `log-factory-platform` shared keys | local auth on | secondary regenerated; primary kept (the platform environment's logs) |
| Preview QA passwords | previews destroyed, state files gone | nothing |

## Done when

- The cloud board runs the release image with the new settings, and `@cloud` passes.
- The cloud proof job reached Done with its preview deployed, its flag registered, its event proven in one trace, the probe run and its
  eval written by the factory. What the gate skipped for want of Docker is named in its PR.
- `terraform plan` of `factory/infra/cloud` has no changes after the apply.
- No HCP token remains in the cloud vault.
- 34's Status line and this spec's say so.
