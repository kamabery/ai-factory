# 34: Leave HCP Terraform (state in Azure Blob Storage, runs in GitHub Actions)

**Status:** **done, merged in PR #46 (2026-12-14), with spec 28's code.** Left: the cloud root's `local.auto.tfvars` at the
cloud release, and revoking `HCP_TOKEN` and `HCP_TEAM_TOKEN` once HCP answers: both are [spec 35](35-spec34-followups.md). Drafted 2026-12-09, grilled 2026-12-10 (L1-L8 below). **Branch:** `feature/34-leave-hcp`, worktree `D:\code\ai-factory-34`, cut from spec
28's tip (c461790).
**Depends on:** spec 28's code (L8); 28's remaining work is paused until step 6. Proven on the local board's code.

## Why

On 2026-12-09 HashiCorp suspended HCP Terraform after finding unauthorized access in it (HCSEC-2026-64). Every deploy
stopped, and so did the Approved queue: `next` reads the HCP variable set for the canary fingerprint. The HCP identities
that Azure trusts (Contributor and User Access Administrator on the subscription) had to be disabled. HCP's status page
lists about a dozen Terraform incidents from August to December 2026, five of them in November.

## Decisions (grilled 2026-12-10)

| # | Question | Decision |
| --- | --- | --- |
| L1 | Where Terraform runs | GitHub Actions, for target previews. The five long-lived roots stay hand-run. |
| L2 | Apply's permissions | **Locked apply, same subscription.** Apply and destroy run in a reusable workflow in a repo agents do not write to, with no build step, as a new identity Azure trusts only from that workflow. Contributor, plus granting only the seven data roles the templates use. A separate job alone is no guard: `deploy.yml` runs from the job's branch, so an agent could edit it. |
| L3 | State layout | One new storage account (Entra sign-in only, versioning, soft delete), two containers: `previews` (the apply identity; one state file per repo and environment) and `roots` (Kurt's az login only). |
| L4 | The five roots | **Re-import all five now** from live Azure; the first preview waits. HCP's copies are not migrated. |
| L5 | Teardown and outputs | `factory sweep` also destroys previews past their 24 hours. The factory dispatches a destroy workflow at the commit it last applied, and reads outputs from the state blob. Backup: a manual `factory shutdown` (below). |
| L6 | Scaffolded targets | **flagboard only** (Kurt, 2026-12-10; first all eight). The other seven, todoapp-two, telproof, sreproof, recipebox, booklist, pantry and factory-proof, are test repos and stay unmigrated. Until migrated, the deploy stage refuses a target with a message naming the fix. |
| L7 | When 28 and J-053 resume | After step 6. |
| L8 | Branch | Cut from spec 28's tip. The locked workflow goes to main first, in its own small PR. 34 merges with 28's code, or after it. |

**`factory shutdown`** (Kurt asked for a script to "shut everything down"; this scope is Claude's reading, not yet
confirmed): lists what it would remove and acts only with `--yes`. Deletes every preview and canary resource group through
az, with no GitHub or Terraform, then sleeps the platform. Leaves the roots' resources, the board's state and the cloud
board alone; leftover databases and External ID apps are the next `sweep`'s.

## The trust spike (2026-12-10): it works

A throwaway repo and Entra app, with one flexible federated credential (Graph beta; `azuread` already has the resource):
`claims['sub'] matches 'repo:kamabery@4068035/*' and claims['job_workflow_ref'] matches
'<owner>/<repo>/.github/workflows/locked.yml@refs/heads/main'`.

| Caller | Azure |
| --- | --- |
| The locked workflow `@main`, from main and from an agent branch | signed in |
| Another reusable workflow on main; a job in the branch's own workflow; the branch's edited copy of the locked workflow, by path and by `@branch` | refused |
| The locked workflow `@main`, with the credential's `sub` set to another owner id | refused |

What it means for the build:
- **The `sub` half is required.** ai-factory is public, so anyone can call its workflow; only `sub` keeps other owners out.
- **The workflow must not trust its inputs.** An agent's branch can call it with any: take the state key from
  `github.repository`, and refuse an environment that is not `j<NNN>` (dev and staging: not for now, Kurt 2026-12-10).
- Not tested: an environment-scoped job (its `sub` differs, but the pattern covers it), and a caller in a different repo.

## Progress

- **Step 1 done** (2026-12-10): `factory/infra/tfstate` applied, its own state in `roots`.
- **Step 2 done** (2026-12-10): all five roots re-imported, each planning with no changes. `previews` also made the External
  ID tenant's apply app. The state files HCP holds are now unused.
- **Step 3 built** (2026-12-10): the locked workflow (ai-factory PR #45), the template (template-projects PR #22), and here the
  contract and the factory code. Deploys are now turned on by `FACTORY_DEPLOYS=on`. Nothing has run on GitHub or Azure yet.
- **Step 4 done** (2026-12-10): canary #1 passed on the new path (deploy 9m40s, smoke, sign-in, telemetry), with
  `TF_PLATFORM` and the External ID apply app; `destroy j000` took 3m07s and left no state file and no resource group.
- **Step 5 done** (2026-12-10): flagboard migrated (flagboard PR #10). Its previews now also give the QA user `FlagAdmin`.
- **Step 6 done** (2026-12-10): the three HCP apps (two in the subscription's tenant, one in the External ID tenant) and their
  four role assignments are deleted. Spec 28 and J-053 can resume.
- **Live on the board** (2026-12-14): the template pack and `aspire-addon` reinstalled from template-projects d0c77de,
  `previews-env` and `FACTORY_DEPLOYS=on` in the live `.env`, the board republished from this branch (5b258ac). Canary 53
  failed on a Static Web Apps "content distribution" error; canary 54 passed. J-053 then built, deployed, smoked and was
  accepted (flagboard 78d44ec). Its first destroy failed on a 404 from Graph deleting the SPA redirect URIs a second after
  the service principal went (the app still existed); `factory destroy J-053` succeeded. First "done when" item met.
- **Done-when checks** (2026-12-14): main merged in. `terraform plan` (read-only, no lock): tfstate, state, previews, llm and
  flagboard's `IaC/flagstore` have no changes; `cloud` would destroy its Monitoring Reader grant, because step 3 keyed the
  grant on `FACTORY_DEPLOYS=on` and its `local.auto.tfvars` still sets `HCP_ORG` instead. That is the tfvars change already
  left for the cloud release, not drift in Azure. `factory shutdown` (list only) matched live Azure: no preview groups, the
  platform awake. `IToolRunner.Gh` and `FACTORY_GH_CMD`, which only set HCP's `TF_API_TOKEN`, are gone.
- **HCP gone** (2026-12-14): `HCP_ORG` and `HCP_AZURE_VARSET` out of the live `.env`; `TF_CLOUD_ORGANIZATION` and the
  `preview` environment's `TF_API_TOKEN` deleted from all nine target repos; flagboard's READMEs rewritten. The platform's
  Postgres admin password is rotated through az (Terraform ignores it on the server and in the vault). Left: the cloud
  root's `local.auto.tfvars` at the cloud release, and revoking `HCP_TOKEN` and `HCP_TEAM_TOKEN`, which waits on HCP.
- **Follow-ups** (2026-12-14): the cloud root's `local.auto.tfvars` `settings` is now `previews`' `dotenv` output plus
  `FACTORY_DEPLOYS=on` (HCP keys gone). Its read-only plan: 2 add (the `preview_state` reader grant, the dashboard's
  update action re-run), 2 change (both containers' env), no destroy of the telemetry grant. Not applied: that waits for
  the cloud release, as the deployed 0.4.5 image still deploys through HCP. HCP-era state secrets checked: the storage
  keys are dead (shared-key access off), the cloud SQL is Entra-only, the Postgres password is rotated, and
  `log-factory-platform`'s secondary shared key is regenerated (the primary feeds the platform environment's logs, kept).
  `HCP_TOKEN` and `HCP_TEAM_TOKEN` wait on HCP: when revoked, delete them from Windows Credential Manager
  (`ai-factory/HCP_*`), the cloud vault (`HCP-TOKEN`, `HCP-TEAM-TOKEN`) and the Terraform CLI's `app.terraform.io` login.
- Found: while HCP is down, each board page load waits 100 s on the canary fingerprint's HCP call and holds every other API
  call behind it (`CanaryDue`, `ApiGate`). Step 3 takes the call out.

## Accepted risks

- Contributor covers the whole subscription, so agent-written Terraform can still reach storage account keys, and can
  grant itself vault secret access: the factory's state and the cloud board's vault are reachable, as they were under HCP.
  Only a separate subscription for previews closes it (not chosen now).
- All targets share one apply identity, so one target's Terraform can read another's preview state.
- The locked workflow refuses Terraform that runs a program (a provisioner, an unknown provider, a committed provider
  binary), but what Terraform alone can do with the apply identity is the point above.
- With the factory off, an expired preview runs until it is back. The $50 budget email is the backstop.

## Build order

1. **State account and apply identity**, in a small new root that depends on none of the five. Its first apply uses local
   state, then migrates into the account. The trust is proven (2026-12-10, below).
2. **Re-import the five roots**: `factory/infra/state`, `llm`, `previews`, `cloud`, and flagboard's `IaC/flagstore`. Each must
   plan with no unexpected change before any apply. `previews` loses its HCP parts.
3. **The locked workflow (its PR to main), the template and the factory code**, contract first.
4. **A canary, up and down**, run from this worktree against a separate state folder. The board keeps its current build until
   step 6: once it runs the new code and a canary passes, the runner takes J-053, and nothing can hold a job in Approved.
5. **flagboard** migrated.
6. **Delete the HCP identities** and their Azure grants. Spec 28 and J-053 resume.

Follow-ups: rotate the secrets HCP's state held, the shared Postgres admin password first. Rotate or revoke `HCP_TOKEN` and
`HCP_TEAM_TOKEN` once HCP answers.

## Out

- The runner reporting a refused `next` as "drained", and the fingerprint's outside call made under the board lock.
  Those are bugs whatever hosts Terraform (proposed as spec 28 step 5o).
- A standby of both backends at once.

## Done when

- The canary and one real job deploy, smoke and destroy with no call to `app.terraform.io`. The real job is J-053, after
  step 6.
- Every long-lived root plans with no changes against its state in the new account.
- flagboard is migrated.
- `factory shutdown` is tested, and its list has been checked against live Azure.
- The HCP settings, code and Azure trusts are gone. The tokens are revoked, or noted as waiting on HCP.
- Suites green locally (Windows; Linux in WSL), with counts in the PR.
