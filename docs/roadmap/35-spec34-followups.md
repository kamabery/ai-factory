# 35: Spec 34's follow-ups: the cloud root at the cloud release, and the HCP tokens

**Status:** roadmap item, written 2026-12-14, not started. It is the last item: part 1 runs with the one cloud release
after every other spec (README, "Both boards at the end"); part 2 runs whenever HashiCorp answers, even before then.
**Branch:** none needed unless a step changes tracked files. **Depends on:** 34 (merged, PR #46); part 1 also on the
last spec and the release image.

## Why

Spec 34 moved previews' Terraform off HCP. Two things could not finish with it (34, Progress, "Follow-ups"):

1. The deployed (cloud) board still runs ai-factory 0.4.5, which deploys through HCP. Its root,
   `factory/infra/cloud`, has its new settings ready but not applied: applying them before a release image would turn
   `FACTORY_DEPLOYS=on` on in code that still calls HCP.
2. `HCP_TOKEN` and `HCP_TEAM_TOKEN` are still valid as far as we know. Revoking them waits on HashiCorp (HCSEC-2026-64).

## Scope

**Part 1: the cloud root, at the cloud release.** Kurt's yes to apply was given 2026-12-14, for the release only.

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
- Delete the cloud vault's `HCP-TOKEN` and `HCP-TEAM-TOKEN` once nothing deployed reads them (the new image does not),
  if part 2 has not already.

**Part 2: the HCP tokens, when HashiCorp answers.**

- Kurt revokes `HCP_TOKEN` (user token) and `HCP_TEAM_TOKEN` in HCP's UI. Claude never asks for a token's value.
- Then Claude deletes every copy (names only, checked 2026-12-14): Windows Credential Manager `ai-factory/HCP_TOKEN` and
  `ai-factory/HCP_TEAM_TOKEN`; the cloud vault `kv-fcloud-3c2b3241` secrets `HCP-TOKEN` and `HCP-TEAM-TOKEN` (soft
  delete, then purge on Kurt's yes); the `app.terraform.io` entry in `%APPDATA%\terraform.d\credentials.tfrc.json`
  (`terraform logout app.terraform.io`).
- Check nothing in the factory still reads `HCP_TOKEN` / `HCP_TEAM_TOKEN` (grep `src/`, `factory/`): the secret store's
  known names may list them, and the contract may still name them.
- If HashiCorp's answer says more leaked than tokens, re-read the HCP-era secrets table below.

## HCP-era secrets (checked 2026-12-14)

| Value | State | Done |
| --- | --- | --- |
| Postgres admin password (`psql-factory-3c2b3241`) | was in HCP state | rotated via az; first preview deploy since proves the login |
| Storage keys: `stfactorymkibsw`, `stflags0a5sdp` | shared-key access off | nothing |
| Cloud SQL admin password | server is Entra-only | nothing |
| `log-factory-platform` shared keys | local auth on | secondary regenerated; primary kept (the platform environment's logs) |
| Preview QA passwords | previews destroyed, state files gone | nothing |

## Done when

- The cloud board runs the release image with the new settings, `@cloud` passes, and one cloud preview deploys.
- `terraform plan` of `factory/infra/cloud` has no changes after the apply.
- Both HCP tokens are revoked and no copy remains on this machine or in the cloud vault.
- 34's Status line and this spec's say so.
