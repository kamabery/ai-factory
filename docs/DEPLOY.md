# Setting up deploys (ephemeral previews)

With deploys on, every job is deployed to a throwaway Azure environment between review and approve:
the approver smoke-tests it, you QA it from Ready for review (**Open preview**, **QA login**), and it is
torn down when the job is merged or discarded, when you press **Tear down**, or, while the job waits in Blocked or Ready
for review, after 24 hours. A rework keeps it, and the next round deploys over it. Production is never deployed. The rules are in
[FACTORY-CONTRACT.md](FACTORY-CONTRACT.md#deploy); this is the one-time setup.

Deploys are **off** until `.env` has `FACTORY_DEPLOYS=on`. Everything else keeps working without it.

Everything in Azure and Entra is Terraform, applied by you under your `az login`, with its state in an Azure storage
account: `factory/infra/tfstate` (that account, and the identity previews' Terraform runs as), then
`factory/infra/previews` (the rest). By hand: the External tenant itself, for the auth add-on (section 2).
`factory previews-env` then copies the results into `.env`, and `factory doctor` checks them.

## Every value, and where it comes from

| Value | Goes in | Where you get it | Section |
| --- | --- | --- | --- |
| External tenant ID | `external_tenant_id` | the External tenant's **Overview** page | 2 |
| `subscription_id`, `tenant_id`, `contact_email` | `local.auto.tfvars` (gitignored) in both folders | `az account show`, your email | 1, 3 |
| `github_owner`, `github_owner_id` | the same | your GitHub name; `gh api users/<owner> --jq .id` | 1, 3 |
| `AZURE_*`, `TF_*`, `ENTRA_APPLY_CLIENT_ID`, `FACTORY_PLATFORM_SERVER_ID`, `FACTORY_ENTRA_*` | `.env` | written by `factory previews-env` | 3 |
| `entra_external_*` (auth add-on only) | the target repo's `IaC/envs/*.tfvars` | `terraform output target_tfvars` | 3 |
| GitHub App permissions | `factory/github-app.json` (unchanged) | already asked for by the App `factory init` creates | 5 |
| `FACTORY_DEPLOYS` | `.env` | you: `on`, last | 3 |
| `FACTORY_TEMPLATES_REPO` | `.env` | `owner/name` of your template-projects repo on GitHub | 6 |

## 1. Terraform's state, and who may apply (`factory/infra/tfstate`)

A preview's Terraform runs in GitHub Actions, in a **locked workflow**: `preview-terraform.yml`, in this repo, which a
target's `deploy.yml` and `destroy.yml` call. Agents write a target's Terraform and its workflows, but not that one, and
Azure lets the **apply identity** sign in only from it, on `main`, called from your own repos. So an agent's branch
cannot apply anything from a workflow of its own.

| `factory/infra/tfstate` makes | Why |
| --- | --- |
| Storage account `stfactorytf<hash>` (Entra sign-in only, versioned, soft delete) with containers `previews` and `roots` | One state file per preview (`previews/<repo>/<env>.tfstate`); `roots` holds the state of the folders under `factory/infra`, and only your own login reaches it |
| App registration `factory-preview-terraform` and its flexible federated credential | The apply identity. It trusts a token only with both your owner id in its subject and the locked workflow's path in `job_workflow_ref` |
| Its roles: **Contributor**, Storage Blob Data Contributor on `previews`, and Role Based Access Control Administrator limited to seven data roles | It creates each preview's resource group, so the grant can't be scoped to one. It can grant a preview's managed identity its registry pull, but not itself Owner |

Write `factory/infra/tfstate/local.auto.tfvars` (gitignored): `subscription_id`, `tenant_id`, `github_owner`,
`github_owner_id`, and `locked_workflow` when this repo is your fork. The account doesn't exist yet, so the first apply
keeps its state on disk, then moves it in:

```powershell
cd factory/infra/tfstate
Set-Content backend_override.tf 'terraform { backend "local" {} }'
terraform init; terraform apply
Remove-Item backend_override.tf
terraform init -migrate-state -backend-config="storage_account_name=$(terraform output -raw storage_account)"
```

Every other folder's `terraform init` takes the same `-backend-config`.

## 2. Entra External ID: the tenant previews sign in with

Only targets with the auth add-on use it; skip this section until you have one. Preview users sign
in against a separate customer-facing tenant, so test accounts never land in your own directory.

**The tenant's admin is whoever creates it.** Create it as the work account you will keep using (factory-admin, say),
never a personal Microsoft account. If that account later loses the name the tenant knows it by (an alias removed, the
account deleted), nobody can sign in to the tenant again; `az login` answers "You can't sign in here with a personal
account", and the only way forward is a new tenant.

You need the **Tenant Creator** role or higher on the subscription.

1. In the [Microsoft Entra admin center](https://entra.microsoft.com), browse to **Entra ID** →
   **Overview** → **Manage tenants**, and select **Create**.
2. Select **External**, then **Continue**. A first external tenant can be a 30-day trial with no
   subscription; for previews choose **Use Azure Subscription**.
3. **Basics:** a **Tenant Name** (e.g. *Factory Previews*), a **Domain Name** (e.g.
   *factorypreviews*; this becomes `factorypreviews.onmicrosoft.com`) and a **Country/Region**
   (can't be changed later).
4. **Add a subscription:** the subscription the previews bill to, and a resource group (create one if
   needed). **Review + Create** → **Create**. Creation can take up to 30 minutes; watch
   **Notifications**.
5. Note its **Tenant ID**: **Settings** (gear, top bar) → **Directories + subscriptions** → **Switch**
   to the new directory → **Entra ID** → **Overview**.
6. Sign `az` in to it as the same account: `az login --tenant <External tenant ID> --allow-no-subscriptions`. Entra
   can take a few minutes to replicate a new tenant; a sign-in refused right after creation usually works a little
   later. Then switch back: `az account set --subscription <subscription ID>`.

The Terraform does the rest inside it: the user flow, the app a preview's Terraform signs in as, and its permissions.

## 3. The setup (`factory/infra/previews`)

Sign `az` in to your Azure tenant as that same work account, and pick the subscription the previews deploy into and
bill to. `az account show` should name the work account, not a personal one: `az` keeps one token cache for every
account you have signed in with, and a later `az login` as someone else changes who Terraform runs as.

```powershell
az login --tenant <your Azure tenant>
az account set --subscription <subscription ID>
az account show --query "{user:user.name, subscription:id, tenant:tenantId}"
```

Write `factory/infra/previews/local.auto.tfvars` (gitignored):

```hcl
subscription_id    = "<subscription ID>"
tenant_id          = "<its tenant ID>"
github_owner       = "<GITHUB_OWNER>"
github_owner_id    = <gh api users/<owner> --jq .id>
external_tenant_id = "<External tenant ID>"   # auth add-on only; leave out otherwise
contact_email      = "<you>"                  # the budget's alerts
```

Then, from that folder:

```powershell
terraform init -backend-config="storage_account_name=<section 1's storage_account>"
terraform plan                 # read it: the platform is about $18 a month (below)
terraform apply
factory previews-env           # AZURE_*, TF_*, ENTRA_APPLY_CLIENT_ID and FACTORY_* into .env
terraform output target_tfvars # auth add-on targets commit these in IaC/envs/{dev,staging,ephemeral}.tfvars
```

Then set `FACTORY_DEPLOYS=on` in `.env` last. `factory doctor` checks the settings (its `previews` line). Re-applying
changes nothing unless something drifted.

What it creates, and why:

| In | Object | Why |
| --- | --- | --- |
| Your tenant | App registration `factory-github-actions` and its service principal; appId → `AZURE_GH_CLIENT_ID` | GitHub Actions builds images into the preview's registry and runs the schema step, so it needs an Azure identity. It signs in with OIDC, so there is no secret to store or rotate |
| Your subscription | **Contributor** for `factory-github-actions` | Each preview lives in its own resource group (`rg-<project>-j<NNN>`) that doesn't exist until the job deploys, so the grant can't be scoped to a group up front. Contributor can build and deploy but can't grant access to others |
| Your subscription | The resource providers the templates deploy to (Microsoft.App among them) | azurerm registers only its own core set, and a new subscription then fails the Container Apps environment (canary-6) |
| External tenant | User flow `preview-signin` (email + password, sign-up allowed) → `FACTORY_ENTRA_USER_FLOW_ID` | The sign-in experience preview apps are attached to |
| External tenant | App registration `factory-preview-terraform`, its service principal and federated credential → `ENTRA_APPLY_CLIENT_ID` | A preview's Terraform run creates its app registration, test users and sign-in wiring in the External tenant, signing in from the locked workflow only, as section 1's apply identity does |
| External tenant | Microsoft Graph **Application.ReadWrite.All**, **User.ReadWrite.All**, **EventListener.ReadWrite.All**, **DelegatedPermissionGrant.ReadWrite.All**, granted (admin consent) | Create the preview's app registration, its QA users, attach the app to the user flow, and admin-consent its delegated scopes (`azuread_service_principal_delegated_permission_grant`; without it the apply fails 403, J-022) |
| `rg-factory-platform` | The shared platform (below) | Previews are about twice as fast to create and six times to destroy |
| Your subscription | Budget `factory-previews` ($50 a month; email at 50, 80 and 100% actual and 100% forecast) | A preview the factory does not get to (it is switched off, or a destroy failed) keeps billing |

The GitHub Actions app has no federated credential here, so it can't sign in from anywhere until a target deploys:
`factory deploy` adds one per target repo (`repo:<owner>/<name>:environment:preview`) under **your** `az login`, so
you need the right to update that app registration. Terraform ignores them.

Contributor on a whole subscription are broad. Use a subscription that
holds only previews, so the factory's identities can't touch anything else.

Other variables (defaults in `variables.tf`): `user_flow_name`, `location` (`centralus`), `platform_resource_group`,
`monthly_budget`, `budget_start_date`, `keyvault_admin_object_id`.

### Adopting an existing setup

Objects made earlier (by the old `setup-azure.ps1` / `setup-platform.ps1`, or in the portal) are imported, not
created: name each in `adopt` in `local.auto.tfvars`, keyed as in `imports.tf`, with its provider's import id, and
`terraform plan` shows "to import" with no changes to Azure. For example:

```hcl
adopt = {
  github_app         = "/applications/<object id>"
  github_sp          = "/servicePrincipals/<object id>"
  github_contributor = "/subscriptions/<sub>/providers/Microsoft.Authorization/roleAssignments/<name>"
  external_graph_user = "/servicePrincipals/<Graph's service principal in the External tenant>/appRoleAssignedTo/<assignment id>"
  external_user_flow = "/identity/authenticationEventsFlows/<flow id>"
  postgres_secret    = "https://<vault>.vault.azure.net/secrets/postgres-admin-password/<version>"
  # ... one per object
}
```

An adopted Postgres server keeps its password (the vault's), and an az-made firewall rule keeps its dated name
(`postgres_azure_rule_name`). Once imported, the blocks are no-ops.

## 4. The shared platform

`j<NNN>` previews share one Container Apps environment, Log Analytics workspace, Key Vault and Postgres
server in `rg-factory-platform`, so a fresh preview takes about 13 to 16 minutes rather than 31, and a destroy
about 4 rather than 26 (measured on canaries 22 and 25; see `docs/PLAN-J022-LESSONS.md`, Phase 7).

**Cost: about $18 a month**, nearly all of it the B1ms Postgres server with 32 GB ($14.02 + $4.16,
`centralus` list prices, 2026-11-06). The environment has no fixed charge on the Consumption plan and
the vault costs pennies. Log Analytics stops ingesting at 0.2 GB a day, near its free 5 GB a month,
because one noisy preview now spends for all of them. The price list also has a $0.10/hour "Environment
Management Hour" meter (about $73 a month) that the billing docs do not name or apply here; check the
first bill for it.

**What is outside this Terraform, and why:**

| What | Done by | Why not here |
| --- | --- | --- |
| Each preview's Postgres login | `deploy.yml` (`psql`, from the GitHub runner) | The locked workflow runs Terraform and nothing else, and its runner is outside the server's firewall; the build's runner has already been let in for the schema step |
| Dropping that login | the next `deploy.yml` run | A destroy is the locked workflow too, so each deploy drops the `preview_*` roles whose databases have gone. A stale role owns nothing, and its database is already gone |

**What previews share:**
- Logs, and the environment's limits.
- One server of 1 vCore and 2 GiB. A preview has its own databases and login, and `PUBLIC` is revoked on
  them, so it cannot reach another's.
- One vault. An app's identity is granted only its own secrets. The workflow's identity can read every
  secret, including `postgres-admin-password`, because it creates the logins.

A fresh preview no longer proves a from-scratch create; `factory canary -Full` does. dev, staging, a
preview in another region and scaffolds made before this keep a full stack of their own.

### Putting it to sleep

Only the Postgres server has a real idle cost (about $14 of the $18 a month), so it is the only thing the factory
stops. Stopped, a flexible server bills only its storage (about $4 a month for 32 GB); the environment, the vault and
Log Analytics cost next to nothing idle already. Azure starts a stopped server again by itself after 7 days.

- **The chip.** With deploys on, the dashboard header shows `platform: awake`, `asleep`, `starting` or `stopping`,
  with **Start** when asleep and **Sleep** when awake. From the CLI: `factory platform status|start|sleep`.
- **Auto-wake.** A canary (its `wake` phase, `waking the platform` on the banner) and a deploy (`waking`, inside the
  attempt) start a sleeping server first and wait for it to be `Ready`, a few minutes. A start that fails counts as a
  failed canary or a failed attempt. A teardown (Tear down, a merge or discard, `sweep`, the canary's own) wakes it
  too, so a preview left half-destroyed can still be cleaned up after Sleep.
- **The guard.** **Sleep** is refused while anything uses the server, and the refusal names it (`platform busy:
  J-039's preview is up`): a canary running or tearing down, a job in deploy, or a preview `waking`,
  `applying`, `up` or `destroying`. Tear previews down first. Nothing sleeps it by itself yet; that is a follow-up.
- **Setup.** `factory platform` finds the server by `FACTORY_PLATFORM_SERVER_ID`, which `factory previews-env` writes
  (run it again after the spec 24 apply). Without it, deploys and canaries work as before and nothing wakes the server.

To remove the platform: remove `platform.tf`'s resources and the `platform` output from the Terraform (or
`terraform destroy -target` them), apply, and set `TF_PLATFORM=null` in `.env`. Previews go back to full stacks.

### A 500 on an idle preview

Previews scale to zero after about 5 idle minutes. The first request through the Static Web App then
answers **500 `Backend call failure`** after about 45 s, and the next ones work (J-027, 2026-11-07). That
is a cold start, not a fault, so reload. Scale-to-zero stays because it keeps idle previews free. The
factory's smoke and the agents' preview checks retry, so it doesn't fail a job.

## 5. GitHub App permissions

The deploy stage pushes workflows, creates each target's `preview` environment and its variables,
sets the repo's variables and dispatches the workflows. The GitHub App that `factory init` creates
already asks for **Workflows**, **Actions**, **Environments**, **Secrets** and **Variables** (read and write),
so there is nothing to add. Details in [GITHUB-APP.md](GITHUB-APP.md).

## 6. `.env`

`FACTORY_TEMPLATES_REPO` is the GitHub `owner/name` of your template-projects repo, where the
Lessons tab proposes template fixes. From its local clone:
`gh repo view --json nameWithOwner -q .nameWithOwner`.

```dotenv
FACTORY_DEPLOYS=on            # set it last: it turns deploys on
# section 3, all written by factory previews-env:
AZURE_GH_CLIENT_ID=...        # the build's identity
AZURE_TENANT_ID=...
AZURE_SUBSCRIPTION_ID=...
TF_STATE_ACCOUNT=...          # the state account, and the identity that applies (section 1)
AZURE_APPLY_CLIENT_ID=...
TF_PLATFORM={ ... }           # the shared platform, as one line of HCL
TF_DEPLOYER_OBJECT_ID=...     # the build's identity again, which each preview's vault lets read its secrets
FACTORY_PLATFORM_SERVER_ID=...  # the server the chip starts and stops
ENTRA_APPLY_CLIENT_ID=...     # these four: auth add-on
FACTORY_ENTRA_TENANT_ID=...
FACTORY_ENTRA_SUBDOMAIN=...
FACTORY_ENTRA_USER_FLOW_ID=...
FACTORY_TEMPLATES_REPO=you/template-projects
```

The factory sets `AZURE_*`, `TF_*` and `ENTRA_APPLY_CLIENT_ID` as variables on each target as it deploys. None is a secret.

## Moving a target off HCP Terraform

Until 2026-12 previews ran in HCP Terraform. A target scaffolded then is refused by the deploy stage, and its job goes to
Blocked, until its `main` has the new workflows. In a clone of the target, on a branch:

1. `aspire-addon infra adopt`, from the current templates. It rewrites `IaC/` and the workflows, `destroy.yml` among them.
2. Put back what it overwrote in `IaC/envs/ephemeral.tfvars`: the `entra_external_*` lines, `hosting`, `include_events`,
   whichever the target had.
3. A target with sign-in: copy the templates' `auth.entra-external.tf` over its own.
4. Merge it to `main`. GitHub dispatches a workflow only once it is there.
5. Merge `main` into any job branch already under way, then **Redeploy** its job.

## Turning everything off

`factory shutdown` is the emergency stop, for when GitHub or Terraform can't be used. It lists every preview's resource
group and the platform's state; `factory shutdown --yes` deletes those groups with `az` and puts the platform to sleep. It
leaves each preview's database on the platform server, its sign-in app and its state file. Terraform should
recreate what is gone on the next deploy of that preview; that has not been tried live.

## The canary

A **canary** scaffolds `kamabery/factory-canary` from the current templates, deploys it to the reserved preview `j000` the way a job's
preview deploys, smoke-tests it, signs in, proves its telemetry and tears it down, in about 15 minutes and no tokens
([TERMINOLOGY.md](TERMINOLOGY.md), "Canary", has its limits). Every job proves itself on its own preview, so a canary runs only when
it can tell more than that (spec 41). No job waits for one before it builds.

| A job's deploy | Canary? |
| --- | --- |
| An existing app, whatever it changes, a new Azure resource included | none: its own preview is the proof |
| A new app's first deploy, the templates' infrastructure as at the last pass | none |
| A new app's first deploy, the templates' infrastructure changed since the last pass | just before the deploy |
| Failed, and the factory's deploy code changed since a deploy last worked | after the failure, before the agent tries again |
| Failed, the templates changed since the last pass, and the job uses them (an app's first deploy, or a diff in `IaC/` or `.github/`) | after the failure, before the agent tries again |
| Any other failure | none: the devops agent works on it |

The templates' infrastructure is what a deploy runs on: `IaC/`, the workflows and their scripts, and the Dockerfiles, by content,
without Markdown and tests. Rebuilding the template pack with nothing changed counts as no change.

On the board:
- **The "canary due" chip** in the header says the next new app's first deploy will run one, and why: `the templates'
  infrastructure changed since pass #32`, or `no pass on record`, with the typical duration (the median of the last passes, or ~15 min).
- **A Canary chip** on a card in Building says its deploy runs one, with the phase (scaffold, deploying 1/3 to 3/3, smoke, sign-in, proving
  telemetry), the minutes so far of the typical, and why. The banner has a link to the deploy's Actions run. A second job that needs a
  canary meanwhile takes that run's result.
- **A card blocked `canary-failed`** means the canary failed, so the fault is the factory's or Azure's and no attempt was used. The card has
  its error and its log (`canary-<n>.log`). Fix the cause, then **Retry deploy**.
- **Run canary** on the banner after a failure runs one by itself (`factory canary -Force`; on the Azure board the dashboard runs
  `canary -Retry` as a runner execution). Run `factory canary -Force` too after changing the preview settings in `.env`, and
  `factory canary -Full` after changing template IaC: only that proves a from-scratch stack.

## The telemetry proof

After the smoke and the sign-in, every preview proves that its telemetry reaches Azure (deploy step 7b, spec 26). The
factory loads the scaffold's resource page in a headless browser (`trace_page_path`, signed in as the QA user when there
is one), then polls the preview's Application Insights every 30 seconds, through `az rest`, for a request for that
page's resource (`url has "items"` for `/items`, or the `trace_resource` output, which an app whose main page is `/` needs) since that load. Only the read asks for it: a probe, even one on a
traced path in an older scaffold, never passes the proof.

It also proves **logs** (spec 27). The list logs at Debug, which a preview does not keep, so the browser replays the
resource call with `/0` (`GET /api/items/0`, with the same bearer token) and expects the 404. The template logs that
not-found at Information under its entity scope. After the request arrives, the factory polls `traces` under that
404's `operation_Id` for a log with `entity.type` and `entity.id` `0`, and `enduser.id` when it signed in. A front end
whose browser makes no `/api/` call (server-rendered) skips the logs proof, noted.

| | |
| --- | --- |
| What it proves | the Azure wiring: the connection string, the exporter, ingestion. Not the spans: the template's AppHost test (`tests/template.apphost.tests`) proves a server span, a DB span and an entity log at build time, and the Workbook shows the full browser → API → DB transaction |
| The wait | `FACTORY_TELEMETRY_SECONDS` (default 600). Ingestion is usually 1-5 minutes, once over 10 (J-043) |
| A miss | a failed attempt, like a failed smoke: `deploy-<a>.log` ends with `## Telemetry` (the app id, the read step's lines, each poll) |
| A pass | the same lines in `jobs/<id>/telemetry-<a>.log` |
| Skipped | a preview without `application_insights_app_id` or `trace_page_path` (scaffolds from before template-projects #13), or with no front end. The deploy passes and the log says why. The canary never skips: for it, a skip is a failure |
| Who reads | locally, the `az` user you signed in as; on the cloud board, its identity's Monitoring Reader on the subscription ([CLOUD.md](CLOUD.md)) |

Re-run it against a live preview with `factory check telemetry <J-NNN>`: it prints the same lines, then
`telemetry: pass`, `telemetry: miss: <why>` or `telemetry: skipped: <reason>`, and exits 1 only on a miss.
`-Read <path>` reads another page of the preview in place of `trace_page_path`.

## The SRE stage

A deploy that passed with its telemetry proven moves the job to `sre` (spec 27), unless the job's diff is docs only;
otherwise it goes straight to `approve` with a `sre skipped: <why>` note. There the **sre** agent judges whether the
job's own feature is observable, using three CLI commands and two read-only `az` commands (the only `az` the headless
allowlist has):

| | |
| --- | --- |
| `factory check telemetry <id> -Read <path>` | the telemetry proof on the job's own page: its request and its not-found log |
| `factory query telemetry <id> -File <kql>` | any KQL against the preview's Application Insights, rows printed as JSON |
| `factory probe dependency <id>` | the advisory resiliency probe: the API's `appdb-connection` points at a dead host (`192.0.2.1`), the revision restarts, the page is read for 60 s, then the Key Vault reference is put back and read again. Its log is `resilience-<n>.log` |
| `az containerapp show` / `logs show` | the API's configuration and console logs |

The agent writes `round-<n>/sre.md`; `factory read-sre` reads its verdict. CHANGES (a telemetry gap in the job's code)
sends the job to the next round, under the reviewers' round limit; PASS goes to `approve`, and the approver reads the
file. Resiliency findings are notes only.

The probe changes Azure, so it saves what it replaces in `jobs/<id>/probe-secret.json` first and always restores in a
`finally`. If the restore fails, the job is blocked (`environment`) with the command to retry it,
`factory probe dependency <id> -Restore`. The probe writes a container app secret: locally that is your `az` user; the
cloud board's identity needs a write role on the previews' resource groups before it can run it (the cloud release
at the end of the roadmap).

## Check it

Approve a small job against a scaffolded target and watch its card: Building shows `deploy r1 · 1/3`,
then Ready for review shows `preview: up` with **Open preview**. A failed attempt leaves
`.factory-runs/jobs/<id>/deploy-<n>.log` with the run's log; `factory deploy-log <id>`
prints the latest.

A target scaffolded before 2026-12 is refused: see "Moving a target off HCP Terraform" above.
