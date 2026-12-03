Verdict: PASS
<!-- First line must be exactly `Verdict: PASS` or `Verdict: CHANGES`. factory parses it (read-sre). -->

# SRE: <job-id> — round <n>

## Telemetry
<!-- One entry per page of the job's own that you read with `factory check telemetry <id> -Read <path>`:
     the path, the request's operation_Id, the miss read's log (message, entity.type, enduser.id when signed in),
     and pass or what was missing. Then the template's own read, from telemetry-<a>.log. -->

## Findings
<!-- Only telemetry findings block (CHANGES). Each one: the page, what is missing in Application Insights, the
     evidence (the check's lines or your query's rows), and the concrete fix in the code (file:line). -->

## Resiliency (advisory)
<!-- `factory probe dependency <id>`'s result: what the API did with its database gone (status codes, time to answer,
     /alive, exceptions and failed dependencies from `factory query telemetry`), then the configuration read: resilience
     handlers, timeouts, DB retry, health endpoints, container probes. These never turn a PASS into CHANGES. -->
