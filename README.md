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
    # Set POSTGRES_PASSWORD and KEYCLOAK_ADMIN_PASSWORD in .env before starting.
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
`api`. Development CORS already allows the frontend's origin.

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
database, so recreate the `vms` realm, client, and test user there, or migrate
the existing configuration separately. Do not delete the old container until
anything needed from it has been preserved.

Keycloak uses `start-dev` and its development-file database, stored in the
`keycloak_data` volume. Container recreation preserves that data.
`docker compose down -v` deletes it along with the application database.
This setup is for local development only, not production.

The hostname and service are infrastructure preparation only. Backend-managed
OIDC login, callbacks, session cookies, and application authorization are not
implemented yet.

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

Start PostgreSQL with `docker compose up -d database` from the repository root.
In a second PowerShell terminal, replace
`YOUR_DATABASE_PASSWORD` with the password from `.env`:

    cd backend/Api
    dotnet restore
    $env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=vulnerability_management;Username=vms;Password=YOUR_DATABASE_PASSWORD"
    dotnet run

The HTTP API runs on http://localhost:5264 (see
`backend\Api\Properties\launchSettings.json`). To use it instead of the Docker
API, create `frontend\.env.development.local` containing:

    VITE_API_URL=http://localhost:5264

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
It installs dependencies, lints the frontend, runs frontend and backend tests,
builds both projects, and builds all three application container images.

Frontend tests use Vitest (`npm test` from `frontend`). An empty suite is allowed
for now; add `*.test.ts` or `*.test.tsx` files as tests are introduced. Backend
tests run through `dotnet test Backend.slnx` from `backend`; add future test
projects to that solution so CI discovers them. There are currently no tests,
so successful test steps do not yet indicate test coverage. Test failures block
publishing. Tests currently do not need a database or `.env` file.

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
