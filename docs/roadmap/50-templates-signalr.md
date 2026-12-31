# 50: The templates support live updates with SignalR

**Status:** drafted 2026-12-31, not grilled as a roadmap spec. SignalR is decided (Kurt, 2026-12-31). A first version is built and pushed, not merged. **Depends on:** 49, proposed, so its
write is a Minimal API endpoint from the start. **Order:** to decide; proposed after 49 and before 35. A template-projects PR, and a factory half if jobs are to scaffold it.

## Why

A change made in one browser should show in the others without a refresh. Two ways were compared, SignalR and WebSockets.Otp, and SignalR won clearly:

| | SignalR | WebSockets.Otp 0.1.4 |
| --- | --- | --- |
| Speed (Docker benchmark, 2026-12-29) | Even: each led two of four cases | Even; 26 to 31% fewer bytes on the wire |
| Closed browsers | Leave their groups | Stay in them: a later change is saved, but its caller gets an error |
| Order | 1,000 of 1,000 messages in order | 162 of 1,000 out of order |
| Unit tests | The hub's method and a substituted `IHubContext`, no server | Possible, slightly longer |
| Risk | Part of ASP.NET Core | About 2,000 downloads, and a dependency with a high-severity advisory (GHSA-v5pm-xwqc-g5wc) |

Both reconnect after a restart and must rejoin their groups. **Not tested for either: more than one server.**

## What exists

An opt-in add-on, `aspire-addon add realtime`, on the template-projects branch `feat/aspire-realtime`: commits `bf4d9d4` and `0e818f9`, its decisions in `specs/realtime-addon.md`.
**It is pushed as a backup, with no PR.**

- A message is the resource's id and the kind of change, and the client refetches, so the API stays the only data contract. It refetches on reconnect too.
- A failed send is logged and the write still succeeds. The hub has no method a client can call.
- React only, and live updates only when run locally.
- **Checked 2026-12-30:** API tests 228 of 228, CLI 192 of 192, the scaffold's React tests 34 of 34; in a browser, a page opened with the API down came live, and an edit showed in 140 ms.
- **Not checked:** a Docker build, and the AppHost telemetry tests after the review's fixes. Those tests also hang now and then without the add-on; that is a My Life task of its own.

## Left from its review

| | Finding | Recommended |
| --- | --- | --- |
| L1 | The quantity write ships in deployments, where it is open unless sign-in is set up | Map it only when `Realtime:Enabled` is true |
| L2 | Two people clicking at once can lose one change, since the page sends the new total | Send +1 or -1 |
| L3 | The sample seeder replaces edited rows the next day | Document it: it is sample data |
| L4 | The API's Docker image no longer builds straight from `base-project`; scaffolds are not affected | Accept, documented |

## To build

1. Rebase on 49, turn `WidgetQuantityController` into an endpoint, and settle L1 to L4.
2. **Unit tests with no server:** the write and the hub called directly, `IHubContext` and the repository substituted. A few integration tests keep the connection itself.
3. **Make it work deployed.** Static Web Apps does not proxy WebSockets to its linked API, and with up to three API replicas an in-memory hub reaches only its own clients. Azure SignalR
   Service is the likely answer to both; it needs Terraform, a cost check and a proof with two replicas.
4. **Blazor,** once React is proven deployed.
5. **In the factory:** a scaffold option in the spec front matter, contract first, and a canary case, so a job can ask for live updates and the templates are proven with them.

## Questions to grill

| | Question | Recommended |
| --- | --- | --- |
| Q1 | Ship local-only first, or wait until it works deployed? | Merge local-only as opt-in, then deployed as a second PR: a job's preview cannot show it until then |
| Q2 | Azure SignalR Service, or the browser straight to the API with one replica? | The service, if its free tier fits previews; check price and limits in the grill |
| Q3 | Who may listen? | Anyone who may read, as now. A private resource needs groups and sign-in on the hub, not built |
| Q4 | One hub per API, or one for all? | One per API |

## Out of scope

WebSockets.Otp, guaranteed delivery (an outbox), and chat or other client-to-server messages.

## Done when

- A fresh scaffold with the add-on and a renamed resource builds, passes its tests, and carries an edit from one browser to another, a reconnect included.
- A scaffold without it is unchanged but for its insert markers.
- With sign-in on, the write refuses an anonymous caller; with the feature off, the write is not there.
- On a preview with two API replicas, an edit reaches browsers connected to both, and `factory check telemetry` still passes.
- Blazor does the same, or is moved to a spec of its own.
