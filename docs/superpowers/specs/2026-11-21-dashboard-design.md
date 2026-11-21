# Dashboard Feature Design

## Intent and Why

Implement the vulnerability management dashboard per spec requirement **FR-RPT-01 (MUST)**: "Dashboard summarizing open findings by severity and by status" and **FR-RPT-04 (SHOULD)**: "The dashboard SHOULD show SLA compliance (findings overdue against their due date)."

The dashboard is the primary workspace for Analysts, Developers, PMs, and Auditors. It must provide an at-a-glance summary of the finding register state.

## Goals

- Display counts of open findings grouped by severity (Critical, High, Medium, Low)
- Display counts of open findings grouped by status (New, Triaged, In Progress, Remediated, Accepted Risk)
- Show SLA compliance: count of overdue findings (where `DueAt < now` and status not remediated/accepted)
- Respect RBAC: only users with `ViewFindings` policy (Analyst, Developer, PM, Auditor) can access
- Fast initial load (< 500ms for summary data)
- Responsive layout works on desktop and tablet

## Non-Goals

- Trend charts over time (FR-RPT-05, STRETCH)
- Export reports (FR-RPT-02, SHOULD) - separate feature
- Drill-down into individual findings - handled by Findings page
- Real-time updates - polling is sufficient

## Constraints

- Existing tech stack: C# ASP.NET Core 10, React 19, TypeScript, Vite
- Database: PostgreSQL via EF Core, existing `Finding` entity has `Severity`, `Status`, `DueAt` fields
- Authentication: OIDC via Keycloak, cookie-based sessions, CSRF protection on mutating endpoints
- Authorization: Policy-based (`ViewFindings` policy already configured)
- API: OpenAPI-generated TypeScript client (`frontend/src/api/schema.ts`)

## Approaches Considered

### Approach 1: Single Summary Endpoint (Recommended)
**`GET /api/findings/summary`** returns a single JSON object with all dashboard data:
```json
{
  "bySeverity": {"critical": 5, "high": 12, "medium": 23, "low": 8},
  "byStatus": {"new": 10, "triaged": 15, "inProgress": 12, "remediated": 8, "acceptedRisk": 3},
  "overdueCount": 7,
  "totalOpen": 48
}
```

**Trade-offs:**
- ✅ Single round-trip, fast
- ✅ Simple frontend integration
- ✅ Easy to cache/ETag
- ❌ Slightly larger payload (negligible: ~500 bytes)

### Approach 2: Multiple Endpoints
Separate endpoints: `GET /api/findings/summary/severity`, `GET /api/findings/summary/status`, `GET /api/findings/summary/sla`

**Trade-offs:**
- ✅ Granular caching per widget
- ❌ 3 round-trips, slower initial load
- ❌ More backend routes to maintain
- ❌ Over-engineered for current needs

### Approach 3: Client-Side Aggregation
Fetch all findings via existing `GET /api/findings` (paginated) and aggregate in browser.

**Trade-offs:**
- ✅ No new backend code
- ❌ Fetches ALL findings (could be thousands) - slow, bandwidth waste
- ❌ Defeats purpose of dashboard as quick summary

**Decision: Approach 1 (Single Summary Endpoint)** - Best balance of simplicity, performance, and maintainability.

## Design

### Backend Changes

#### 1. New DTO: `FindingSummaryStats`
```csharp
// backend/Service/Dto/FindingSummaryStats.cs
namespace Service.Dto;

public sealed record FindingSummaryStats(
    IReadOnlyDictionary<string, int> BySeverity,
    IReadOnlyDictionary<string, int> ByStatus,
    int OverdueCount,
    int TotalOpen
);
```

#### 2. Extend `IFindingRepository`
```csharp
// backend/Service/Interfaces/IFindingRepository.cs
Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken);
```

#### 3. Implement in `FindingRepository`
```csharp
// backend/Database/Repositories/FindingRepository.cs
public async Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken ct)
{
    var now = DateTime.UtcNow;
    var findings = await database.Findings.AsNoTracking()
        .Where(f => f.Status != "remediated" && f.Status != "accepted risk")
        .ToListAsync(ct);

    var bySeverity = findings
        .GroupBy(f => f.Severity.ToLowerInvariant())
        .ToDictionary(g => g.Key, g => g.Count());

    var byStatus = findings
        .GroupBy(f => f.Status.ToLowerInvariant())
        .ToDictionary(g => g.Key, g => g.Count());

    var overdueCount = findings.Count(f => f.DueAt.HasValue && f.DueAt.Value < now);

    return new FindingSummaryStats(bySeverity, byStatus, overdueCount, findings.Count);
}
```

#### 4. New Controller Endpoint
```csharp
// backend/Api/Controllers/FindingsController.cs
[HttpGet("summary", Name = "GetFindingSummary")]
[Authorize(Policy = ApplicationPolicies.ViewFindings)]
[ProducesResponseType<FindingSummaryStats>(StatusCodes.Status200OK)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public async Task<ActionResult<FindingSummaryStats>> GetSummary(
    CancellationToken cancellationToken)
{
    await currentUserService.GetCurrentUserAsync(User, cancellationToken);
    return Ok(await findings.GetSummaryStatsAsync(cancellationToken));
}
```

### Frontend Changes

#### 1. Add API Call
```typescript
// frontend/src/findings/findings.ts
export type FindingSummaryStats = components['schemas']['FindingSummaryStats'];

export async function loadDashboardSummary(signal?: AbortSignal) {
  const { data } = await api.GET('/findings/summary', { signal });
  if (!data) throw new Error('The API returned no dashboard summary.');
  return data;
}
```

#### 2. Regenerate API Schema
Run `npm run generate:api` (or equivalent) to update `schema.ts` with new endpoint and `FindingSummaryStats` type.

#### 3. Update `DashboardPage.tsx`
- Fetch summary on mount using `loadDashboardSummary`
- Display loading skeleton while fetching
- Render summary cards:
  - **By Severity**: 4 cards (Critical/High/Medium/Low) with counts, color-coded
  - **By Status**: 5 cards (New/Triaged/In Progress/Remediated/Accepted Risk) with counts
  - **SLA Compliance**: Overdue count with warning indicator if > 0
- Handle empty states gracefully
- Keep existing "Your finding register" and "Report a vulnerability" cards below summary

#### 4. Add Dashboard Styles
```css
/* frontend/src/pages/DashboardPage.css */
.dashboard-summary { display: grid; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); gap: 16px; margin-bottom: 24px; }
.summary-card { padding: 16px; background: var(--surface); border: 1px solid var(--border); border-radius: 8px; }
.summary-card.critical { border-left: 4px solid var(--error); }
.summary-card.high { border-left: 4px solid var(--warning); }
.summary-card.medium { border-left: 4px solid #f59e0b; }
.summary-card.low { border-left: 4px solid var(--success); }
.summary-card.overdue { border-left: 4px solid var(--error); background: #fef2f2; }
.summary-value { font-size: 2rem; font-weight: 700; line-height: 1; }
.summary-label { font-size: 0.875rem; color: var(--muted); margin-top: 4px; }
```

## What's Left to the Builder

1. **Backend**: Create DTO, extend interface + repository, add controller endpoint
2. **Frontend**: Regenerate API schema, add `loadDashboardSummary`, update `DashboardPage.tsx` with data fetching and UI
3. **Testing**: 
   - Backend: Unit test `GetSummaryStatsAsync` with various finding states
   - Frontend: Component test for `DashboardPage` with mocked summary data
   - Integration: E2E test dashboard loads for each authorized role
4. **Performance**: Consider adding response caching (ETag/If-None-Match) if summary becomes a bottleneck

## Approval

This design is ready for implementation. Approve to proceed with `superpowers:writing-plans`.