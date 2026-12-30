# Vulnerability Management System

- Secure Software Development exam project
- A React (Vite) frontend and a .NET Web API backend.

## Requirements

- Git
- Docker Desktop
- Node.js 24 or newer (only for running the frontend outside Docker)
- .NET SDK 10 or newer (only for running the backend outside Docker)

## Setup

Clone the repository:

    git clone https://github.com/Matej-Grubisic/vulnerability-management-system.git
    cd vulnerability-management-system

### Full stack with Docker

With Docker Desktop running, from the repository root in PowerShell:

    Copy-Item .env.example .env
    # Set POSTGRES_PASSWORD, KEYCLOAK_ADMIN_PASSWORD, and OIDC_CLIENT_SECRET in .env.
    # Add the Keycloak hostname as described below.
    docker compose up --build -d

If another application already uses host port 5432, set `POSTGRES_PORT=15432`
in `.env` before starting. The API still connects to port 5432 inside Docker.

This starts the frontend, API, PostgreSQL, database migrator, and Keycloak. No local
Node.js or .NET installation is needed for this setup.

- Frontend: http://localhost:5173
- API: http://localhost:8080
- Swagger: http://localhost:8080/swagger
- Database health check: http://localhost:8080/health
- PostgreSQL: localhost:5432
- Keycloak: http://keycloak.vms.test:6060/admin/

Compose sets `VITE_API_URL=http://localhost:8080` for the frontend, matching
the API's published port and overriding any local Vite environment file.
Requests run in the browser, so use `localhost`, not the Docker-only hostname
`api`. Development CORS allows the frontend's exact origin and credentials.
The shared frontend API client includes session cookies.

The frontend container runs the Vite development server; it is not a production
deployment. Source files are copied into the images, so rerun
`docker compose up --build -d` after changing code. Database data is kept between
runs. Use `docker compose down` to stop the stack without deleting the data.

### Keycloak hostname and development storage

Before using Keycloak, open Notepad as administrator and add this line to
`C:\Windows\System32\drivers\etc\hosts`:

    127.0.0.1 keycloak.vms.test

Compose gives Keycloak the same DNS alias inside the Docker network, so the
browser and API container can use the same issuer hostname. Keycloak listens
on port 6060 both inside and outside Docker; use
`http://keycloak.vms.test:6060`, not `localhost`, as its public address.

Set `KEYCLOAK_ADMIN_USERNAME` and `KEYCLOAK_ADMIN_PASSWORD` in the ignored root
`.env`. These bootstrap a temporary administrator on the first startup; they
do not reset an administrator password in an already initialized database.
Use nontrivial credentials and keep them out of source control.

To start only Keycloak:

    docker compose up -d keycloak

Stop any standalone Keycloak container already using port 6060 first. Its
configuration is not transferred automatically: the Compose service has a new
database, so the startup import creates the `vms` realm and client there, but
users must be created or migrated separately. Do not delete the old container until
anything needed from it has been preserved.

Keycloak uses `start-dev --import-realm` and its development-file database, stored in the
`keycloak_data` volume. Container recreation preserves that data.
`docker compose down -v` deletes it along with the application database and
the API's session-encryption keys.
This setup is for local development only, not production.

Compose starts Keycloak in its own container automatically. You do not need to
leave it running continuously to preserve configuration: `docker compose stop`
or `docker compose down` keeps the named volume, and the next
`docker compose up -d` reuses it. Keycloak must be running for login and
Keycloak logout.

### Automatic Keycloak realm setup

Compose mounts `keycloak\vms-realm.json` read-only into Keycloak's startup import
directory. On the first startup, it creates the `vms` realm, the confidential
`vms-backend` client with PKCE S256, client roles `analyst`, `developer`, `pm`,
and `auditor`, and the `vms_roles` ID-token mapper. Backend login and logout
callbacks are configured for Docker port 8080 and local HTTP port 5264.
No application users or user passwords are imported.

For a new realm, choose a strong `OIDC_CLIENT_SECRET` in the ignored root `.env`
before starting Compose. The same value is supplied to Keycloak for substitution
in the import file and to the API. Never commit the secret or put it in a `VITE_`
variable.

**Existing realms are skipped, not overwritten or synchronized.** Your current
`vms` realm, users, client secret, and role assignments are preserved. Keep
`OIDC_CLIENT_SECRET` set to that existing client's secret. Changes to the JSON
only affect new realms; update existing configurations through the admin console
or Admin API. Changing `.env` does not rotate an existing Keycloak client secret.
Do not delete the data volume to apply configuration changes.

### Backend-managed Keycloak login

The .NET API is a confidential OpenID Connect client. It handles authorization
code flow with PKCE, validates the identity, and issues an HttpOnly session
cookie. Client secrets and tokens are not exposed to React.

Realm, client, and role configuration is imported automatically for new
environments as described above. In the Keycloak admin console, select `vms`
and create an enabled user. Under Users > your user > Credentials, set a password,
then assign one application client role. Users and clients in `master` do not
appear in this realm. A user with no password cannot complete ordinary password
login. The API refuses to start without valid OIDC settings.

Start or recreate the API after changing `.env`:

    docker compose up --build -d api

Open http://localhost:5173/login and choose **Sign in with Keycloak**.
The browser navigates to the backend's `/auth/login`, then Keycloak presents its
login form. After successful login, the backend links the identity to a local
application user, creates a session, and redirects to the frontend.
The frontend initializes by calling `/auth/me` with the HttpOnly session cookie.
It does not store JWTs, passwords, or tokens in local/session storage.
Refreshing the page or focusing the browser checks the session again.
Dashboard and Findings require a signed-in session; Reporting remains public.
Session-check failures show an error and retry option rather than pretending
that the user is logged out.

| Endpoint | Behavior |
|----------|----------|
| `GET /auth/login` | Starts Keycloak login with a fixed, configured frontend return URL. |
| `GET /auth/me` | Returns database user ID, display name, role, issuer, subject, and available profile claims, never tokens. |
| `GET /auth/csrf` | Returns a session-bound request token for CSRF protection. |
| `POST /auth/logout` | Requires a valid CSRF token, clears the local cookie, and signs out of Keycloak. |

The frontend's **Sign out** button obtains `requestToken` from `/auth/csrf`
using the shared API client, then submits a normal POST form to `/auth/logout` with a hidden
`__RequestVerificationToken` field. A normal form allows the browser to follow
the redirect to Keycloak; a background fetch is not the logout navigation.
The `X-CSRF-TOKEN` header is also supported for clients that handle navigation
separately. Future cookie-authenticated state-changing endpoints must validate
antiforgery tokens too.

API endpoints require authentication by default and return `401` instead of
redirecting anonymous callers. Health checks and development Swagger stay public.
Session cookies expire after one hour without sliding renewal. Docker persists
Data Protection keys in `api_keys`, so recreating the API does not invalidate
all sessions. This is development storage; production needs HTTPS, protected
keys, and deployment-specific issuer, callback, frontend, and CORS settings.
Keycloak backchannel logout/session revocation is not implemented.

The existing PostgreSQL `users` table stores application users keyed by the
unique `(OidcIssuer, OidcSubject)` pair. The callback and `/auth/me` reuse the same
row, update its display name and mapped role, and return its integer ID for relationships with
findings, assignments, and audit tables. EF Core queries and saves handle user
creation; the unique identity constraint and a targeted conflict retry prevent
duplicate users during concurrent first logins. Credentials remain exclusively in
Keycloak; passwords and tokens are never persisted in the application database.

Users without an application role default to `pending`, with no business-policy
permissions. Keycloak is the source of truth for roles: the database role is
synchronized from the validated session claims, not independently assigned.
Repeated logins never reactivate a disabled user. Inactive users receive `403` on sign-in or `/auth/me`,
but can still sign out. The frontend route guard is session UX, not a substitute
for backend business authorization.

### Public vulnerability reporting

Open `http://localhost:5173/reporting` without an account to submit a vulnerability.
The form collects a title (200 characters), description (10,000), affected
asset/component (200), severity (`critical`, `high`, `medium`, or `low`), and
contact email (254). React and the API validate required fields and input limits.

`POST /public/reports` accepts anonymous requests only. Requests with a valid
session cookie return `403` without saving a report. The JSON body contains `title`, `description`,
`affectedAsset`, `severity`, and `reporterEmail`. The API saves the finding with
status `new`, source `external`, and the current UTC date as its discovery date.
The affected asset is saved as a new, unverified asset name for later triage;
the public form does not list or modify existing assets. No reporter account,
assignee, or due date is set. The asset and finding are saved atomically.

Successful requests return `204` with no finding ID, details, or retrieval URL,
and the form displays an acknowledgement. Validation failures return field-level
`400` errors. There is no public read endpoint; existing authenticated pages and
API authorization remain protected. Submitted text is treated as plain text,
not HTML, and is never fetched as a URL.

The endpoint limits request bodies to 64 KiB and allows five attempts per remote
IP per ten-minute window, with no queue. Excess requests return `429` and
`Retry-After`. Limits are in-memory for a single API instance and reset on restart;
multi-instance deployments need shared or gateway-level abuse controls. Behind
a proxy, configure trusted proxy forwarding before using client IPs for limits.
React shows the form only to anonymous visitors and redirects signed-in users
to `/`. The shared client sends any existing session cookie so the API can
reject authenticated submissions even if the session changed in another tab.
Use HTTPS in production to protect report details and email.

### Manual finding creation

Analysts and PMs can choose **New finding** on `/findings`. This reuses the public
reporting form's fields, length limits, and severity validation, without requiring
a contact email. The API sets status to `new`, discovery date to today (UTC), source
to `internal`, and reporter to the current application user. Clients cannot choose
the reporter, source, status, assignee, or due date. Each submission creates an
asset entry for later triage, using the same atomic save as public reports.

`POST /findings` requires the `CreateFinding` policy, an active application account,
and a session-bound `X-CSRF-TOKEN` obtained from `/auth/csrf`. A valid request returns
`201` with a finding summary. `GET /findings?page=1` requires the `ViewFindings`
policy and an active account; it returns up to 50 summaries, newest first. The list
refreshes after creation. Summaries exclude descriptions and reporter email.
Developers and Auditors can view but cannot create; pending users and anonymous
reporters cannot access the list. Public reporting remains available separately.

### Keycloak role claims and application policies

Startup import creates the client roles `analyst`, `developer`, `pm`, and
`auditor` in the `vms` realm. For an existing realm without those roles, create
them under Clients > vms-backend > Roles. Assign exactly one of those roles
to each application user. External Reporter is anonymous, not a Keycloak role.

The import also configures the mapper directly on the client. If configuring
an existing realm manually, under Clients > vms-backend > Client scopes >
vms-backend-dedicated > Mappers,
choose Configure a new mapper > User Client Role. Use client ID `vms-backend`,
an empty role prefix, claim name `vms_roles`, JSON type `String`, and enable
Multivalued and Add to ID token. Add to access token may also be enabled.
For example, the ID token should contain `"vms_roles": ["analyst"]`.

At login, the API converts the validated ID token's `vms_roles` claims into .NET
`role` claims and sets `TokenValidationParameters.RoleClaimType` to `role`.
Only the four exact lowercase application role names are accepted; unrelated
roles and generic `role` claims are not trusted. Multiple different recognized
roles produce `403` and no session cookie. Duplicate copies of the same role
are accepted as one role. `/auth/me` returns the synchronized application role.

`Service\Authorization\ApplicationPolicies.cs` names the policies registered in
`Api\Setup\AuthenticationConfiguration.cs`, based on `spec.md`:

| Policy | Allowed roles |
|--------|---------------|
| `SubmitPublicReport` | anonymous only |
| `ViewFindings` | analyst, developer, pm, auditor |
| `CreateFinding` | analyst, pm |
| `UpdateFinding` | analyst, developer, pm |
| `AssignFinding` | analyst, pm |
| `ManageSla` | pm |
| `ManageUserRoles` | pm |
| `ReadAuditTrail` | pm, auditor |

Finding creation and listing apply `CreateFinding` and `ViewFindings` respectively.
Future business controller actions must explicitly apply the relevant policy,
for example `[Authorize(Policy = ApplicationPolicies.CreateFinding)]`.
Analysts and PMs can edit and assign any finding and set its due date.
Developers can change status and details only on findings assigned to them.
Only PMs can accept risk. Evidence uploads use `UpdateFinding` without an
ownership restriction. Auditors have read-only access, including finding history.

Sign out and sign in again after configuring or changing roles. Role claims
are a snapshot in the one-hour cookie, so an existing session does not
immediately see Keycloak role changes. Database roles are a projection of those
session claims, not a live revocation mechanism. Session invalidation/revalidation
must be added before implementing immediate permission revocation or PM role
management. Existing pre-mapping cookies have no recognized role and resolve
to `pending` until the next login.

### Backend layers

| Project | Responsibility |
|---------|----------------|
| `backend\Api` | HTTP endpoints and response DTOs, OIDC middleware/callbacks, cookies, CSRF, CORS, and HTTP error handling. |
| `backend\Service` | Application logic and interfaces, including `ICurrentUserService` and its identity validation/mapping implementation. No ASP.NET Core or EF Core dependencies. |
| `backend\Database` | Data-access layer: `AppDbContext`, entities, and EF Core mappings/migrations. |

`Api\Setup\DependencyInjection.cs` is the single dependency registration class.
`Program.cs` calls `AddApplicationServices()` to register all application
interfaces and implementations, the PostgreSQL context, authentication,
authorization, CSRF, CORS, logging, health checks, Swagger, and error handling.
The Service and Database projects do not contain DI registration classes.
Authentication settings, role policies, Data Protection, and CSRF configuration
live in `Api\Setup\AuthenticationConfiguration.cs`. Login-time role mapping,
application-user checks, and OIDC failure responses live in
`Api\Authentication\KeycloakAuthenticationEvents.cs`, which receives its
dependencies through constructor injection. The central DI class registers
this handler and delegates authentication configuration; it contains no
login-processing callbacks.
Application services use scoped lifetimes. The API injects
`ICurrentUserService` into `/auth/me` and translates its result or invalid
session exception into the existing HTTP response. Framework-specific OIDC and
cookie handling stays at the API boundary, not in application services.

Authentication routes are implemented as actions in
`Api\Controllers\AuthController.cs`, using `ControllerBase`, constructor
injection, and authorization attributes. Response DTOs live in `Api\Dto`;
the shared exception handler translates invalid-session/inactive-user errors
into Problem Details. Controllers are registered through the central DI setup
and mapped with `MapControllers()`.

`CurrentUserService` validates the identity and calls `IUserRepository`, defined
in Service and implemented by `Database\Repositories\UserRepository`.
The data-access layer handles PostgreSQL user creation and profile updates; neither the API
endpoint nor Service contains EF Core queries. Both interfaces are registered
centrally in `Api\Setup\DependencyInjection.cs`.

### Frontend outside Docker

To develop the frontend locally with the Docker API, start only the backend
stack from the repository root:

    docker compose up --build -d api

If the frontend container is already running, stop it first with
`docker compose stop frontend` so port 5173 is free. Then:

    cd frontend
    npm ci
    npm run dev

The frontend runs on http://localhost:5173 with live reload.

`frontend\.env.development` sets `VITE_API_URL=http://localhost:8080`, matching
the API port published by Docker. Requests run in the browser, so use `localhost`,
not the Docker-only hostname `api`.

### Backend outside Docker

Start PostgreSQL and Keycloak with `docker compose up -d database keycloak`
from the repository root, and configure the realm/client as above.
In a second PowerShell terminal, replace
`YOUR_DATABASE_PASSWORD` with the password from `.env`:

    cd backend/Api
    dotnet restore
    $env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=vulnerability_management;Username=vms;Password=YOUR_DATABASE_PASSWORD"
    dotnet user-secrets set "Authentication:Oidc:ClientSecret" "YOUR_KEYCLOAK_CLIENT_SECRET"
    dotnet run

The HTTP API runs on http://localhost:5264 (see
`backend\Api\Properties\launchSettings.json`). To use it instead of the Docker
API, create `frontend\.env.development.local` containing:

    VITE_API_URL=http://localhost:5264

Also add `http://localhost:5264/signin-oidc` and
`http://localhost:5264/signout-callback-oidc` to the client's respective
redirect lists, and start login at http://localhost:5264/auth/login.
The API does not read the root `.env` for its OIDC client secret outside Docker;
use .NET user secrets as shown above.

Restart Vite after changing environment files. The frontend and backend run in
separate terminals; leave the frontend on http://localhost:5173.

Use the database name, user, and port from `.env` if you changed the defaults.
`AppDbContext` is registered for dependency injection; entity classes are in
`backend\Database\Entities`. The schema is created by EF Core migrations, which
are applied automatically when the API starts in Development.

### API conventions

- JSON property names are camelCase. Successful responses use the appropriate
  `2xx` status; failed requests use `4xx` or `5xx` with Problem Details
  (`status`, `title`, and optionally `detail` / `instance`). Do not return
  errors inside a `200` response.
- Reuse `frontend\src\api\client.ts` for typed requests and HTTP error handling.
  Response types in `frontend\src\api\schema.ts` are generated from OpenAPI.
  After changing an endpoint, start the Docker API and run `npm run api:generate`
  from `frontend`, then commit the updated schema.
- Development CORS allows only `http://localhost:5173`, for both Docker and
  local backend runs. Other browser origins are not granted access. Configure
  `Cors:AllowedOrigins` (or `Cors__AllowedOrigins__0` in the environment) for
  other deployments; no origins are allowed by default outside Development.
  CORS is a browser policy, not authentication.

## CI/CD

`.github\workflows\ci.yml` runs on every push, pull request, and manual dispatch.
It installs dependencies, lints the frontend, runs backend unit tests,
builds both projects, and builds all three application container images.

The Software Quality project focuses on topics **1 (testability and unit test
design), 5 (black-box techniques), and 6 (white-box techniques)**. The existing
`backend\Api.Tests` project now contains only three focused xUnit test classes:

| Test class | Focus |
|------------|-------|
| `FindingRulesTests` | SLA states, deadline boundaries, due-date validation, and compliance calculations |
| `FindingChangeRulesTests` | Role/assignment decision tables, closing reasons, and reason-length boundaries |
| `CurrentUserServiceTests` | Identity validation and service behavior using an injected in-memory repository fake |

Run the entire test suite from `backend`:

    dotnet test Backend.slnx

The test project references only `Service`; it needs the .NET SDK, not Docker,
PostgreSQL, Keycloak, or an `.env` file. Fixed dates are paired with an explicit
test-controlled current time. No HTTP hosting, browser setup, or category filters
are needed.

### Black-box testing - Part 1: SLA classification

Scope: `FindingRules.GetSlaState` only. Expected results come from the agreed
course-project requirements: closed findings are never overdue (`SLA-01`), open
findings without a due date have no SLA target (`SLA-02`), and an open finding
becomes overdue strictly after its deadline (`SLA-03`). These tests use only the
public inputs and returned state, not the method's internal decisions.

**Equivalence partitioning:** choose representative valid inputs from each
behavioral class instead of testing every status/date combination.

| Requirement | Input partition | Representative inputs | Expected state |
|-------------|-----------------|-----------------------|----------------|
| SLA-01 | Closed finding | Each of `remediated` and `accepted risk`, with a past, missing, or future due date | `Closed` |
| SLA-02 | Open finding without a deadline | `new` or `in progress`, no due date | `NoDueDate` |
| SLA-03 | Open finding with an expired deadline | `triaged`, due one minute before now | `Overdue` |
| SLA-03 | Open finding whose deadline has not passed | `new` due now, or `in progress` due one hour later | `OnTrack` |

These cases are implemented by `FindingRulesTests.EveryFindingHasOneSlaState`.
The closed-finding cases check that a missing or expired deadline must not
override the closed state.

**Boundary-value analysis:** hold the due date fixed and place the current time
immediately before, exactly at, and immediately after it.

| Requirement | Current time relative to deadline | Expected state for an open finding |
|-------------|-----------------------------------|------------------------------------|
| SLA-03 | One tick before | `OnTrack` |
| SLA-03 | Exactly at the deadline | `OnTrack` |
| SLA-03 | One tick after | `Overdue` |

These cases are implemented by `FindingRulesTests.OverdueStartsOnlyAfterTheDeadline`.
One .NET tick is 100 nanoseconds. Both test methods use a fixed UTC time; they
never wait for real time to pass. Invalid status strings are outside this method's
valid-input contract and are checked separately by the status-validation tests.

Run the containing test class from `backend`:

    dotnet test Backend.slnx --filter "FullyQualifiedName~FindingRulesTests"

This part does not change due-date validation, compliance, permissions, or reason
validation; their black-box design will be addressed separately.

### Black-box testing - Part 2: due-date validation

Scope: `FindingRules.IsValidDueDate`. Requirement `DATE-01` says a new due date
must be strictly after the current time and must not precede the discovery
date's midnight UTC. Equality is rejected at the current-time boundary but
accepted at the discovery boundary, provided the due date is still in the future.

**Equivalence partitioning:**

| Requirement | Input partition | Expected result |
|-------------|-----------------|-----------------|
| DATE-01 | Due date at or before now | Invalid |
| DATE-01 | Future due date before discovery midnight | Invalid |
| DATE-01 | Future due date at or after discovery midnight | Valid |

**Boundary-value analysis:** test immediately below, at, and immediately above
each boundary. Keep the other requirement satisfied to isolate the behavior.

| Existing test method | Due date | Other input held valid | Expected result |
|----------------------|----------|------------------------|-----------------|
| `DueDateMustBeInTheFuture` | One tick before now | Discovery is in the past | Invalid |
| `DueDateMustBeInTheFuture` | Exactly now | Discovery is in the past | Invalid |
| `DueDateMustBeInTheFuture` | One tick after now | Discovery is in the past | Valid |
| `DueDateMustNotPrecedeDiscovery` | One tick before discovery midnight | All three due dates are after the fixed current time | Invalid |
| `DueDateMustNotPrecedeDiscovery` | Exactly discovery midnight | All three due dates are after the fixed current time | Valid |
| `DueDateMustNotPrecedeDiscovery` | One tick after discovery midnight | All three due dates are after the fixed current time | Valid |

Both methods remain in `FindingRulesTests`. The existing cases now use ticks
instead of seconds to exercise the smallest representable `DateTime` difference;
one missing case immediately after discovery midnight has been added. All dates
are fixed UTC inputs, with no parsing, real clock, or additional test setup.

Run just these cases from `backend`:

    dotnet test Backend.slnx --filter "FullyQualifiedName~DueDateMustBeInTheFuture|FullyQualifiedName~DueDateMustNotPrecedeDiscovery"

Compliance, permission decisions, and closing-reason validation are outside
this part.

### Black-box testing - Part 3: permission decisions

Scope: `FindingPermissions.CanChange` and `FindingPermissions.CanSetStatus`.
The agreed requirements allow analysts and PMs to change any finding (`PERM-01`),
allow developers to change only their own assigned findings with a known user ID
(`PERM-02`), and reject other or missing roles (`PERM-03`). Among eligible users,
only PMs may accept risk (`PERM-04`).

**Decision table for changing a finding:** IDs `1` and `2` represent different
users; their actual numeric values do not matter.

| Requirement | Role | User ID | Assignee | May change? |
|-------------|------|---------|----------|-------------|
| PERM-01 | Each of `analyst` and `pm` | `1` | Unassigned or `2` | Yes |
| PERM-02 | `developer` | `1` | `1` | Yes |
| PERM-02 | `developer` | `1` | `2` | No |
| PERM-02 | `developer` | `1` | Unassigned | No |
| PERM-02 | `developer` | Missing | `1` or unassigned | No |
| PERM-03 | `auditor`, `pending`, missing, or unrecognized | `1` | `1` | No |

These cases are implemented by `FindingChangeRulesTests.WhoMayChangeAFinding`.
The existing theory now also checks an unassigned finding for a PM, a developer
without a user ID on an assigned finding, and an unrecognized role. No new test
class, helper, or framework is needed.

**Decision table for the additional status restriction:** assume the user
already meets the change-permission requirement.

| Requirement | Role | Requested status | Passes status restriction? |
|-------------|------|------------------|----------------------------|
| PERM-04 | `pm` | `accepted risk` | Yes |
| PERM-04 | Each of `analyst` and `developer` | `accepted risk` | No |
| PERM-04 | Each of `analyst`, `developer`, and `pm` | Each of `new`, `triaged`, `in progress`, and `remediated` | Yes |

The existing `OnlyPmsMayAcceptARisk` and `OtherStatusesDoNotRequirePmApproval`
theories cover this table unchanged. `CanSetStatus` checks only the extra status
restriction; a true result is not sufficient authorization on its own. These
unit tests do not verify HTTP policies or database enforcement.

Run just these permission cases from `backend`:

    dotnet test Backend.slnx --filter "FullyQualifiedName~WhoMayChangeAFinding|FullyQualifiedName~OnlyPmsMayAcceptARisk|FullyQualifiedName~OtherStatusesDoNotRequirePmApproval"

Compliance and closing-reason validation remain outside this part.

### Black-box testing - Part 4: closing reasons and compliance

This part completes the black-box design for the selected finding rules,
reusing the existing test classes. It does not extend the current-user service
tests or start white-box analysis.

#### Closing-reason partitions and boundaries

Scope: `StatusChangeRules.ReasonProblem`. A closing status requires a nonempty
reason (`REASON-01`); a supplied reason can contain at most 500 characters
(`REASON-02`), with no control characters except CR, LF, and tab (`REASON-03`).
The input is already trimmed by the caller. Whitespace trimming and HTTP input
handling are outside these tests.

| Requirement | Input partition | Expected result |
|-------------|-----------------|-----------------|
| REASON-01 | Each closing status (`remediated`, `accepted risk`) with null or empty reason | Closing-reason error |
| REASON-01 | Each closing status with ordinary nonempty text | No error |
| REASON-01 | Each open status with null reason, or `triaged` with empty reason | No error |
| REASON-01 | `in progress` with ordinary nonempty text | No error |
| REASON-03 | Text containing CR, LF, or tab, tested separately | No error |
| REASON-03 | Text containing ESC, NUL, or DEL | Control-character error |
| REASON-02/03 | Optional reason for `triaged` that exceeds the limit or contains NUL | Corresponding validation error |

`ReasonsAreValidatedForTheRequestedStatus` covers reason presence.
`ReasonsAllowOnlyLineBreaksAndTabsAsControlCharacters` covers character
partitions separately, so a failure has a clear cause. Error assertions check
the exact returned message, not just whether some error occurred.

**Boundary-value analysis:** `ReasonsHaveALimit` uses ordinary text with a
closing status, keeping character validity satisfied.

| Reason length | Expected result |
|---------------|-----------------|
| 1 | No error: the smallest nonempty reason |
| 499 | No error: immediately below the upper limit |
| 500 | No error: exactly at the upper limit |
| 501 | Length error: immediately above the upper limit |

The empty-reason cases in the presence theory cover length zero. The length
theory also checks that an optional reason must still obey the 500-character
limit.

#### Compliance partitions and rounding

Scope: `FindingRules.CompliancePercent`. Requirement `SLA-04` defines the
percentage of on-track findings among open findings with due dates, rounded
down to a whole percent. With no such findings, the result is null.

| Partition | On track | Overdue | Expected percentage |
|-----------|----------|---------|---------------------|
| Nothing to measure | 0 | 0 | `null` |
| All overdue, smallest nonzero total | 0 | 1 | 0 |
| All on track, smallest nonzero total | 1 | 0 | 100 |
| Exact mixed percentage | 3 | 1 | 75 |
| Fraction below the rounding midpoint | 1 | 2 | 33 |
| Fraction above the rounding midpoint | 2 | 1 | 66 |
| Positive percentage below 1% | 1 | 199 | 0 |
| Percentage below 100% with an overdue finding | 199 | 1 | 99 |

These are covered by `ComplianceIsRoundedDown` and
`ComplianceIsUnknownWithoutDueDates`. Expected values are explicit examples
from the requirement, not computed using a copy of the production formula.
Counts are nonnegative, and their sum fits in an `int`; invalid counts are
outside the selected contract. These tests do not verify database aggregation
or whether callers exclude closed findings and findings without due dates.

Run both affected test classes from `backend`:

    dotnet test Backend.slnx --filter "FullyQualifiedName~FindingChangeRulesTests|FullyQualifiedName~FindingRulesTests"

### Black-box testing - Part 5: current-user service

Scope: `CurrentUserService.GetCurrentUserAsync`. The agreed requirements demand
an authenticated identity with nonempty issuer and subject (`USER-01`), allow
optional profile claims with display-name fallback (`USER-02`), resolve the
application user through the repository (`USER-03`), and reject inactive users
or conflicting recognized roles (`USER-04`).

**Equivalence partitioning and decision cases:**

| Requirement | Input partition | Expected result |
|-------------|-----------------|-----------------|
| USER-01 | Unauthenticated identity, even with issuer and subject | `InvalidSessionException` |
| USER-01 | Authenticated identity with either required claim missing or empty | `InvalidSessionException` |
| USER-02 | Name and username both supplied | Display name uses name |
| USER-02 | Name missing, empty, or whitespace; username supplied | Display name uses username |
| USER-02 | Name missing; username missing, empty, or whitespace | Display name uses subject |
| USER-02 | All optional profile claims missing | Login succeeds; raw username, name, and email remain null |
| USER-03 | Valid identity resolved through the fake repository | Returned application ID, display name, and role match the expected user |
| USER-03 | Same identity signs in again, including after role removal | Application ID stays the same; removed role becomes `pending` |
| USER-04 | Two different recognized roles | `InvalidRoleAssignmentException` |
| USER-04 | Inactive application user | `InactiveUserException` |

Most cases already existed. `DisplayNameFallsBackWhenProfileTextIsMissingOrBlank`
adds the five missing fallback examples, and
`OptionalProfileClaimsAreNotRequired` now also checks the subject fallback.
`MapsAuthenticatedOidcIdentity` already checks that a supplied name takes
precedence over username, so no duplicate case is added.

The service receives `IUserRepository`; the existing handwritten
`TestUserRepository` replaces the database. Each test has its own fake, with no
shared user state or new mocking framework. Repository-backed ID and role
behavior is simulated: these tests do not establish real database persistence,
token validation, or Keycloak interoperability.

Run this class from `backend`:

    dotnet test Backend.slnx --filter "FullyQualifiedName~CurrentUserServiceTests"

### Requirements traceability

This is the consolidated index for the agreed course-project requirements,
not a claim that every application requirement is tested. The tables above
describe how inputs were selected independently of the implementation.

| Requirement | Test class | Test methods |
|-------------|------------|--------------|
| SLA-01: closed findings are never overdue | `FindingRulesTests` | `EveryFindingHasOneSlaState`, `OverdueMeansPastDueAndStillOpen` |
| SLA-02: no deadline means no SLA target | `FindingRulesTests` | `EveryFindingHasOneSlaState`, `NoDueDateIsNeverOverdue` |
| SLA-03: overdue strictly after the deadline | `FindingRulesTests` | `OverdueStartsOnlyAfterTheDeadline`, `OverdueMeansPastDueAndStillOpen` |
| SLA-04: floored compliance percentage, null when unavailable | `FindingRulesTests` | `ComplianceIsRoundedDown`, `ComplianceIsUnknownWithoutDueDates` |
| DATE-01: future due date, not before discovery midnight | `FindingRulesTests` | `DueDateMustBeInTheFuture`, `DueDateMustNotPrecedeDiscovery` |
| PERM-01: analysts and PMs may change any finding | `FindingChangeRulesTests` | `WhoMayChangeAFinding` |
| PERM-02: developers require a known ID matching the assignee | `FindingChangeRulesTests` | `WhoMayChangeAFinding` |
| PERM-03: other or missing roles may not change findings | `FindingChangeRulesTests` | `WhoMayChangeAFinding` |
| PERM-04: only otherwise eligible PMs may accept risk | `FindingChangeRulesTests` | `OnlyPmsMayAcceptARisk`, `OtherStatusesDoNotRequirePmApproval` |
| REASON-01: closing requires nonempty reason | `FindingChangeRulesTests` | `ReasonsAreValidatedForTheRequestedStatus` |
| REASON-02: at most 500 characters | `FindingChangeRulesTests` | `ReasonsHaveALimit` |
| REASON-03: only CR, LF, and tab are allowed control characters | `FindingChangeRulesTests` | `ReasonsAllowOnlyLineBreaksAndTabsAsControlCharacters` |
| USER-01: authentication and required identity claims | `CurrentUserServiceTests` | `RejectsMissingIdentityClaims`, `RejectsAnonymousPrincipalsEvenWithIdentityClaims`, `RejectsPrincipalsWithoutAnIdentity` |
| USER-02: optional profile and display-name fallback | `CurrentUserServiceTests` | `MapsAuthenticatedOidcIdentity`, `OptionalProfileClaimsAreNotRequired`, `DisplayNameFallsBackWhenProfileTextIsMissingOrBlank` |
| USER-03: repository-backed application identity | `CurrentUserServiceTests` | `MapsAuthenticatedOidcIdentity`, `RepeatedSignInKeepsTheSameApplicationId`, `RoleRemovalUpdatesTheSameApplicationUser` |
| USER-04: inactive users and conflicting recognized roles denied | `CurrentUserServiceTests` | `InactiveUsersAreDenied`, `ConflictingRecognizedRolesAreRejected` |

The selected black-box scope is now covered by explicit input partitions,
boundary values, and permission decision tables. No white-box coverage claim
is inferred from this mapping; that analysis is a separate step.

### White-box testing: decisions and control flow

Black-box cases were selected from the agreed requirements. White-box analysis
now inspects the implementation to check which decisions those same cases
exercise. The scope is four source files in `Service`: `FindingRules`,
`FindingPermissions`, `StatusChangeRules`, and `CurrentUserService`.

#### Decision-to-test mapping

| Method | Decisions and paths exercised | Existing tests |
|--------|------------------------------|----------------|
| `GetSlaState` | Closed returns immediately; otherwise missing due date returns immediately; otherwise compare deadline and current time for overdue/on-track | `EveryFindingHasOneSlaState`, `OverdueStartsOnlyAfterTheDeadline` |
| `IsOverdue` | Comparison with `Overdue` returns true for an expired open finding and false for other states | `OverdueMeansPastDueAndStillOpen`, `NoDueDateIsNeverOverdue` |
| `CompliancePercent` | Zero total returns null; positive total calculates the floored percentage | `ComplianceIsUnknownWithoutDueDates`, `ComplianceIsRoundedDown` |
| `IsValidDueDate` | First condition false skips discovery comparison; first true and second false rejects; both true accept | `DueDateMustBeInTheFuture`, `DueDateMustNotPrecedeDiscovery` |
| `CanChange` | Analyst/PM allowed; developer without ID rejected; developer with matching/nonmatching assignee allowed/rejected; other roles rejected | `WhoMayChangeAFinding` |
| `CanSetStatus` | Non-risk status needs no extra approval; accepted risk requires PM rather than analyst/developer | `OtherStatusesDoNotRequirePmApproval`, `OnlyPmsMayAcceptARisk` |
| `ReasonProblem` | Missing text returns a closing error or null; otherwise excessive length returns an error; otherwise invalid control characters return an error; valid text returns null | `ReasonsAreValidatedForTheRequestedStatus`, `ReasonsHaveALimit`, `ReasonsAllowOnlyLineBreaksAndTabsAsControlCharacters` |
| `GetCurrentUserAsync` | Reject missing/unauthenticated identity or missing required claims; choose name/username/subject; resolve role and repository user; reject inactive user or return active user | `RejectsPrincipalsWithoutAnIdentity`, `RejectsAnonymousPrincipalsEvenWithIdentityClaims`, `RejectsMissingIdentityClaims`, profile/fallback tests, `InactiveUsersAreDenied`, `MapsAuthenticatedOidcIdentity` |

For example, `GetSlaState` has three ordered decisions and four terminal states:

```mermaid
flowchart TD
    A{Closed status?} -->|Yes| B[Closed]
    A -->|No| C{Due date missing?}
    C -->|Yes| D[NoDueDate]
    C -->|No| E{Deadline before now?}
    E -->|Yes| F[Overdue]
    E -->|No| G[OnTrack]
```

Order matters: a closed finding never reaches the deadline decision. For
`IsValidDueDate`, the `&&` similarly skips the discovery comparison when the due
date is not in the future. For `CanChange`, the developer ID check prevents two
null IDs from being treated as an ownership match.

`ReasonProblem` uses early returns. Its `Any` predicate stops scanning when a
disallowed character is found; ordinary text reaches the end without a match.
Separate CR, LF, and tab examples exercise each allowed-control exception.
`ConflictingRecognizedRolesAreRejected` also checks the exception from the
role-resolution call before the service reaches the repository.

#### Coverage evidence

Collect coverage with the existing Coverlet package, from `backend`:

    dotnet test Backend.slnx --collect:"XPlat Code Coverage"

The collector writes `coverage.cobertura.xml` in a run-specific folder under
`Api.Tests\TestResults`. Generated reports remain ignored by Git; the measured
summary is recorded here rather than adding coverage tooling or generated files.

On 2026-12-30, the initial run passed all 108 cases. All selected rules had full
measured line and branch coverage, but the service's generated async method had
25/26 branch outcomes covered (96.15%). Inspection identified the missing
`principal.Identity` null path. `RejectsPrincipalsWithoutAnIdentity` adds one
focused case asserting `InvalidSessionException`, rather than another test
class or fixture.

The final run passed all 109 cases and reported:

| Source file | Covered executable lines | Covered branch outcomes | Line coverage | Branch coverage |
|-------------|--------------------------|-------------------------|---------------|-----------------|
| `Rules\FindingRules.cs` | 7/7 | 10/10 | 100% | 100% |
| `Rules\FindingPermissions.cs` | 7/7 | 10/10 | 100% | 100% |
| `Rules\StatusChangeRules.cs` | 9/9 | 14/14 | 100% | 100% |
| `Services\CurrentUserService.cs` | 22/22 | 26/26 | 100% | 100% |

The service totals include both its constructor and the generated async
`<GetCurrentUserAsync>...` state-machine entry in the XML. Reading only the
parent `CurrentUserService` entry would measure the constructor, not the method.
Branch counts are Coverlet's instrumented outcomes, not a count of requirements
or a guarantee of condition coverage, MC/DC, or all possible execution paths.
The explicit decision mapping supplements these measurements.

Coverage does not prove that assertions are correct, that the agreed
requirements are complete, or that all combinations of inputs, cancellation,
repository failures, and asynchronous scheduling are tested. The null-principal
framework guard is not separately tested. This is coverage of the selected
source files only, not the entire service assembly or application.

### Test-scope limitations

HTTP, database, frontend, attachment, audit, and DAST suites have been removed
from this course-project baseline. This intentionally reduces regression coverage;
the remaining tests do not establish end-to-end or production security assurance.
Frontend lint/build checks and application container builds remain in CI. Unit-test
failures block publishing.

After all checks pass on `master` (push or manual dispatch), CI publishes:

- `ghcr.io/matej-grubisic/vulnerability-management-system/frontend`
- `ghcr.io/matej-grubisic/vulnerability-management-system/api`
- `ghcr.io/matej-grubisic/vulnerability-management-system/migrator`

Each image receives `latest` and `sha-<full-commit-sha>` tags. Pull requests and
other branches never publish images. Publishing uses the built-in `GITHUB_TOKEN`
with `packages: write` permission; no registry password needs to be added to
repository secrets. GitHub Actions must be enabled and organization policies
must allow package creation. Existing GHCR packages must grant this repository
Actions access if they were created separately.

The published frontend uses the existing development-server Dockerfile, not a
production web-server image. This pipeline publishes images; it does not deploy
or restart any running environment.

## Resetting and migrating the development database

The schema is managed by EF Core migrations in `backend/Database/Migrations`.
They are applied automatically when the API starts in Development.

### Reset to a clean database

This deletes all local data.

    docker compose down -v
    docker compose up --build -d

### Change the schema

1. Edit the entity classes in `backend/Database/Entities` (and `AppDbContext` if needed).
2. Create a migration:

       dotnet ef migrations add <MigrationName> --project backend/Database --startup-project backend/Api

3. Restart the API to apply it, or apply it manually:

       dotnet ef database update --project backend/Database --startup-project backend/Api

Running `dotnet ef` needs the connection string. Set it once with user secrets:

    dotnet user-secrets init --project backend/Api
    dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=vulnerability_management;Username=vms;Password=YOUR_DATABASE_PASSWORD" --project backend/Api

Install the EF tool once if it is missing:

    dotnet tool install --global dotnet-ef

### Check the result

    docker compose exec database sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "\dt"'

This lists the tables, which should match the Database tables section below
plus `__EFMigrationsHistory`.

### Changed the database password?

PostgreSQL reads `POSTGRES_PASSWORD` only when the volume is first created.
After changing it in `.env`, reset the database as described above.

## Database tables

- `users`: People who can sign in, their names, roles, and whether their accounts are active.
- `assets`: Systems, applications, or components affected by vulnerabilities.
- `findings`: Reported vulnerabilities, including their details, severity, status, reporter, assigned person, and deadline.
- `finding_attachments`: Evidence files attached to findings, such as screenshots, and who uploaded them.
- `finding_links`: Connections between findings, such as duplicates or problems with the same cause.
- `finding_audit_events`: A history of who changed a finding, what they changed, and when.


## Users

If you built docker beforehand remember to do:

```
docker compose down -v
```
to remove the volumes then build the docker again to make sure they apply



| Username         | Password         | Role        |
| ---------------- | ---------------- | ----------- |
| `test-analyst`   | `pass-analyst`   | `analyst`   |
| `test-developer` | `pass-developer` | `developer` |
| `test-pm`        | `pass-pm`        | `pm`        |
| `test-auditor`   | `pass-auditor`   | `auditor`   |
