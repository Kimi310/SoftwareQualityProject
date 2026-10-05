# Vulnerability Management System

- Secure Software Development exam project
- A React (Vite) frontend and a .NET Web API backend.

## Requirements

- Git
- Node.js 18 or newer
- .NET SDK 8 or newer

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

## Notes

- Run the frontend and backend at the same time during development.
- The frontend calls the backend through the /api path (Vite proxy or CORS, depending on your configuration).
