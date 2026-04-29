# Runbook — SupportEngineerChallenge

> Update this file as part of the exercise.

## Service overview
- **Service:** SupportEngineerChallenge.Api
- **Purpose:** Minimal task tracker (create + list tasks)
- **Data store:** SQLite (`app.db` in the API working directory)

## Common commands

**Run locally**
```bash
cd src/SupportEngineerChallenge.Api
dotnet run
```

**Run tests**
```bash
dotnet test
```

## Key endpoints
- `GET /api/tasks?userId={id}&limit={n}`
- `POST /api/tasks`

## Using log artifacts

- **Create-task 500 (FormatException on DateTime.Parse):**
  1. In `artifacts/sample_api_log.txt` filter Kestrel `fail` lines containing `System.FormatException: String '' was not recognized as a valid DateTime`.
  2. For each, grab the `Request id` (e.g. `0HN…:00000001`) and find the preceding `CreateTask request …` info line with the same id. That line is emitted before the parse, so it's present even when the request crashes.
  3. See `X-Client-Timestamp present=False length=0`. It tells us the client did not send a usable timestamp.
  4. The stack trace points at `TaskEndpoints.cs` inside `MapPost` → `DateTime.Parse(clientTimestamp)`. Confirms the root cause: `Parse` on an empty string.
- **Slow list:** Look for `ListTasks completed` lines with high `elapsedMs` (e.g. `artifacts/sample_slow_list_log.txt`). Correlate `userId` and `limit` with slow requests.

## Troubleshooting checklist (starter)

### “Create task fails with 500”
- Filter logs for `Microsoft.AspNetCore.Server.Kestrel[13]` `fail` events on `POST /api/tasks`. Or manually add tasks in UI to see logs in terminal. 
- Confirm the exception type. `System.FormatException` on `DateTime.Parse` → missing/invalid `X-Client-Timestamp` header.
- Pair the failure with the preceding `CreateTask request …` info line via `Request id` to inspect `UserId`, `Title`, and `X-Client-Timestamp present/length` without needing the request body.

### “Tasks list is slow”
- Confirm dataset size (seed can be large).
- Inspect how the list endpoint fetches and filters data.
- Review query patterns and database usage.

### “Duplicates / wrong order after refresh”
- Compare API response vs UI rendering.
- Check the UI state update logic during refresh.
- Verify how the list is merged and ordered.

## Verification steps

**Create-task 500 fix**
- `dotnet test` passes, including:
  - `CreateTask_ShouldReturn201_WhenXClientTimestampHeaderMissing`
  - `CreateTask_ShouldReturn201_WhenXClientTimestampHeaderEmpty`
  - `CreateTask_ShouldReturn201_WhenXClientTimestampHeaderMalformed`
  - `CreateTask_ShouldUseProvidedTimestamp_WhenHeaderValid`
  - `CreateTask_ShouldFallBackToServerTime_WhenHeaderMissing`
- Manual smoke via Swagger or any HTTP client:
  - `POST /api/tasks` with no `X-Client-Timestamp` header returns `201 Created`; the response body's `createdAt` is approximately the current UTC time.
  - `POST /api/tasks` with a valid ISO-8601 `X-Client-Timestamp` returns `201 Created` and `createdAt` echoes the header value.
  - `POST /api/tasks` with a malformed `X-Client-Timestamp` (e.g. `not-a-date`) returns `201 Created` and falls back to the current UTC time (no 500).

**Production verification**
- After deploy, the rate of Kestrel `fail` events with `FormatException` on `POST /api/tasks` should drop to ~0.
- The volume of `CreateTask request … present=False` lines may stay similar (clients still don't send the header) but should no longer correlate with a 500.

**Other issues**
- Refresh tasks repeatedly; confirm no duplicates and ordering is correct.
- Validate list endpoint returns only requested user's tasks.

## Rollback / mitigation

**Create-task 500 fix**
- *Rollback:* revert the commit. The change is contained to `src/SupportEngineerChallenge.Api/Endpoints/TaskEndpoints.cs` (added `using System.Globalization`, reordered validation, replaced `DateTime.Parse` with `TryParse` + `DateTime.UtcNow` fallback). No schema or migration changes — safe to revert without data impact.
- *Mitigation without code change:* have clients (UI build / API gateway / upstream service) inject `X-Client-Timestamp: <ISO-8601 now>` on every `POST /api/tasks`. This sidesteps the crash on the original code.
- *Forward-fix tradeoff to flag:* the new behavior silently falls back to `DateTime.UtcNow` for missing/malformed headers. If product later requires the timestamp to come from the client, switch the fallback to `Results.BadRequest` — a one-line change in the same handler.
