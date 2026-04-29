# Follow-up Ticket

**Title:** Add alerting on Kestrel `fail` events and per-route 5xx rate for `SupportEngineerChallenge.Api`
**Priority:** P2
**Owner:** Platform / on-call rotation

## Description

The recent `POST /api/tasks` 500 incident (see `INCIDENT.md`) was first surfaced by customer reports, not by monitoring. Engineering had to be looped in manually to share a production log snippet before the on-call could begin diagnosis. We need alerting that would have caught this independently — a non-zero rate of unhandled exceptions in a core write path is something the on-call should learn about from a pager, not a customer email.

The incident itself was a single bug, but the operational gap it exposed (no alert on Kestrel `fail` events, no per-route 5xx SLO) will let the next bug in this class fester just as long. Closing that gap is the highest-leverage follow-up.

Specifically, this ticket should:

1. Emit a metric for Kestrel `fail` log events and for per-route HTTP status code distributions on `SupportEngineerChallenge.Api` — preferably as Prometheus / OpenTelemetry counters keyed by route template + status code + exception type.
2. Define an SLO for `POST /api/tasks` and `GET /api/tasks` — e.g. 5xx rate < 0.1% over a rolling 5-minute window.
3. Add an alert that pages on-call when:
   - The `POST /api/tasks` 5xx rate exceeds the SLO threshold for two consecutive evaluation windows, *or*
   - Any single Kestrel `fail` event with an unhandled exception type that hasn't been classified as expected (e.g. cancellation tokens are expected; `FormatException`, `NullReferenceException`, EF Core exceptions are not).
4. Include the `Request id` and the matching structured info log line (e.g. `CreateTask request UserId=… X-Client-Timestamp present=…`) in the alert payload so the responder can begin triage from the alert itself, without having to grep logs.
5. Document the alert (what it means, how to triage, when to silence) in `RUNBOOK.md`.

## Acceptance criteria

- [ ] Kestrel `fail` log events emit a metric tagged with route template and exception type.
- [ ] Per-route HTTP status code metric is emitted and visible in the dashboarding tool.
- [ ] An alert exists in the alerting tool that fires within ≤ 5 minutes when `POST /api/tasks` 5xx rate exceeds the SLO threshold.
- [ ] Alert routes to the on-call rotation (test page documented and verified).
- [ ] Alert payload includes a recent `Request id` and the corresponding structured request log line.
- [ ] Runbook section added describing the alert, common causes (start with: unguarded input parsing, DB connectivity, payload validation gaps), and triage steps.
- [ ] Synthetic regression check: re-introduce a known-bad version of `POST /api/tasks` (e.g. revert the `DateTime.Parse` fix) in a staging environment and confirm the alert fires within the SLA.

## Notes / context

- *Relevant code:* `src/SupportEngineerChallenge.Api/Program.cs` (logging setup), `src/SupportEngineerChallenge.Api/Endpoints/TaskEndpoints.cs` (the route that triggered this incident).
- *Prior art:* the structured `CreateTask request …` info line (already present) is exactly the kind of context an alert payload should carry. We'd want similar pre-action info logs on the GET endpoint and any future endpoints — worth standardizing as part of this work.
- *Dependencies:* requires whatever metrics and alerting stack the platform team standardizes on (Prometheus + Alertmanager, Datadog, App Insights, etc.). If none is in place yet, that's a parent ticket.
- *Out of scope (separate tickets):*
  - Auditing other endpoints for unguarded input parsing (`DateTime.Parse`, `int.Parse`, `Guid.Parse`, etc.).
  - Deciding the long-term contract for `X-Client-Timestamp` (required vs. optional vs. moved into request body).
  - Replacing `WebApplicationFactory<Program>` test setup so tests do not share the seeded SQLite database.
- *Why P2 and not P1:* the immediate bug is fixed and verified. This ticket addresses a detection gap, not a live customer impact. If a similar 500 incident happens again before this lands, escalate to P1.
