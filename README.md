# Vulnerability Management System

- Secure Software Development exam project
- A React (Vite) frontend and a .NET Web API backend.

## Requirements

- Git
- Node.js 18 or newer
- .NET SDK 8 or newer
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

In a second terminal:

    cd backend/Api
    dotnet restore
    dotnet run

The port is listed in backend/Api/Properties/launchSettings.json

### Database

With Docker Desktop running, from the repository root in PowerShell:

    Copy-Item .env.example .env
    # Set POSTGRES_PASSWORD in .env before starting.
    docker compose up --build -d

PostgreSQL runs on localhost:5432. Tables are created when the database is first
initialized, and data is kept between runs.

## Database tables

- `users`: People who can sign in, their names, roles, and whether their accounts are active.
- `assets`: Systems, applications, or components affected by vulnerabilities.
- `findings`: Reported vulnerabilities, including their details, severity, status, reporter, assigned person, and deadline.
- `finding_attachments`: Evidence files attached to findings, such as screenshots, and who uploaded them.
- `finding_links`: Connections between findings, such as duplicates or problems with the same cause.
- `finding_audit_events`: A history of who changed a finding, what they changed, and when.
