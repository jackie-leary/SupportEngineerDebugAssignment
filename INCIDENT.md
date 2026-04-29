# Incident Summary

**Title:** `POST /api/tasks` returning 500 due to unguarded `DateTime.Parse` on missing `X-Client-Timestamp` header
**Date:** 2026-04-29
**Severity:** P2 — task creation is failing, but the action succeeds on retry, so the user impact is degraded rather than down. Promote to P1 if creation rate drops or if task creation fails completely. 

## Impact
- All clients that call `POST /api/tasks` with an invalid `X-Client-Timestamp` header receive a `500 Internal Server Error`. The task is not created.
- Customer-reported symptom (Report 1): "I click Add and sometimes it just errors. If I try again a few seconds later it works."
- Internal symptom: spike in Kestrel `fail` events on the create endpoint with `System.FormatException: String '' was not recognized as a valid DateTime`.
- No data loss or corruption. Failed requests are rejected before any DB write.

## Detection
- Customer reports (`artifacts/customer_report.md`, Reports 1 and 4) routed to support.
- Engineering attached a production log snippet (`artifacts/sample_api_log.txt`) showing the unhandled `FormatException` and the structured `CreateTask request …` info line that immediately precedes it.
- Not detected by automated alerting — there is no alert on Kestrel `fail` rate

## Timeline (UTC, approximate) ## These times are made up for the purpose of the exercise
- 09:00 — First customer report received: intermittent 500s on Add Task.
- 09:15 — Engineering shares production log snippet showing `FormatException` at `TaskEndpoints.cs` inside `MapPost` for `POST /api/tasks`.
- 09:30 — On-call begins log triage. Correlated `Request id` from the `fail` line back to the preceding `CreateTask request …` info line and observed `X-Client-Timestamp present=False length=0`.
- 10:00 — Root cause confirmed: `DateTime.Parse(clientTimestamp)` is called unconditionally at `TaskEndpoints.cs` line 41, before any validation. Empty header → `FormatException` → unhandled 500.
- 10:30 — Fix drafted: validate request first; replace `Parse` with `TryParse` (invariant culture, UTC normalization); fall back to `DateTime.UtcNow` when the header is missing or unparseable.
- 11:00 — Regression tests added (missing/empty/malformed header cases) and full test suite passes.
- 11:30 — Change merged and deployed.
- 12:00 — Post-deploy log review: `FormatException` rate on `POST /api/tasks` at zero; existing `present=False` info lines no longer correlate with `fail` events.

## Root cause
`POST /api/tasks` reads the `X-Client-Timestamp` header into a string and calls `DateTime.Parse(clientTimestamp)`. The header is optional from clients' perspective, but `Parse` throws `FormatException` on any invalid input. The thrown exception was not caught anywhere in the pipeline, so it surfaced as a `500 Internal Server Error` via Kestrel's default error handler. Compounding factor: the request-body validation (`userId`/`title` presence) ran after the parse, so any malformed request from a client without the header also took the same exception path instead of returning a clean `400`.

The reason this didn't reproduce in the engineering environment is that the existing test (`CreateTask_ShouldReturn201_WhenValid`) explicitly adds the header, masking the failure mode that real production clients trigger.

## Mitigation / resolution
- *Fix:* `src/SupportEngineerChallenge.Api/Endpoints/TaskEndpoints.cs`
  - Added `using System.Globalization;`
  - Reordered the handler so `userId`/`title` validation runs first and returns `400` on bad input.
  - Replaced `DateTime.Parse(clientTimestamp)` with `DateTime.TryParse(..., CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)` and fall back to `DateTime.UtcNow` when the header is missing or unparseable.
  - Existing structured logging preserved; `timestampHeaderPresent` and length still emitted for diagnostics.
- *Mitigation that would have stopped the bleeding without a code change:* have clients (UI build / API gateway / upstream service) inject `X-Client-Timestamp: <ISO-8601 now>` on every `POST /api/tasks`.

## Verification
- `dotnet test` passes, including new regression tests:
  - `CreateTask_ShouldReturn201_WhenXClientTimestampHeaderMissing`
  - `CreateTask_ShouldReturn201_WhenXClientTimestampHeaderEmpty`
  - `CreateTask_ShouldReturn201_WhenXClientTimestampHeaderMalformed`
  - `CreateTask_ShouldUseProvidedTimestamp_WhenHeaderValid`
  - `CreateTask_ShouldFallBackToServerTime_WhenHeaderMissing`
  - `CreateTask_ShouldReturn400_WhenRequiredFieldsMissing` (theory, 4 cases)
- Manual smoke through Swagger: requests with no header, empty header, malformed header, and valid header all return `201`; with a valid header, persisted `createdAt` matches the header value.
- Production log review post-deploy: zero `FormatException` events on `POST /api/tasks`; previous fail rate baseline returned to zero.

## Follow-ups / action items
- [ ] Add alerting on Kestrel `fail` events and per-route 5xx rate (see `TICKET.md`).
- [ ] Audit other endpoints for unguarded input parsing (`DateTime.Parse`, `int.Parse`, `Guid.Parse`, etc.) on user-supplied data — same class of bug.
- [ ] Decide and document the contract for `X-Client-Timestamp`: optional with server fallback (current behavior), required with `400` on missing, or deprecated entirely. The current silent fallback can hide client bugs.
- [ ] Consider moving the timestamp into the request body (typed `DateTime?`) so model binding handles parsing and validation uniformly.
- [ ] Add a smoke test in CI that exercises `POST /api/tasks` *without* the header to catch this class of regression.
