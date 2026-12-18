---
name: republish
description: Republish the self-hosted local factory board from this checkout (stop the ai-factory service, publish whatever branch is checked out, start it again) so a change shows on the board and in the installed app. Use after a change to the factory itself (dashboard, server, CLI, plugin) when the user says "republish", "redeploy the board", "update the local factory", "put it on the board", or wants to see a tweak in the running app. Spec 25; docs/SELF-HOST.md.
---

# republish

The local board runs as the `ai-factory` Windows service from a published copy in
`%LOCALAPPDATA%\ai-factory\host\app` (docs/SELF-HOST.md), so a build in this checkout never touches it. This skill swaps
that copy for one published from this checkout, on whatever branch it is on, dirty or not.

Run these from the repo root, one at a time, and stop at the first one that fails:

0. **Refresh `frontend-design` from upstream** (spec 30, D9). The skill lives in two copies that must stay identical:
   `factory/plugin/skills/frontend-design/` (idea sessions) and the template workspace's
   `.claude/skills/frontend-design/` (`D:\code\template-projects`, builds). Both are `skills/frontend-design` from
   `anthropics/skills`, unchanged.
   - Run `npx --yes skills update frontend-design --project --yes`. It updates `.agents/skills/frontend-design/`
     (gitignored) and the commit and hash in `skills-lock.json`.
   - Compare `.agents/skills/frontend-design/SKILL.md` and `LICENSE.txt` with the factory copy. If both are the same,
     say "frontend-design is current at <skills-lock.json's commit>" and go on to step 1.
   - If either differs, upstream moved. Copy both files over the factory copy and over the template workspace's copy
     (on a new branch there, `chore/frontend-design-<short commit>`, never on its `main`), set the commit line in each
     copy's `UPSTREAM.md`, and run
     `dotnet test --project src/factory/Factory.IntegrationTests --filter The_frontend_design_skill_is_the_template_workspaces_copy`
     to see the two copies agree. Then **stop**: publish nothing while the copies are uncommitted or differ. Tell the
     user what changed upstream (the diff of `SKILL.md`), that the factory side (both files and `skills-lock.json`)
     is ready to commit on this branch, and that the template side needs its own PR, with the template pack built
     first (`stage.ps1`, which refuses a staged file with the bare word "template"). Commit, push or open a PR only on
     their yes; the republish runs again once both are merged.
   - If `npx` cannot reach GitHub, say so and go on to step 1 on the copies as they are.
1. `factory host stop`
   - On `host busy: <holder>` (a job building, the canary, the runner, an idea turn): **stop here**. Tell the user what
     holds the factory and that the republish can run once it is idle. Never kill a process, never stop the service
     another way, and never wait in a loop for it.
   - On `not installed`: tell the user the host is not installed and that `factory host install` (in an elevated
     terminal, once; docs/SELF-HOST.md) sets it up. Stop.
2. `dotnet run --project src/factory/Factory.Cli -- host publish`
   - This runs the dashboard's `npm test` and `npm run build`, then `dotnet pack`, then swaps the app folder. It takes a
     few minutes. Run it from the checkout's build (this command), never from the installed `factory`, which cannot
     replace its own folder.
   - On a red step, report the step and the failing lines it printed, then still do step 3, so the board comes back
     on the copy it had before.
3. `factory host start`
4. `factory host status`, and report its two lines (the URL, and the branch and commit now published).

Never edit `%LOCALAPPDATA%\ai-factory\host` by hand, and never run `sc.exe`, `Stop-Service` or `Stop-Process` on the
factory.
