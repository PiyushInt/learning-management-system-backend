# Learning Management System

A React application backed by a C# ASP.NET Core API and PostgreSQL. Teachers create courses and assignments; students enroll and submit work.

## Stack

- Frontend: React, Vite, Redux Toolkit, Axios
- Backend: .NET 10, ASP.NET Core controllers, Entity Framework Core, Npgsql
- Database: PostgreSQL 15+ (the existing Prisma table structure is preserved)
- Authentication: bcrypt passwords and HS256 JWTs with teacher/student authorization
- Tests: xUnit integration tests against isolated PostgreSQL databases

## Structure

```text
frontend/                 Existing React application
backend-dotnet/Lms.Api/    C# API, entities, services, EF migrations
backend-dotnet/Lms.Api.Tests/  API and database adoption tests
backend/                  Legacy Express API and original Prisma migrations
start_app.sh              Starts React and .NET; supports Express rollback
```

## Run with a fresh local database

Install .NET 10 SDK, Node.js 22.12+ and Docker Compose (or use an existing PostgreSQL server).

```bash
cp backend-dotnet/.env.example backend-dotnet/.env
# Edit backend-dotnet/.env and replace the JWT secret.
docker compose -f backend-dotnet/compose.yaml up -d --wait db
bash backend-dotnet/run.sh --migrate
bash start_app.sh
```

React uses port 5173 and proxies `/api` to the .NET API at port 5050. Schema migrations are explicit commands; starting the API never recreates tables or applies migrations.

**Existing LMS database:** follow the backup, inspection, and adoption procedure in [the migration guide](backend-dotnet/README.md#existing-prisma-database). Do not initialize or reset it as a fresh database.

## Test

```bash
bash backend-dotnet/run-tests.sh
cd frontend
npm ci
npm run build
```

Tests use disposable, uniquely named PostgreSQL databases. An external local test server can be selected using `LMS_TEST_ADMIN_CONNECTION`.

## Roll back to Express

```bash
LMS_BACKEND=node bash start_app.sh
```

This selects the old API on port 3000 and changes the development proxy. Retain the same database and JWT secret during the compatibility window; do not run Prisma migrations after transferring migration ownership to EF Core.

See [backend setup, API contract, and deployment](backend-dotnet/README.md) for details.
