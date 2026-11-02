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

    git clone https://github.com/YOUR-USERNAME/my-app.git
    cd my-app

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
`backend\Api\Entities`. Table creation is still handled by Docker's SQL script.

### Database and API with Docker

With Docker Desktop running, from the repository root in PowerShell:

    Copy-Item .env.example .env
    # Set POSTGRES_PASSWORD in .env before starting.
    docker compose up --build -d

PostgreSQL runs on localhost:5432. Tables are created when the database is first
initialized, and data is kept between runs.
The API runs on http://localhost:8080, with Swagger at http://localhost:8080/swagger
and a database health check at http://localhost:8080/health.

To run the backend locally instead, start only PostgreSQL with
`docker compose up --build -d database`, then follow the Backend section.

## Database tables

- `users`: People who can sign in, their names, roles, and whether their accounts are active.
- `assets`: Systems, applications, or components affected by vulnerabilities.
- `findings`: Reported vulnerabilities, including their details, severity, status, reporter, assigned person, and deadline.
- `finding_attachments`: Evidence files attached to findings, such as screenshots, and who uploaded them.
- `finding_links`: Connections between findings, such as duplicates or problems with the same cause.
- `finding_audit_events`: A history of who changed a finding, what they changed, and when.
