# Vulnerability Management System

- Secure Software Development exam project
- A React (Vite) frontend and a .NET Web API backend.

## Requirements

- Git
- Node.js 18 or newer
- .NET SDK 10 or newer
- Docker Desktop

## Setup

Clone the repository:

    git clone https://github.com/Matej-Grubisic/vulnerability-management-system.git
    cd vulnerability-management-system

### Frontend

    cd frontend
    npm install
    npm run dev

The frontend runs on http://localhost:5173

### Backend

Start the database below first. In a second PowerShell terminal, replace
`YOUR_DATABASE_PASSWORD` with the password from `.env`:

    cd backend/Api
    dotnet restore
    $env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=vulnerability_management;Username=vms;Password=YOUR_DATABASE_PASSWORD"
    dotnet run

The port is listed in backend/Api/Properties/launchSettings.json

Use the database name, user, and port from `.env` if you changed the defaults.
`AppDbContext` is registered for dependency injection; entity classes are in
`backend\Database\Entities`. The schema is created by EF Core migrations, which
are applied automatically when the API starts in Development.

### Database and API with Docker

With Docker Desktop running, from the repository root in PowerShell:

    Copy-Item .env.example .env
    # Set POSTGRES_PASSWORD in .env before starting.
    docker compose up --build -d

PostgreSQL runs on localhost:5432. Tables are created by EF Core migrations when
the API starts, and data is kept between runs.
The API runs on http://localhost:8080, with Swagger at http://localhost:8080/swagger
and a database health check at http://localhost:8080/health.

To run the backend locally instead, start only PostgreSQL with
`docker compose up -d database`, then follow the Backend section.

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
