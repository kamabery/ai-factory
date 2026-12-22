# Spec: <job-id> — <title>

## Intent
<One paragraph: what the user wants and why, in the requester's words.>

## Target
<!-- Copied verbatim from the idea. A path that does not exist yet becomes a new git repo. -->
- Repo: <owner/name>

## Gate
<!-- The commands the gate runs in the job's clone of the target, in order. Each must exit 0.
     Each is one program and its arguments, run with no shell: no ; | && > $ cd or PowerShell.
     There are no escapes: text holding a quote goes in the other quote (--contains 'say "hi"'), never \".
     Use a tool's directory flag (npm --prefix src/ui run build), and factory check file <path>
     [--heading <re>] [--contains <text>] [--matches <re>] to check a file. -->
- build: `<command>`
- test: `<command>`

## Acceptance criteria
<!-- Each one observable, and each named with the test or command that proves it. -->
- [ ] AC1: <behaviour> — proven by `<test name or command>`
- [ ] AC2: ...

## Home
<!-- New app only (its idea scaffolded the repo), in the one spec that owns the front door: the brief's Home,
     as one line. replace: what `/` shows instead; redirect: the route `/` sends to (`/books`); keep: the
     scaffold's dashboard, and why. Scope must cover the files it touches. Delete this section in an
     existing repo's spec and in a new app's other specs. -->
- Home: <replace | redirect | keep>: <detail>

## Flag
<!-- Repo with flags.json only, in every spec: the brief's Flag, as one line. With a key, the Gate also has
     - flags: `factory check flags --flag <key>`, Scope covers `flags.json`, and the ACs cover the feature off
     and on. Delete this section when the repo has no flags.json. -->
- Flag: <key | none>

## Events
<!-- Repo with events/asyncapi.yaml only, in every spec: the integration events this feature publishes or consumes, as one
     line (`- Events: publishes a.done.v1, b.done.v1; consumes c.done.v1`; leave out an empty half). With a type, the
     Gate also has - events: `factory check events --event <type>`, one --event per type, and Scope covers `events/**`.
     Delete this section when the repo has no events/asyncapi.yaml. -->
- Events: <publishes <type>; consumes <type> | none>

## Design
<!-- New UI only (spec 30), as one line. prototype I-NNN: build the screens to that idea's approved prototype (the
     job gets its files in prototype/). new: new UI with no prototype; the builder picks a direction with the
     frontend-design skill, within docs/DESIGN.md §9. Delete this section when the spec changes no UI or only
     follows existing screens. -->
- Design: <prototype I-NNN | new>

## Scope
<!-- One sub-bullet per path the builder may touch: a backticked repo-relative glob first, prose after.
     `*` stays within one folder, `**` crosses folders. The factory compares the build's diff with these
     globs and stops the job on any other path, so list generated outputs (lockfiles,
     contracts/api.openapi.json, routeTree.gen.ts) wherever the change will regenerate them. Two paths on one
     line are comma-joined at its start (`a.ts`, `b.ts` (why)); a path after other words ("`a` and `b`") is
     refused, since the check would miss it. -->
- In:
  - `src/<name>.api/Controllers/**` (the endpoint)
  - `tests/<name>.api.tests/**/*.cs`
  - `contracts/api.openapi.json` (generated)
- Out: <explicitly excluded>

## Risks
<Security, data, contract or UX risks the reviewers should look at first.>
