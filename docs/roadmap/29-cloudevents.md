# 29: Integration events from the spec: an `- Events:` line, `factory check events`, and CloudEvents on the trace

**Status:** **done 2026-12-17.** The template half merged in https://github.com/kamabery/template-projects/pull/24, the factory half in
https://github.com/kamabery/ai-factory/pull/57 and https://github.com/kamabery/ai-factory/pull/58 (2026-12-16), and `factory/infra/tfstate` was applied (`previews` had nothing to change). The proofs ran on
`kamabery/ai-factory-events` (J-058 to J-060); the close-out (this Status, "Done", the follow-ups) is in its own PR. **Branch:**
`feature/29-cloudevents`. **Depends on:** 28, and the template-projects
spec `specs/cloudevents-asyncapi.md` merged. Proven on the local board only (README, "Both boards at the end").

## Why

Scaffolds with the `aspire-events` add-on (`"events": true`) publish integration events. Today each event's shape is a
hand-written C# record, and its wire format is Wolverine's JSON. Kurt wants event-driven work to be as **agnostic as
possible to the underlying technology**, with **the specification as the source of truth**. In the template, that means:
- integration events travel as [CloudEvents](https://github.com/cloudevents/sdk-csharp);
- each repo describes them in `events/asyncapi.yaml` (AsyncAPI 3), and the C# contracts are generated from it;
- Service Bus and Event Grid are a configuration switch.

The template spec is `template-projects/specs/cloudevents-asyncapi.md`. This spec is the factory's part. A feature that
adds or consumes an event says so in its spec, the builder changes `asyncapi.yaml` before the code, the gate refuses
drift between the two, and the SRE agent checks that the event really crossed the hop on the preview.

## Decisions (Kurt, 2026-12-03)

| # | Decision | Not chosen |
| --- | --- | --- |
| C1 | **`events/asyncapi.yaml` (AsyncAPI 3) is the source of truth**, holding the CloudEvents attributes (`type`, `source`, `dataschema`) and JSON Schema payloads in `events/schemas/`. | JSON Schema files only; markdown lines in specs |
| C2 | **Only integration events** get the CloudEvents envelope. Domain events stay internal. | Every event |
| C3 | **The first new binding is HTTP + Azure Event Grid**, behind an app-owned seam. | Service Bus first; no Azure |
| C4 | **CloudEvents on both brokers.** Service Bus and its Function carry CloudEvents (AMQP binding, structured mode), and `Events:Transport=eventgrid` is added. One `asyncapi.yaml` covers both. | Replacing Service Bus; Service Bus only |
| C5 | **The spec comes first, and the code is generated from it.** The contracts are generated from `asyncapi.yaml` at build time and never edited by hand. | Hand-written, then checked |
| C6 | **The factory's own part:** (a) the grill asks which events a feature publishes or consumes, and writes an `- Events:` line; (b) a gate line, `factory check events`; (c) the SRE agent checks the CloudEvent on the preview trace. | Fewer of these |
| C7 | **Spec 29, after 28.** The template spec goes first. | Before 28 |
| C8 | **A write reaches the events service through the API** (2026-12-15): its ingress is internal, so the API forwards an events route. | Public ingress on previews, or everywhere |
| C9 | **Event Grid delivers to the Service Bus queue, and the same Function consumes it** (2026-12-15). | The Function's Event Grid trigger; a webhook into the events host |
| C10 | **One Event Grid topic per preview**, in its own resource group (2026-12-15). | A shared topic on the platform |
| C11 | **The CLI makes the SRE check's write** (2026-12-15): `factory check telemetry` gets an event option, and the agent only runs it and judges. | The agent writes over HTTP; the deploy smoke writes |

## Scope

Contract first (`docs/FACTORY-CONTRACT.md`): "Gate", "`factory` commands", the spec format in "Ideas", "Agents" and
"The SRE stage".

### 1. The `- Events:` line (C6a)

- On a scaffold that has `events/asyncapi.yaml`, the idea grill (the dashboard idea session and `/factory:idea`) asks
  for each feature spec: "Does this publish or consume integration events?" The spec gets one of two lines:
  - `- Events: publishes <type>[, <type>]; consumes <type>[, <type>]`, where types are CloudEvents `type`s such as
    `widget.completed.v1`;
  - `- Events: none`.
- `submit_specs` refuses a feature spec with no `- Events:` line on such a scaffold. This is the `- Home:` pattern
  of spec 23 and the `- Flag:` pattern of spec 28. A scaffold with no events add-on gets no question and no refusal.
- The builder's instructions: change `events/asyncapi.yaml` and its schemas first. A new event, or a breaking change to
  an existing one, is a new `.vN` message, never an edit. Then build (which regenerates the contracts), then write the
  handler or publisher against the generated types. The approver checks that the spec's `- Events:` line matches the
  diff to `asyncapi.yaml`.

### 2. `factory check events` (C6b)

- A gate check with no shell, like `factory check file` and spec 28's `factory check flags`. It reads
  `events/asyncapi.yaml` in the job's clone and fails when any of these is true:
  - the document is not valid AsyncAPI 3, or a payload is not valid JSON Schema;
  - a declared message has no CloudEvents `type`, or its `dataschema` file is missing;
  - a declared `type` does not end in `.v<n>`, or is declared twice;
  - **a breaking schema change** against the base branch: a removed or retyped field, or a new required field, on an
    existing `.vN`. Compatible additions pass;
  - a CloudEvents `type` string literal appears in hand-written code. Code must use the generated `CloudEventTypes`
    constants. The pattern list lives in the contract;
  - the generated contracts are stale. The check runs the template's generator, or reads its stamp file (the template
    spike decides which), and compares;
  - the spec has an `- Events:` line whose types are not all declared;
  - a declared type is neither published nor consumed anywhere in code (an orphan). This is a warning in v1, not a failure.
- A repo with no `events/asyncapi.yaml` passes with a note.
- The template's gate gets the line once the template spec has merged, so every events scaffold inherits it.

### 3. CloudEvents in telemetry (C6c)

- `factory check telemetry` does not require events, since a read may publish none. The SRE agent's instructions
  (spec 27) add: for a job whose spec publishes a type, the feature's write on the preview produces a producer span
  and a consumer span in **one trace**, both carrying `cloudevents.event_type` = that type and the same
  `cloudevents.event_id`.
- The write is the CLI's (C11): an event option on `factory check telemetry` sends the feature's write through the API,
  signed in as the QA user when the preview has one, and waits for both spans. The contract settles its arguments
  first. The agent runs it, reads further with `factory query telemetry`, and never writes itself. A missing consumer span
  is a finding, not a pass. The Functions host and its worker both record the delivery, so two consumer rows are not a fault.

### 4. Deploy

- Previews run the transport the scaffold's IaC sets, with a topic per `j<NNN>` that `factory destroy` removes (C10).
- `factory/infra/tfstate`: **EventGrid Data Sender** joins `grantable_roles`, or a preview's apply cannot grant it.
- `factory/infra/previews`: **`Microsoft.EventGrid`** joins `resource_providers_to_register`.
- Both are applied by hand, each on Kurt's yes, before any Event Grid preview.
- A scaffold with `"events": true` gets `include_events = true` in every `IaC/envs/*.tfvars` from the factory, as
  `scaffold-hosting` does for hosting. Today it is a hand edit, and the events app's precondition fails without it.

### Out

- Kafka, RabbitMQ and other bindings, a schema registry, an AsyncAPI docs page on the dashboard, domain events as
  CloudEvents, the cloud board (one release at the end), and Phase 6.

## Built (2026-12-16)

The contract has the details. What differs from the text above, and why:
- **The gate names the types.** `factory check events --event <type>` takes them from the gate line, as `check flags --flag` does: the
  spec is not in the job's clone. `submit_specs` refuses a spec whose gate leaves one out.
- **No stale-contract check.** The template generates the contracts on every build and commits none, so nothing can be stale.
- **Not a whole AsyncAPI validator.** It checks what the generator and these rules rely on. The build refuses the rest.
- **The base is where the branch left it** (`git merge-base`), so an event merged later elsewhere is not called broken here.
  A property that is no longer required also counts as a break: a consumer may rely on it.
- **A removed event is a warning**, or none could ever be retired. The approver escalates one the spec does not explain.
- **`check telemetry -Event <type> -Writes <file>`** sends 1 to 10 writes, because one event can take several (create, then
  complete), under one new trace id with the read's authorization header. It needs a front end, as step 7b does, so **the proof app needs one**.
- **`factory scaffold-events`** is the command that sets `include_events`.

## Tests

- Contract-first unit tests, each seen red, then green:
  - `factory check events`: each failure case and a pass, the breaking-change diff (removed field, retyped field, new
    required field fail; new optional field passes), the no-spec note and the orphan warning;
  - the `- Events:` parser;
  - `submit_specs`' refusal.
- Integration: a fixture repo with `events/asyncapi.yaml` through the gate, one green and one per failure family.
- Playwright: the idea session shows the events question on an events scaffold (`@smoke` if it is cheap).

## Done when

- `factory check events` is a gate line in the contract and in the template, and green on an events scaffold.
- **A factory job adds an integration event spec-first** on the local board:
  - its spec has `- Events: publishes <type>.v1`, and its diff changes `asyncapi.yaml` before the code;
  - it passes the gate;
  - the SRE agent sees one trace with the producer and consumer spans for that type on its preview.
- A second job that makes a breaking change to the event without a `.v2` is refused by the gate, and the factory then
  produces a `.v2` within its rounds.
- Suites green locally (Windows; Linux in WSL), with counts in the PR.

## Done (2026-12-17)

All on the local board, on `kamabery/ai-factory-events`, a New repo idea (I-049) scaffolded with events.
- **The scaffold's gate runs the check from its first job:** J-058, the bootstrap, merged with `factory check events` green
  (the gate line it lacked was added in PR #58).
- **An event added spec-first passes the gate, and the SRE agent sees it on the trace:** J-059, `- Events: publishes
  todo.completed.v2, project.progressed.v1, initiative.progressed.v1`. It merged in round 1 with all 15 gate lines green. On its
  preview, `factory check telemetry J-059 -Event todo.completed.v2` passed (events service to Function), and one trace
  (`ba1376378d0045cf9e070f1becae6bd3`) holds all three events over Service Bus, ending in the final handler's log line
  with the three ids. The session's first plan, changing v1 in place, was refused by the check on a scratch clone (3 failures).
  Kurt then chose v2, with v1 removed.
- **A breaking change without a new version is refused, and the factory then ships the new version:** J-060. Round 1
  added a required `completedAt` to the three existing types in place, as its spec told it to. Every gate line was green except
  `events`: `'completedAt' is now required; a breaking change is a new .v3 message` (and `.v2` for the other two). The
  builder stopped without touching the gate. Kurt edited the spec to new versions (`edit-spec`) and reworked the job. Round 2
  shipped `todo.completed.v3`, `project.progressed.v2` and `initiative.progressed.v2`, which replace the old types, and the gate
  went green. On its preview, one trace (`69ea5e02af7b48b994e0097d549fd650`) holds the process span for all three new types,
  ending in `... completed at 2026-12-17T13:39:31.2748684+00:00.`
- **Not proven live:** the Event Grid transport (Terraform and unit tests only; proven on Azure when the template was
  tested), and the Service Bus emulator with the real Function on a developer machine.
- **Cost:** J-058 $5.35; J-059 $23.05 plus a $10.15 idea session; J-060 $6.70 over two rounds plus a $2.19 session.
- **Suites:** not re-run for this close-out, which changes docs only. PR #57 carried the local counts.

## The proof app (Kurt, 2026-12-15)

Both proof jobs run on a **new repo, created as a New repo idea** on the local board once the template PR merges. It is as bare
bones as possible, so near-100% coverage is cheap: a todo event triggers a project event, which triggers an initiative event.

- Proposed, to settle in the idea's grill: the bootstrap scaffolds `Todo` with events (Postgres, Container Apps); the events are
  `todo.completed.v1`, `project.progressed.v1` and `initiative.progressed.v1`; all three hops are one trace.
- **Stateless (Kurt, 2026-12-15: it only tests CloudEvents).** The template's Function consumes and never publishes today, and
  the chain needs a consumer that does. The Function publishes the next event through the template's `IIntegrationEventPublisher`, with no state of its own: the todo event
  carries the project and initiative ids. It has no outbox, so a redelivery can publish twice; a next event's id derived
  from the incoming one lets consumers drop the duplicate.

## Follow-ups

- More bindings (Kafka through the CloudEvents Kafka binding, RabbitMQ), one transport class each.
- An "Events" tab on the dashboard that renders a target's `asyncapi.yaml`.
- Consumer-driven contract checks across two factory targets (one publishes, the other consumes the same `type`).
- **The SRE agent proves one hop** (J-059, J-060): it ran `-Event` for the first type only, and the rest of the chain was
  read by hand. `check telemetry` should take `-Event` repeated and assert every type in one trace, and print the trace id.
- **The SRE agent's writes file** took three tries on J-060 (body fields, the id's name). Derive it from the OpenAPI
  contract, or give sre.md an example.
- **The deploy agent did not find the telemetry proof's log** (J-059): `deploy-log` shows failed deploys only. Point it at
  `telemetry-<n>.log`.
- **`edit-spec` keeps the board title**, so J-060 still says "in place". Take the title from the spec's heading.
- **Template** (lessons on J-058 and J-059): known-vulnerable packages; a blank page until the API wakes from zero (about 40 s);
  a refused second complete logged at Error with a stack; stale projection-daemon text in `containerapp.events.tf`; unused
  TanStack DB; the wiring note names `TodoDecisions.Approve`; Blazor named in React-only docs.
