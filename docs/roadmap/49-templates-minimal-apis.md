# 49: The templates move from controllers to Minimal APIs

**Status:** drafted 2026-12-31, not grilled. The direction is decided (Kurt, 2026-12-31). **Depends on:** nothing. **Order:** to decide; proposed before 50, so the
add-on's write is built once, and before 35. Mostly a template-projects PR, with a small half here.

## Why

Kurt compared the ways to write an API on testability first, then readability, performance, resilience and scalability. Minimal APIs won over FastEndpoints
narrowly, and over controllers narrowly. The same sample shop (nine operations, three APIs, .NET 10) was built each way, one operation per file:

| | Minimal APIs | Controllers |
| --- | --- | --- |
| Testability | Even: a method called with a substituted interface, no HTTP. `OrderTests.cs` is 30 lines | Even: 31 lines |
| Readability | 7.8 lines per file, longest 12; an API's routes in one list | 7.3 lines per file, longest 11; the route beside its code, and narrower lines |
| Performance | 41,721 reads/s and 34,703 writes/s, medians of 8 rounds; about a third less memory allocated per request | 35,149 and 28,690 |
| Resilience | A 400 for malformed JSON gives no reason; other errors match after two lines in `Program.cs` | Says what was wrong, by default |
| Scalability | More requests per server; 602 ms to a first answer | 616 ms |
| API document | Success and not-found responses come from the return type | Attributes kept up to date by hand |

**What this does not promise.** One Windows PC, data in memory: with a real database users are unlikely to notice the speed. An app already built on controllers has little
reason to move, so this is for new scaffolds. FastEndpoints' short form was about as readable (7.7 lines per file) but adds a package.

## What is there today (template-projects `main`, read 2026-12-31)

- **Eight controllers:** Auth, ClientTelemetry, Flags, Harness, OtlpRelay and Widgets in `base-project`; Widgets (linked into three event hosts) and WidgetEvents in `event-project`.
- **Sign-in is an MVC convention.** `WritesRequireSignIn` in `AuthConfigurator` makes every POST, PUT, PATCH and DELETE need a signed-in user unless it says `[AllowAnonymous]`, and
  `RolesRequired` applies `[RequireRole]`. **Neither sees a Minimal API endpoint,** so one added today would be open.
- **Entity logging is an MVC filter.** `EntityScopeFilter` puts `entity.type` and the route's id on every record. `factory check telemetry` reads the miss it logs for id 0.
- **Tests add controllers of their own** to prove sign-in, roles and logging (`ProbeWritesController`, `ProbeAdminController`, `ProbeLogController`).
- **Tooling knows the folder.** `aspire-addon adopt` finds the sample resource by its `Controllers/*Controller.cs`. Template descriptions, wiring notes, skills and docs name controllers too.
- **In this repo:** `factory/templates/spec.md` gives `src/<name>.api/Controllers/**` as the example scope, and `Scaffold.cs` refuses the resource `Flag` because of `FlagsController`.

## Shape

One folder per API, one operation per file, one route list. The handler is public and takes its interfaces, so a unit test calls it directly:

```csharp
public static class WidgetRoutes
{
    public static void MapWidgets(this IEndpointRouteBuilder app)
    {
        var widgets = app.MapGroup("/Widgets").WithTags("Widgets");

        widgets.MapGet("/{id:int}", GetWidget.Handle).WithName("GetWidget");
    }
}

public static class GetWidget
{
    public static async Task<Results<Ok<Widget>, NotFound>> Handle(int id, IRepository<Widget> widgets, CancellationToken ct) =>
        await widgets.GetByIdAsync(id, ct) is { } widget ? TypedResults.Ok(widget) : TypedResults.NotFound();
}
```

A sketch: the real one keeps today's logging and its `application/problem+json` body.

## To build

**In template-projects, in this order:**

1. **Sign-in first, closed by default.** All endpoints are mapped under one root group that carries both rules, so a new write needs sign-in without anyone remembering it. Proposed, to be
   proven before the rest: a convention on that group that reads each endpoint's HTTP methods. A test lists every mapped endpoint and fails for a write with neither a sign-in
   requirement nor an explicit `AllowAnonymous`.
2. **Entity logging** as an endpoint filter, with the same fields.
3. **The sample resource,** then the other base APIs, then the events hosts. Same URLs, operation ids and response schemas, so the generated clients do not change.
4. **Errors:** `AddValidation()`, `AddProblemDetails()` and `UseStatusCodePages()`. Request types use ordinary properties, not rules on a record's constructor parameters.
5. **Tests:** handlers called directly, their interfaces substituted, no HTTP. Routes, sign-in, roles and the API document keep a few integration tests.
6. **Tooling and docs:** `adopt` finds the resource in both layouts; `ADDING-A-RESOURCE.md`, skills, template descriptions and wiring notes.

**Here:** the spec template's example scope and the `Flag` message. Apps that exist keep their controllers, so prompts and checks must accept both layouts.

## Questions to grill

| | Question | Recommended |
| --- | --- | --- |
| Q1 | Move everything at once, or let both styles live in a scaffold for a while? | At once, in one PR: two styles mean two sign-in rules to keep right |
| Q2 | Do existing targets move? | No. Only new scaffolds |
| Q3 | Is a 400 without a reason acceptable for malformed JSON? | Yes; rule failures still name the field. Reopen if it costs a job time |
| Q4 | Does an add-on have to work on an older scaffold with controllers? | To settle: `aspire-addon add` can meet one |

## Out of scope

Moving existing apps, Native AOT, and SignalR ([50](50-templates-signalr.md)).

## Done when

- A fresh scaffold of each variant (React, Blazor, with sign-in, with each events host) builds and passes its tests, with no `AddControllers` or `ControllerBase` left.
- With sign-in on, every write refuses an anonymous caller, and the endpoint-list test was seen red for an unprotected write, then green.
- The API document matches today's in paths, operation ids and schemas; any difference is listed and accepted.
- `factory check telemetry` passes on a canary of the new templates, its miss read included.
- `adopt` works on a scaffold of each layout.
