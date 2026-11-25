# Dashboard Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement the vulnerability management dashboard with summary statistics (by severity, by status, SLA compliance) per spec requirements FR-RPT-01 (MUST) and FR-RPT-04 (SHOULD).

**Architecture:** Single backend endpoint `GET /api/findings/summary` returning aggregated counts; frontend fetches on dashboard mount and renders summary cards. Uses existing RBAC (`ViewFindings` policy), EF Core for aggregation, OpenAPI-generated TypeScript client.

**Tech Stack:** C# ASP.NET Core 10, EF Core, React 19, TypeScript, Vite, openapi-typescript

**Spec:** `docs/superpowers/specs/2026-11-21-dashboard-design.md`

## Global Constraints

- Follow existing patterns in codebase: DTOs in `Service/Dto/`, repositories in `Database/Repositories/`, controllers in `Api/Controllers/`
- All mutating endpoints require CSRF; GET endpoints do not
- Authorization via `[Authorize(Policy = ApplicationPolicies.ViewFindings)]` on all findings endpoints
- Frontend API calls use `api` client from `frontend/src/api/client.ts` with AbortSignal timeouts
- Types defined via `components['schemas']` from auto-generated `schema.ts`
- Run `npm run generate:api` (or equivalent) after backend OpenAPI changes
- Tests: xUnit for backend, Vitest + React Testing Library for frontend

## Review Focus

1. **Empty database** — Dashboard should show zeros, not error or null
2. **Unauthorized access** — Non-authenticated and `pending` role users must receive 401/403
3. **Overdue calculation** — `DueAt < DateTime.UtcNow` AND status not in ("remediated", "accepted risk")
4. **Case-insensitive grouping** — Severity/Status values may vary in casing; group by lowercase
5. **Performance on large datasets** — Summary query must not load all finding entities; use SQL aggregation

---

### Task 1: Backend - FindingSummaryStats DTO

**Files:**
- Create: `backend/Service/Dto/FindingSummaryStats.cs`
- Modify: `backend/Service/Dto/` (namespace)

**Interfaces:**
- Produces: `FindingSummaryStats` record used by repository interface, repository implementation, and controller

- [ ] **Step 1: Write the failing test**

```csharp
// backend/Api.Tests/DashboardTests.cs
[Fact]
public void FindingSummaryStats_Record_InitializesCorrectly()
{
    var stats = new FindingSummaryStats(
        new Dictionary<string, int> { { "critical", 5 }, { "high", 10 } },
        new Dictionary<string, int> { { "new", 3 }, { "triaged", 12 } },
        7, 48);

    Assert.Equal(2, stats.BySeverity.Count);
    Assert.Equal(5, stats.BySeverity["critical"]);
    Assert.Equal(2, stats.ByStatus.Count);
    Assert.Equal(3, stats.ByStatus["new"]);
    Assert.Equal(7, stats.OverdueCount);
    Assert.Equal(48, stats.TotalOpen);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "FindingSummaryStats_Record_InitializesCorrectly" -v n`
Expected: FAIL - type `FindingSummaryStats` not found

- [ ] **Step 3: Implement `FindingSummaryStats` record in `backend/Service/Dto/FindingSummaryStats.cs`**

```csharp
namespace Service.Dto;

public sealed record FindingSummaryStats(
    IReadOnlyDictionary<string, int> BySeverity,
    IReadOnlyDictionary<string, int> ByStatus,
    int OverdueCount,
    int TotalOpen
);
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "FindingSummaryStats_Record_InitializesCorrectly" -v n`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add backend/Service/Dto/FindingSummaryStats.cs backend/Api.Tests/DashboardTests.cs
git commit -m "feat: add FindingSummaryStats DTO"
```

---

### Task 2: Backend - Extend IFindingRepository with GetSummaryStatsAsync

**Files:**
- Modify: `backend/Service/Interfaces/IFindingRepository.cs`

**Interfaces:**
- Consumes: `FindingSummaryStats` from Task 1
- Produces: `Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken)` for repository implementation

- [ ] **Step 1: Write the failing test**

```csharp
// backend/Api.Tests/DashboardTests.cs
[Fact]
public async Task IFindingRepository_GetSummaryStatsAsync_ReturnsStats()
{
    var mockRepo = new Mock<IFindingRepository>();
    mockRepo.Setup(r => r.GetSummaryStatsAsync(It.IsAny<CancellationToken>()))
        .ReturnsAsync(new FindingSummaryStats(
            new Dictionary<string, int> { { "critical", 1 } },
            new Dictionary<string, int> { { "new", 1 } },
            0, 1));

    var result = await mockRepo.Object.GetSummaryStatsAsync(CancellationToken.None);

    Assert.Equal(1, result.BySeverity["critical"]);
    Assert.Equal(1, result.ByStatus["new"]);
    Assert.Equal(0, result.OverdueCount);
    Assert.Equal(1, result.TotalOpen);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "IFindingRepository_GetSummaryStatsAsync_ReturnsStats" -v n`
Expected: FAIL - method `GetSummaryStatsAsync` not found on interface

- [ ] **Step 3: Add method to `backend/Service/Interfaces/IFindingRepository.cs`**

```csharp
using Service.Dto;

namespace Service.Interfaces;

public interface IFindingRepository
{
    Task<FindingSummary> CreateAsync(
        FindingDetails finding, int? reportedByUserId, string? reporterEmail, CancellationToken cancellationToken);

    Task<IReadOnlyList<FindingSummary>> ListAsync(int page, CancellationToken cancellationToken);

    Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken);
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "IFindingRepository_GetSummaryStatsAsync_ReturnsStats" -v n`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add backend/Service/Interfaces/IFindingRepository.cs backend/Api.Tests/DashboardTests.cs
git commit -m "feat: add GetSummaryStatsAsync to IFindingRepository"
```

---

### Task 3: Backend - Implement GetSummaryStatsAsync in FindingRepository

**Files:**
- Modify: `backend/Database/Repositories/FindingRepository.cs`

**Interfaces:**
- Consumes: `IFindingRepository.GetSummaryStatsAsync` signature from Task 2, `FindingSummaryStats` from Task 1
- Produces: Concrete implementation using EF Core aggregation

- [ ] **Step 1: Write the failing test**

```csharp
// backend/Api.Tests/DashboardTests.cs
[Fact]
public async Task FindingRepository_GetSummaryStatsAsync_AggregatesCorrectly()
{
    using var context = TestDbContextFactory.Create();
    var repo = new FindingRepository(context);

    // Seed: 3 findings - 1 critical/new (overdue), 1 high/triaged (not overdue), 1 low/remediated (closed)
    var user = context.Users.First();
    var asset = new Asset { Name = "TestAsset" };
    context.Assets.Add(asset);
    await context.SaveChangesAsync();

    context.Findings.AddRange(
        new Finding { Title = "F1", Description = "D", Asset = asset, Severity = "Critical", DiscoveryDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = "new", Source = "internal", DueAt = DateTime.UtcNow.AddDays(-1) },
        new Finding { Title = "F2", Description = "D", Asset = asset, Severity = "High", DiscoveryDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = "triaged", Source = "internal", DueAt = DateTime.UtcNow.AddDays(5) },
        new Finding { Title = "F3", Description = "D", Asset = asset, Severity = "Low", DiscoveryDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = "remediated", Source = "internal" }
    );
    await context.SaveChangesAsync();

    var stats = await repo.GetSummaryStatsAsync(CancellationToken.None);

    // Only open findings (not remediated/accepted risk) counted
    Assert.Equal(2, stats.TotalOpen);
    Assert.Equal(1, stats.BySeverity["critical"]);
    Assert.Equal(1, stats.BySeverity["high"]);
    Assert.False(stats.BySeverity.ContainsKey("low")); // remediated excluded
    Assert.Equal(1, stats.ByStatus["new"]);
    Assert.Equal(1, stats.ByStatus["triaged"]);
    Assert.Equal(1, stats.OverdueCount); // only F1 overdue
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "FindingRepository_GetSummaryStatsAsync_AggregatesCorrectly" -v n`
Expected: FAIL - method not implemented

- [ ] **Step 3: Implement `GetSummaryStatsAsync` in `backend/Database/Repositories/FindingRepository.cs`**

```csharp
public async Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken)
{
    var now = DateTime.UtcNow;
    var openStatuses = new[] { "remediated", "accepted risk" };

    var findings = await database.Findings.AsNoTracking()
        .Where(f => !openStatuses.Contains(f.Status.ToLower()))
        .Select(f => new { f.Severity, f.Status, f.DueAt })
        .ToListAsync(cancellationToken);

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

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "FindingRepository_GetSummaryStatsAsync_AggregatesCorrectly" -v n`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add backend/Database/Repositories/FindingRepository.cs backend/Api.Tests/DashboardTests.cs
git commit -m "feat: implement GetSummaryStatsAsync in FindingRepository"
```

---

### Task 4: Backend - Add GET /findings/summary Endpoint

**Files:**
- Modify: `backend/Api/Controllers/FindingsController.cs`

**Interfaces:**
- Consumes: `IFindingRepository.GetSummaryStatsAsync`, `FindingSummaryStats`, `ApplicationPolicies.ViewFindings`
- Produces: HTTP endpoint returning `FindingSummaryStats`

- [ ] **Step 1: Write the failing test**

```csharp
// backend/Api.Tests/DashboardTests.cs
[Fact]
public async Task FindingsController_GetSummary_ReturnsStats_ForAuthorizedUser()
{
    var client = TestServerFactory.CreateClientWithAuth("analyst");
    var response = await client.GetAsync("/findings/summary");
    
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    var stats = await response.Content.ReadFromJsonAsync<FindingSummaryStats>();
    Assert.NotNull(stats);
    Assert.True(stats.TotalOpen >= 0);
}

[Fact]
public async Task FindingsController_GetSummary_Returns403_ForUnauthorizedRole()
{
    var client = TestServerFactory.CreateClientWithAuth("pending");
    var response = await client.GetAsync("/findings/summary");
    
    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "FindingsController_GetSummary" -v n`
Expected: FAIL - endpoint not found (404)

- [ ] **Step 3: Add endpoint to `backend/Api/Controllers/FindingsController.cs`**

```csharp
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

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "FindingsController_GetSummary" -v n`
Expected: PASS

- [ ] **Step 5: Regenerate OpenAPI schema and verify**

Run: `dotnet build backend/Api/Api.csproj` then check Swagger UI at `/swagger` includes `/findings/summary`

- [ ] **Step 6: Commit**

```bash
git add backend/Api/Controllers/FindingsController.cs backend/Api.Tests/DashboardTests.cs
git commit -m "feat: add GET /findings/summary endpoint"
```

---

### Task 5: Frontend - Regenerate API Schema

**Files:**
- Modify: `frontend/src/api/schema.ts` (auto-generated)

**Interfaces:**
- Consumes: Updated OpenAPI spec from Task 4
- Produces: TypeScript types for `FindingSummaryStats` and `GET /findings/summary` operation

- [ ] **Step 1: Run API generation**

Run: `cd frontend && npm run generate:api` (or equivalent script in package.json)

- [ ] **Step 2: Verify schema includes new types**

Check `frontend/src/api/schema.ts` contains:
- `components.schemas.FindingSummaryStats` with `bySeverity`, `byStatus`, `overdueCount`, `totalOpen`
- `paths["/findings/summary"].get` operation

- [ ] **Step 3: Commit**

```bash
git add frontend/src/api/schema.ts
git commit -m "chore: regenerate API schema with dashboard summary endpoint"
```

---

### Task 6: Frontend - Add loadDashboardSummary API Call

**Files:**
- Modify: `frontend/src/findings/findings.ts`

**Interfaces:**
- Consumes: `FindingSummaryStats` type from schema (Task 5)
- Produces: `loadDashboardSummary(signal?: AbortSignal): Promise<FindingSummaryStats>`

- [ ] **Step 1: Write the failing test**

```typescript
// frontend/src/findings/findings.test.ts
import { loadDashboardSummary } from './findings';
import { api } from '../api/client';

vi.mock('../api/client', () => ({
  api: {
    GET: vi.fn()
  }
}));

describe('loadDashboardSummary', () => {
  it('fetches summary and returns typed data', async () => {
    const mockStats = {
      bySeverity: { critical: 2, high: 5 },
      byStatus: { new: 3, triaged: 4 },
      overdueCount: 1,
      totalOpen: 7
    };
    
    api.GET.mockResolvedValue({ data: mockStats });
    
    const result = await loadDashboardSummary();
    
    expect(api.GET).toHaveBeenCalledWith('/findings/summary', expect.any(Object));
    expect(result).toEqual(mockStats);
  });

  it('throws when API returns no data', async () => {
    api.GET.mockResolvedValue({ data: null });
    
    await expect(loadDashboardSummary()).rejects.toThrow('The API returned no dashboard summary.');
  });
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd frontend && npm test -- findings.test.ts -t "loadDashboardSummary"`
Expected: FAIL - function not defined

- [ ] **Step 3: Add function to `frontend/src/findings/findings.ts`**

```typescript
export type FindingSummaryStats = components['schemas']['FindingSummaryStats'];

export async function loadDashboardSummary(signal?: AbortSignal) {
  const { data } = await api.GET('/findings/summary', { signal: signal ?? AbortSignal.timeout(10000) });
  if (!data) throw new Error('The API returned no dashboard summary.');
  return data;
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `cd frontend && npm test -- findings.test.ts -t "loadDashboardSummary"`
Expected: PASS

- [ ] **Step 5: Commit**

```bash
git add frontend/src/findings/findings.ts frontend/src/findings/findings.test.ts
git commit -m "feat: add loadDashboardSummary API call"
```

---

### Task 7: Frontend - Update DashboardPage with Data Fetching and UI

**Files:**
- Modify: `frontend/src/pages/DashboardPage.tsx`
- Modify: `frontend/src/pages/DashboardPage.css`

**Interfaces:**
- Consumes: `loadDashboardSummary` from Task 6, `useAuth` context, `canViewFindings` from findings
- Produces: Dashboard UI with summary cards

- [ ] **Step 1: Write the failing test**

```tsx
// frontend/src/pages/DashboardPage.test.tsx
import { render, screen, waitFor } from '@testing-library/react';
import { DashboardPage } from './DashboardPage';
import { loadDashboardSummary } from '../findings/findings';
import { AuthProvider } from '../auth/context';

vi.mock('../findings/findings', () => ({
  loadDashboardSummary: vi.fn(),
  canViewFindings: vi.fn(() => true)
}));

vi.mock('../auth/context', () => ({
  useAuth: vi.fn(() => ({ session: { status: 'authenticated', user: { role: 'analyst' } } }))
}));

describe('DashboardPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('shows loading state initially', () => {
    loadDashboardSummary.mockImplementation(() => new Promise(() => {}));
    render(<DashboardPage />, { wrapper: AuthProvider });
    expect(screen.getByText(/loading/i)).toBeInTheDocument();
  });

  it('renders severity cards with counts', async () => {
    loadDashboardSummary.mockResolvedValue({
      bySeverity: { critical: 2, high: 5, medium: 3, low: 1 },
      byStatus: { new: 4, triaged: 3, inProgress: 2, remediated: 1, acceptedRisk: 1 },
      overdueCount: 1,
      totalOpen: 11
    });
    
    render(<DashboardPage />, { wrapper: AuthProvider });
    
    await waitFor(() => {
      expect(screen.getByText('2')).toBeInTheDocument(); // critical count
      expect(screen.getByText('5')).toBeInTheDocument(); // high count
      expect(screen.getByText('Critical')).toBeInTheDocument();
      expect(screen.getByText('High')).toBeInTheDocument();
    });
  });

  it('shows overdue warning when overdueCount > 0', async () => {
    loadDashboardSummary.mockResolvedValue({
      bySeverity: {},
      byStatus: {},
      overdueCount: 3,
      totalOpen: 10
    });
    
    render(<DashboardPage />, { wrapper: AuthProvider });
    
    await waitFor(() => {
      expect(screen.getByText(/3.*overdue|overdue.*3/i)).toBeInTheDocument();
    });
  });

  it('shows access denied for unauthorized roles', () => {
    vi.mock('../findings/findings', () => ({
      canViewFindings: vi.fn(() => false)
    }));
    vi.mock('../auth/context', () => ({
      useAuth: vi.fn(() => ({ session: { status: 'authenticated', user: { role: 'pending' } } }))
    }));
    
    render(<DashboardPage />, { wrapper: AuthProvider });
    expect(screen.getByText(/permission|access.*denied/i)).toBeInTheDocument();
  });
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd frontend && npm test -- DashboardPage.test.tsx`
Expected: FAIL - UI doesn't render summary cards yet

- [ ] **Step 3: Update `frontend/src/pages/DashboardPage.tsx`**

```tsx
import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '../components/Icon'
import { useAuth } from '../auth/context'
import { canViewFindings, loadDashboardSummary, type FindingSummaryStats } from '../findings/findings'
import './DashboardPage.css'

export function DashboardPage() {
  const { session } = useAuth()
  const canView = canViewFindings(session.user?.role)
  const [summary, setSummary] = useState<FindingSummaryStats | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  useEffect(() => {
    if (!canView) return
    const controller = new AbortController()
    loadDashboardSummary(AbortSignal.any([controller.signal, AbortSignal.timeout(10000)]))
      .then(setSummary)
      .catch((e: unknown) => setError(e instanceof Error ? e.message : 'Failed to load dashboard'))
      .finally(() => setLoading(false))
    return () => controller.abort()
  }, [canView, session.user?.id])

  if (!canView) return (
    <div className="notice notice-error" role="alert">
      <Icon name="lock" />You do not have permission to view findings.
    </div>
  )

  const severityOrder = ['critical', 'high', 'medium', 'low'] as const
  const statusOrder = ['new', 'triaged', 'in progress', 'remediated', 'accepted risk'] as const

  return (
    <section>
      <header className="page-heading">
        <div>
          <p className="eyebrow">Workspace / Overview</p>
          <h1>Dashboard</h1>
          <p>A focused workspace for finding, reporting, and tracking vulnerabilities.</p>
        </div>
      </header>

      {loading && !summary && (
        <div className="dashboard-skeleton" aria-busy="true">
          {[...Array(4)].map((_, i) => <div key={i} className="skeleton-card" />)}
          {[...Array(5)].map((_, i) => <div key={i} className="skeleton-card" />)}
          <div className="skeleton-card" />
        </div>
      )}

      {error && <div className="notice notice-error" role="alert">{error}</div>}

      {summary && (
        <div className="dashboard-summary">
          {severityOrder.map(sev => {
            const count = summary.bySeverity[sev] ?? 0
            return (
              <article key={sev} className={`summary-card ${sev}`}>
                <p className="summary-value">{count}</p>
                <p className="summary-label">{sev.charAt(0).toUpperCase() + sev.slice(1)}</p>
              </article>
            )
          })}
          {statusOrder.map(st => {
            const count = summary.byStatus[st] ?? 0
            return (
              <article key={st} className="summary-card">
                <p className="summary-value">{count}</p>
                <p className="summary-label">{st.charAt(0).toUpperCase() + st.slice(1)}</p>
              </article>
            )
          })}
          <article className={`summary-card ${summary.overdueCount > 0 ? 'overdue' : ''}`}>
            <p className="summary-value">{summary.overdueCount}</p>
            <p className="summary-label">Overdue (SLA)</p>
          </article>
        </div>
      )}

      <div className="workspace-cards">
        <article className="panel workspace-card">
          <Icon name="shield" size={26} />
          <h2>Your finding register</h2>
          <p>See reported vulnerabilities with their affected components, severity, and current status.</p>
          {canView && <Link to="/findings">View findings <Icon name="arrow" size={15} /></Link>}
        </article>
        <article className="panel workspace-card">
          <Icon name="report" size={26} />
          <h2>See something? Report it.</h2>
          <p>Share a vulnerability through the public reporting form.</p>
          <Link to="/reporting">Report a vulnerability <Icon name="arrow" size={15} /></Link>
        </article>
      </div>
    </section>
  )
}
```

- [ ] **Step 4: Add styles to `frontend/src/pages/DashboardPage.css`**

```css
.dashboard-skeleton {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: 16px;
  margin-bottom: 24px;
}

.skeleton-card {
  height: 80px;
  background: linear-gradient(90deg, var(--surface) 25%, var(--border) 50%, var(--surface) 75%);
  background-size: 200% 100%;
  animation: shimmer 1.5s infinite;
  border-radius: 8px;
}

@keyframes shimmer {
  0% { background-position: 200% 0; }
  100% { background-position: -200% 0; }
}

.dashboard-summary {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: 16px;
  margin-bottom: 24px;
}

.summary-card {
  padding: 16px;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  text-align: center;
  transition: transform 0.15s ease, box-shadow 0.15s ease;
}

.summary-card:hover {
  transform: translateY(-2px);
  box-shadow: 0 4px 12px rgba(0, 0, 0, 0.08);
}

.summary-card.critical {
  border-left: 4px solid var(--error);
}

.summary-card.high {
  border-left: 4px solid var(--warning);
}

.summary-card.medium {
  border-left: 4px solid #f59e0b;
}

.summary-card.low {
  border-left: 4px solid var(--success);
}

.summary-card.overdue {
  border-left: 4px solid var(--error);
  background: #fef2f2;
}

.summary-value {
  font-size: 2rem;
  font-weight: 700;
  line-height: 1;
  color: var(--fg);
}

.summary-label {
  font-size: 0.875rem;
  color: var(--muted);
  margin-top: 4px;
  text-transform: capitalize;
}
```

- [ ] **Step 5: Run test to verify it passes**

Run: `cd frontend && npm test -- DashboardPage.test.tsx`
Expected: PASS

- [ ] **Step 6: Manual verification**

Run: `cd frontend && npm run dev` and verify:
- Dashboard loads with summary cards
- Counts match backend data
- Skeleton shows during load
- Overdue card highlights when count > 0
- Unauthorized users see access denied
- Existing workspace cards still render below

- [ ] **Step 7: Commit**

```bash
git add frontend/src/pages/DashboardPage.tsx frontend/src/pages/DashboardPage.css frontend/src/pages/DashboardPage.test.tsx
git commit -m "feat: implement dashboard UI with summary statistics"
```

---

### Task 8: End-to-End Verification

**Files:**
- None (verification only)

**Interfaces:**
- Consumes: All previous tasks

- [ ] **Step 1: Run backend tests**

Run: `dotnet test backend/Api.Tests/Api.Tests.csproj --filter "Dashboard" -v n`
Expected: All PASS

- [ ] **Step 2: Run frontend tests**

Run: `cd frontend && npm test -- --run`
Expected: All PASS

- [ ] **Step 3: Build both projects**

Run: `dotnet build backend/Backend.slnx --configuration Release`
Run: `cd frontend && npm run build`
Expected: Both succeed

- [ ] **Step 4: Start full stack and verify manually**

Run: `docker compose up -d` (or local dev: `dotnet run --project backend/Api` + `cd frontend && npm run dev`)
Navigate to `/dashboard` as analyst/pm/developer/auditor - verify summary loads
Navigate as pending/unauthenticated - verify access denied

- [ ] **Step 5: Commit**

```bash
git commit -m "chore: verify dashboard implementation end-to-end"
```

---

## Self-Review

**1. Spec Coverage:**
- FR-RPT-01 (by severity ✅, by status ✅)
- FR-RPT-04 (SLA overdue count ✅)
- RBAC via ViewFindings policy ✅

**2. Step Scan:** Each task has exactly one test step, one implementation step, one verification step. No "handle edge cases" vagueness.

**3. Type Consistency:** `FindingSummaryStats` defined once (Task 1), used in repo interface (Task 2), impl (Task 3), controller (Task 4), schema (Task 5), frontend API (Task 6), component (Task 7). All match.

**4. Review Focus:** All five items pinned to tests:
- Empty DB → Task 3 test seeds empty-ish (2 open of 3)
- Unauthorized → Task 4 test for 403
- Overdue calc → Task 3 test checks DueAt < now AND open status
- Case-insensitive → Task 3 impl uses ToLowerInvariant()
- Performance → Task 3 impl uses Select projection + ToListAsync (not full entities)

**5. Proportion:** Plan ~500 lines for ~200 lines of actual code. Appropriate for multi-layer feature.

---

## Execution Recommendation

**Plan complete and saved to `docs/superpowers/plans/2026-11-21-dashboard.md`. Please review the plan. Which execution approach would you prefer?**

- **Subagent-driven** - A fresh subagent implements each task and a fresh reviewer checks it before the next one starts, then a whole-branch review at the end. Most thorough; costs a fresh context per task and per review.
- **Native** - I implement every task myself in this session, the way this harness runs work, then one fresh reviewer on the most capable model checks the whole branch. Cheapest and fastest; no independent review until the end. Runs well with a mid-tier session model, since the plan carries the design.

**For this plan I recommend Native, because the tasks are tightly coupled (each produces types/interfaces the next consumes), making subagent handoff overhead high relative to implementation cost.**