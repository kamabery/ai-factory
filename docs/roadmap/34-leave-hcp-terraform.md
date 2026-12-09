# 34: Leave HCP Terraform (state in Azure Blob Storage, runs in GitHub Actions)

**Status:** backlog, drafted 2026-12-09, not grilled, not started. **Build it only if HCP's outages continue, and only
on Kurt's call** (2026-12-09); it has no place in the run order until then. **Branch:** `feature/34-leave-hcp`.
**Depends on:** 28. Proven on the local board.

## Why

On 2026-12-09 HashiCorp suspended HCP Terraform after finding unauthorized access in it (HCSEC-2026-64). Every deploy
stopped, and so did the Approved queue: `next` reads the HCP variable set for the canary fingerprint. The HCP identities
that Azure trusts (Contributor and User Access Administrator on the subscription) had to be disabled. HCP's status page
lists about a dozen Terraform incidents from August to December 2026, five of them in November.

## What HCP does today, and what would replace it

| HCP does | Replacement to grill |
| --- | --- |
| State and locking (`cloud {}`) | An `azurerm` backend: a container with Entra sign-in, versioning and soft delete, and blob-lease locking. Not the board's account, whose firewall keeps GitHub's runners out. |
| Plan and apply | GitHub Actions, which already dispatches the runs, signed in through OIDC. |
| Destroy, queued through HCP's API (`HcpClient.QueueDestroy`) | A destroy workflow the factory dispatches. |
| The auto-destroy timer | `factory sweep`, or a scheduled workflow. |
| The variable set (`HCP_AZURE_VARSET`) | GitHub variables or tfvars; the canary fingerprint reads those. |
| Outputs (preview urls, QA login, App Insights id) | Read from state, or published by the workflow; secrets must not land in a log or an artifact. |

## Scope (to settle in the grill)

- **Permissions, the main risk.** Near-Owner rights stay inside HCP's runs today. In Actions, the deploy job also runs
  agent-written build code, so apply needs its own job and identity, with no build step in it, and role assignments
  limited by a condition to the roles the templates grant. Agent-written Terraform still runs with that identity.
- **Who can read state.** It holds secrets: one container per target, or one for all; each target's identity scoped to
  its own. The External ID tenant's identity (Graph write) needs the same answer.
- **The state account's own state**, which cannot live in the account it creates on the first apply.
- **Moving what is there.** State can leave HCP only while HCP is up. For the long-lived roots (`factory/infra/state`,
  `llm`, `previews`, `cloud`, and flagboard's `IaC/flagstore`): `terraform init -migrate-state`, or re-import if HCP is
  gone. Previews: destroy them on HCP and start fresh.
- **Who has to change:** template-projects (`IaC/backend.tf`, `deploy.yml`, its docs and checks), the factory (contract
  first, then `HcpClient`, deploy, destroy, canary, `doctor`, `previews-env`; 31 test files mention HCP), and targets
  already scaffolded, which carry the old backend.
- **Settings and secrets:** `HCP_ORG` is the deploy on/off switch and needs a successor; `HCP_TOKEN` and
  `HCP_TEAM_TOKEN` go.
- **Cost:** Actions minutes, for applies and destroys that HCP runs free today, on private targets.

## Out

- The runner reporting a refused `next` as "drained", and the fingerprint's outside call made under the board lock.
  Those are bugs whatever hosts Terraform (proposed as spec 28 step 5o).
- A standby of both backends at once.

## Done when

- The canary and one real job deploy, smoke and destroy with no call to `app.terraform.io`.
- Every long-lived root plans with no changes against its migrated state.
- The HCP tokens, the variable set and the Azure trusts for HCP are gone.
- Suites green locally (Windows; Linux in WSL), with counts in the PR.
