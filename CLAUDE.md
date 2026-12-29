# ai-factory

This repo is **the factory**, a Claude Code software factory, as in the ZazenCodes
"Build Your Own AI Software Factory with Claude Code" video. It builds GitHub target repos, and new
targets are scaffolded from `D:\code\template-projects`. A `/factory` skill orchestrates
spec, build, four parallel reviewers and an approver; ideas are grilled and specced in a
dashboard idea session (`claude -p` on the run mode's provider, with the idea tools as an MCP server;
no API key), or in the CLI fallback, an interactive
`/factory:idea` session. The run mode picks the LLM: `local` (the default) runs jobs on the
subscription, and `cloud` (`FACTORY_MODE=cloud`) runs jobs and idea turns on Claude in Microsoft
Foundry, keyless through Entra ID (`docs/FOUNDRY.md`). Nothing picks a provider per job. Each job's branch is deployed to an ephemeral Azure preview
through Terraform in GitHub Actions before the approver (`docs/DEPLOY.md`), and what is found wrong after a merge
is an issue on the Issues tab until it is fixed. A deterministic .NET control plane (the `factory` CLI)
owns state, the gate and the merge. A local dashboard is where the human works the factory:
backlog specs edited and approved by drag and drop, and finished work reviewed, merged and cleared.

The design rationale is in `D:\code\main-vault\ai-engineering\software-factories-agentic-os-and-harnesses.md`
and `...\build-your-own-ai-software-factory-with-claude-code.md`. How to build the rest of it is in
`docs/BUILD-GUIDE.md`.

## Vault ideas

When the Obsidian checkout is available, start at
`D:/code/obsidian/main-vault/knowledge/long-horizon-ideas/ai-factory/index.md`.
Consult the linked subject notes during roadmap reviews and spec drafting.
Use the existing factory approval flow for specs.

## Factory rules

- **`docs/FACTORY-CONTRACT.md` is the source of truth** for stages, transitions, file layout,
  `board.json`, `events.jsonl` and verdict headers. Change it first, then the code.
- **Every state change goes through the `factory` CLI** (`src/factory/Factory.Cli`). Never edit
  `.factory-runs/board.json` or `events.jsonl` by hand or with a file tool, not even to "fix" one.
  If the CLI refuses a transition, that is the factory working; escalate rather than route around it.
- **`.factory-runs/` is gitignored on purpose.** Factory state must never dirty the release checkout.
  In the source video, a modified `backlog.md` blocked an approved merge. Don't move state into
  tracked files.
- **Approval is not merge.** The approver's `APPROVE` only moves a job to `gate`, and a green gate
  only moves it to Ready for review. Only a human accepts: a drag to Done runs `factory merge`,
  which still requires a green gate and a clean tree, or the human merges the PR on GitHub, which
  `sync-prs` records as Done (an ungated head is noted, not refused).
- **The dashboard's write endpoints are thin `factory` wrappers.** The server (`Factory.Server`) holds no
  transition logic of its own.
- **Targets are GitHub repos (`owner/name`), and every job builds in its own temp clone**,
  `<work>\jobs\<id>` (`$env:FACTORY_WORK`, else `%TEMP%\ai-factory`), one job at a time unless `FACTORY_MAX_JOBS` allows more. The
  clone is deleted when the job reaches Done (its PR merged) or is discarded. Only the `factory` CLI
  holds the GitHub PAT (`.env`) and pushes; agents never push.
- **No agent weakens the thing that judges it.** Factory jobs never edit `factory/`, `.claude/`,
  `docs/FACTORY-CONTRACT.md` or test assertions in order to pass. Changes to the factory itself are
  made by a human session, not by `/factory`.
- **Previews are never production.** The deploy stage applies only `j<NNN>` previews; dev and
  staging are ready to deploy by hand, and nothing in the factory deploys prod.
- **Tests are seen red before green**, and follow `docs/TESTING.md`: unit-first .NET (DI, NSubstitute,
  AutoFixture, coverage gates), Playwright as a smoke set with the whole suite on demand, and `terraform test` for
  `factory/infra`. The repo has no PowerShell (specs 12, 20 and 16). Gate lines run with
  no shell: a program and its arguments, with `factory check file` for file checks (contract, "Gate").
  **Tests run locally before a PR, never in CI**: the repo has no test workflows (Actions cost), and the
  PR description carries the local counts.
- **Before a PR, review the branch** with `/code-review medium main...HEAD`, telling it to go through every item `factory checklist` prints as well.
  Fix what one person using it normally would hit; say in the PR what you left. Jobs get the same review from `factory deep-review`
  (contract, "The deep review").

## Commands

```powershell
dotnet build src/factory                     # builds the factory CLI: put artifacts/bin/Factory.Cli/debug on PATH as `factory`
factory serve                                # dashboard on a random localhost port it prints; --port N to fix one
factory host status | stop | start           # the self-hosted board, a Windows service on 41317 (docs/SELF-HOST.md)
dotnet run --project src/factory/Factory.Cli -- host publish   # republish this checkout to it (stopped first); the republish skill
factory idea <owner/name|I-NNN>              # CLI fallback for the dashboard's New idea: grill -> brief -> specs -> you approve
factory runner                               # drains the Approved queue; the dashboard's watchdog starts it for you
factory checklist                            # what the deep review never skips; add, reword, on, off, remove (the Checklist tab)
factory issue                                # what was found wrong after a merge, one entry each until it is fixed (the Issues tab)
factory status                               # the board as text; every command is in the contract's "factory commands"
dotnet run --project src/factory/Factory.TestGates   # unit + integration tests, tier counts, coverage gates
dotnet run --project src/factory/Factory.AppHost   # the dashboard (port 4317) and a runner together, under Aspire
cd src/factory/Factory.Dashboard; npm test; npm run build   # the SPA's Vitest gate, then its build into factory/dashboard (committed)
cd factory/tests/dashboard; npx playwright test --grep @smoke   # the dashboard smoke set; drop --grep for the whole suite
bash factory/tests/linux/run.sh test         # in WSL: the same .NET suite on Linux, no pwsh (setup.sh once first)
factory state-migrate | allow-ip | prune     # FACTORY_STATE=azure: state in Blob storage (docs/STATE.md)
factory canary -Full                         # after template IaC changes: the whole stack, off the platform
cd factory/infra/llm; terraform test; terraform apply  # the Foundry account cloud mode runs on (docs/FOUNDRY.md)
cd factory/infra/previews; terraform test; terraform apply  # one-time preview setup: identities, platform ~$18/month (docs/DEPLOY.md); factory/infra/tfstate comes first
factory shutdown                             # the emergency stop: lists previews; --yes deletes them with az alone
factory previews-env                         # then: the setup's outputs into .env
cd factory/infra/cloud; terraform test; terraform apply  # a deployed factory on Container Apps (docs/CLOUD.md)
factory init cloud                           # then: this machine's secrets into its vault
dotnet run --project src/factory/Factory.Simulator -- --reset --speed 0.5   # fake jobs for the dashboard, no tokens
```
