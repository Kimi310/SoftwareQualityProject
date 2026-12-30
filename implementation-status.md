# Vulnerability Management System - Trello Implementation Status

Generated from Trello board export analysis and codebase inspection (2026-11-21)

Historical snapshot: the Software Quality course-project baseline now keeps only
focused backend unit tests. See README.md for the current test scope and commands;
the frontend/integration tests and ZAP pipeline mentioned below have been removed.

## Summary

| Category | Cards | Implemented | Partial | Not Started |
|----------|-------|-------------|---------|-------------|
| **Init / Foundation** | 6 | 6 | 0 | 0 |
| **Authentication & Authorization** | 3 | 2 | 1 | 0 |
| **Findings Management** | 8 | 2 | 1 | 5 |
| **Audit & Security** | 4 | 0 | 0 | 4 |
| **Reporting & Dashboard** | 3 | 0 | 0 | 3 |
| **Threat Modeling** | 1 | 0 | 0 | 1 |
| **TOTAL** | **25** | **10** | **2** | **13** |

---

## Detailed Card Mapping

### ✅ Fully Implemented (10 cards)

| idShort | Trello Card | List | Evidence |
|---------|-------------|------|----------|
| 1 | Create repo | Done 🎉 | Monorepo with frontend/, backend/, keycloak/, .github/, database/ |
| 20 | [INIT 1] Initialize C# ASP.NET Core Web API | Done 🎉 | `backend/Api/Program.cs`, Swagger, health checks, DI, logging, CORS, rate limiting |
| 21 | [INIT 1] Initialize React frontend | Done 🎉 | `frontend/src/main.tsx`, Vite, TypeScript, React Router, API client, placeholder pages |
| 22 | [INIT 2] Set up database and EF Core | Done 🎉 | `backend/Database/AppDbContext.cs`, 7 entities, migration `20261109134021_InitialCreate.cs`, Docker Compose |
| 23 | [INIT 3] Connect React to C# backend | Done 🎉 | `frontend/src/api/client.ts`, CORS config, test endpoint connectivity |
| 24 | [INIT 4] Configure OIDC identity provider | Done 🎉 | Keycloak realm (`keycloak/vms-realm.json`), `OidcSettings.cs`, `AuthenticationConfiguration.cs`, React OIDC client |
| 25 | [INIT 5] Automated testing and build checks | Done 🎉 | `.github/workflows/ci.yml` (frontend lint/test/build, backend test/build, Docker build, ZAP DAST) |
| 3 | Implement OIDC authentication | Done 🎉 | `AuthController.cs` (login/me/csrf/logout), `AuthProvider.tsx`, `RequireAuth.tsx`, JWT validation, cookie auth |
| 5 | Build public vulnerability reporting form | Done 🎉 | `ReportingPage.tsx`, `PublicReportsController.cs`, `PublicReportRequest.cs`, `PublicReportRepository.cs` |
| 7 | Allow external reporters to submit findings | Done 🎉 | Same as #5 — public form creates findings via `PublicReportsController.Submit()` |

---

### 🔄 Partially Implemented (2 cards)

| idShort | Trello Card | List | Checklist Progress | Status |
|---------|-------------|------|-------------------|--------|
| 4 | Implement RBAC | Doing | **2/8** complete | Roles defined, policies configured, but **not fully applied** to all endpoints |
| 6 | Allow Analysts/PMs to create findings manually | Code Review | **6/6** complete | Create endpoint exists with policy; missing: update, assign, SLA, search, attachments |

#### RBAC (Card #4) — 2/8 checklist items complete
- ✅ Define roles (Analyst, Developer, PM, Auditor, Pending) — `ApplicationRoles.cs`
- ✅ Define policies (ViewFindings, CreateFinding, UpdateFinding, AssignFinding, ManageSla, ManageUserRoles, ReadAuditTrail) — `ApplicationPolicies.cs` + `AuthenticationConfiguration.cs:105-123`
- ❌ Apply `ViewFindings` policy to all GET endpoints
- ❌ Apply `CreateFinding` policy (done on POST /findings only)
- ❌ Apply `UpdateFinding` policy (no PUT/PATCH endpoint exists)
- ❌ Apply `AssignFinding` policy (no assignment endpoint exists)
- ❌ Apply `ManageSla` policy (no SLA endpoint exists)
- ❌ Apply `ManageUserRoles` policy (no user management endpoint exists)

#### Manual Finding Creation (Card #6) — 6/6 checklist items complete
- ✅ POST `/api/findings` with `CreateFinding` policy
- ✅ `CreateFindingRequest` DTO
- ✅ `FindingForm.tsx` component
- ✅ Frontend `createFinding()` API call with CSRF
- ✅ Authorization checks (`canCreateFinding` role guard)
- ✅ Database `FindingRepository.CreateAsync()`
- ⚠️ **But**: Only CREATE implemented; UPDATE/ASSIGN/SLA/SEARCH/ATTACHMENTS missing (see Card #6 gap)

---

### ❌ Not Started (13 cards)

| idShort | Trello Card | List | Spec Requirements | Database Ready? |
|---------|-------------|------|-------------------|-----------------|
| 8 | Implement finding assignment and due dates | Backlog | FIND-04 (MUST) | ✅ Yes (`AssignedToUserId`, `DueAt` on Finding) |
| 9 | Implement finding search and filters | Doing | FIND-05 (MUST) | ✅ Yes (all filterable fields exist) |
| 10 | Build dashboard (severity/status) | Doing | FR-RPT-01 (MUST) | ❌ No summary endpoint |
| 11 | Allow PMs to change user roles | Backlog | AUTH-04 (SHOULD) | ✅ Yes (`Role` on User) |
| 12 | Support file attachments on findings | Done on `feature/finding-attachments` | FIND-03 (SHOULD) | ✅ Yes (size and SHA-256 added; upload, list and download endpoints; Evidence panel) |
| 13 | Record every finding change in audit trail | Backlog | FIND-06, AUDIT-01 (SHOULD) | ✅ Yes (`FindingAuditEvent` entity) |
| 14 | Link related findings and duplicates | Backlog | FIND-07 (SHOULD) | ✅ Yes (`FindingLink` entity) |
| 15 | Protect finding details using encryption | Backlog | FIND-11 (SHOULD) | ❌ Not implemented |
| 16 | Implement structured audit logging | Backlog | AUDIT-01 (SHOULD) | ✅ Entity ready, no logging |
| 17 | Allow PMs/Auditors to read audit trail | Backlog | AUDIT-02 (SHOULD) | ✅ Policy defined, no endpoint |
| 18 | Export vulnerability reports | Backlog | FR-RPT-02 (SHOULD) | ❌ No export endpoint |
| 19 | Display SLA compliance/overdue findings | Backlog | FR-RPT-04 (SHOULD) | ✅ `DueAt` field exists, no logic |
| 26 | Make a threat model | Backlog | Stretch | N/A |

---

## Database vs. API Gap Analysis

The database schema is **ahead** of the API implementation:

| Entity | Table Columns | API Endpoints |
|--------|---------------|---------------|
| **Finding** | Id, Title, Description, AssetId, Severity, DiscoveryDate, Status, Source, ReportedByUserId, ReporterEmail, **AssignedToUserId**, **DueAt**, CreatedAt, UpdatedAt | GET (list), POST (create) — **missing: GET by id, PUT, PATCH, assignment, SLA** |
| **FindingAttachment** | Id, FindingId, FileName, ContentType, Content, SizeBytes, Sha256, UploadedByUserId, CreatedAt | GET list, POST upload, GET download under `/findings/{id}/attachments` |
| **FindingAuditEvent** | Id, FindingId, ActorUserId, Action, Details, OccurredAt | **None** |
| **FindingLink** | Id, FindingId, RelatedFindingId, Relationship, CreatedByUserId, CreatedAt | **None** |
| **User** | Id, OidcIssuer, OidcSubject, DisplayName, Role, IsActive | **None** (only via `/auth/me`) |
| **Asset** | Id, Name | Implicit via Finding |

---

## Frontend Gaps

| Page | Current State | Missing |
|------|---------------|---------|
| `DashboardPage.tsx` | Static UI with role gate | Data fetching, summary cards, charts, SLA compliance |
| `FindingsPage.tsx` | List (paginated), create form | Search/filter controls, sort, detail view, edit, assign, attachments, audit trail, links |
| `ReportingPage.tsx` | ✅ Complete | — |
| `LoginPage.tsx` | ✅ Complete | — |

---

## Next Steps (Priority Order)

1. **Complete RBAC enforcement** — Apply all 7 policies to respective endpoints in `FindingsController.cs`
2. **Implement finding search/filter** — Add query params to `GET /api/findings` (status, severity, assignee, asset, date range)
3. **Build dashboard summary endpoint** — `GET /api/findings/summary` returning counts by severity/status + overdue count
4. **Add finding update/assignment endpoints** — PUT/PATCH `/api/findings/{id}` with `UpdateFinding`/`AssignFinding` policies
5. **Implement audit trail** — Auto-log changes in `FindingRepository` create/update; add `GET /api/findings/{id}/audit`
6. **Add attachments support** — POST `/api/findings/{id}/attachments`, GET list/download
7. **Add finding links** — POST `/api/findings/{id}/links` for duplicates/related
8. **User role management** — PUT `/api/users/{id}/role` with `ManageUserRoles` policy
9. **Export reports** — GET `/api/reports/export` with integrity protection
10. **SLA compliance** — Background job or computed field for overdue findings

---

## Known Gaps

| Area | Gap | Where to fix |
|------|-----|--------------|
| FIND-04 assignment | `PATCH /findings/{id}/assignment` treats a null field as "unchanged", so a finding cannot be unassigned and a due date cannot be cleared yet. | `UpdateFindingAssignmentRequest`, `FindingRepository.UpdateAssignmentAsync` |
| FIND-11 encryption | Finding descriptions are stored and returned in plain text (`GET /findings/{id}`). | Encrypt on write in `FindingRepository.CreateAsync`; decrypt in `FindingRepository.ToDetail`, the single read path for descriptions. |
