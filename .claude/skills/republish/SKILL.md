---
name: republish
description: Republish the self-hosted local factory board from this checkout (stop the ai-factory service, publish whatever branch is checked out, start it again) so a change shows on the board and in the installed app. Use after a change to the factory itself (dashboard, server, CLI, plugin) when the user says "republish", "redeploy the board", "update the local factory", "put it on the board", or wants to see a tweak in the running app. Spec 25; docs/SELF-HOST.md.
---

# republish

The local board runs as the `ai-factory` Windows service from a published copy in
`%LOCALAPPDATA%\ai-factory\host\app` (docs/SELF-HOST.md), so a build in this checkout never touches it. This skill swaps
that copy for one published from this checkout, on whatever branch it is on, dirty or not.

Run these from the repo root, one at a time, and stop at the first one that fails:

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
