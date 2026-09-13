# C# LMS backend

ASP.NET Core on .NET 10 replaces the Express runtime while keeping the React HTTP contract. The Node backend remains available for rollback and its original migration SQL is used by the adoption tests.

## Setup

Install .NET 10 SDK, Node.js 22.12+ for React, and PostgreSQL 15+ or Docker Compose. `global.json` selects a supported .NET 10 SDK feature band. `DOTNET_BIN` can point the shell scripts to a nonstandard SDK executable.

From the repository root:

```bash
cp backend-dotnet/.env.example backend-dotnet/.env
# Edit the connection and generate a random JWT_SECRET of at least 32 UTF-8 bytes.
docker compose -f backend-dotnet/compose.yaml up -d --wait db
bash backend-dotnet/run.sh --migrate
bash start_app.sh
```

The Docker development database is on localhost:5435; tests use a separate service on 5436. The API defaults to localhost:5050. Compose binds database ports only to loopback. The sample passwords are for these local databases only.

`run.sh` loads `backend-dotnet/.env`. Direct `dotnet run` and a published executable read environment variables, not dotenv files. Configuration:

| Setting | Meaning |
|---|---|
| `DATABASE_URL` | PostgreSQL URI; supports `schema=public` and `sslmode` query options |
| `ConnectionStrings__Lms` | Native Npgsql connection string; takes precedence over `DATABASE_URL` |
| `JWT_SECRET` | Existing HS256 secret, at least 32 UTF-8 bytes |
| `JWT_EXPIRES_IN` | Duration such as `1d`, `12h`, or `30m`; bare numbers represent milliseconds, as in Node's string setting |
| `CORS_ORIGIN` | Comma-separated exact frontend origins; required in production |
| `ASPNETCORE_ENVIRONMENT` | `Development` locally; `Production` when deployed |
| `ASPNETCORE_URLS` | Local API binding; default supplied by run.sh is `http://localhost:5050` |
| `RATE_LIMIT_LOGIN_MAX` | Login attempts per remote IP in a 15-minute window; default 5 |
| `RATE_LIMIT_REGISTER_MAX` | Registrations per remote IP in a one-hour window; default 10 |
| `TRUSTED_PROXIES` | Optional comma-separated proxy IP addresses allowed to supply forwarded client IP and scheme; one forwarding hop |

Keep secrets out of source control. Production deployments should inject settings through their secret/configuration service.

## Existing Prisma database

1. Back up the existing database with `pg_dump` and verify a restore into a **separate database**. Record row counts for all five LMS tables. Use a secure PostgreSQL service file or password file instead of putting database passwords in shell history.
2. Point `backend-dotnet/.env` at that restored copy. Preserve the existing `JWT_SECRET` to retain valid sessions. Existing bcrypt hashes work without password resets. If the old secret is shorter than 32 bytes, plan a secret rotation and user re-login before switching.
3. Inspect the actual database against the migrations. The last SQL migration sets `Submission.student_id` to `ON DELETE RESTRICT`, whereas `backend/prisma/schema.prisma` currently says `Cascade`. This implementation preserves the **final SQL migration behavior**. If the actual database differs, adoption rejects it and reports the mismatch; reconcile that drift deliberately before proceeding.
4. Run the explicit adoption command:

   ```bash
   bash backend-dotnet/run.sh --baseline
   bash backend-dotnet/run.sh --migrate
   ```

   Baseline validates columns, nullability, PostgreSQL enums, primary/foreign keys, required indexes, and ID sequences. It locks the LMS tables during validation and records only the initial EF migration in `__EFMigrationsHistory`. It does not recreate tables or modify LMS rows. It leaves `_prisma_migrations` intact. Review any additional database triggers, policies, defaults, or custom extensions separately.

5. Exercise React against the restored database. Compare row counts, log in with an existing account, and verify teacher/student access, enrollment, assignment deadlines, and submissions.
6. Schedule cutover, pause writes, take a current backup, and adopt the target database with the same commands. Switch API traffic to .NET, run the smoke checks, and resume writes. From this point, **EF Core owns schema changes**. Do not run `prisma migrate`, `prisma db push`, or both migration systems on this database.

`--migrate` initializes an empty database or applies pending EF migrations. It refuses an existing LMS schema that has not been adopted. Normal API startup never migrates. Run schema commands with a migration account; serve requests with a separately restricted application account where supported.

## API compatibility

The backend exposes paths without `/api`. Vite forwards `/api/courses` to `/courses` and defaults to port 5050. The existing Axios client and Redux code continue to work.

| Method | Path | Access |
|---|---|---|
| POST | `/auth/register`, `/auth/login` | Public, rate limited |
| GET | `/courses`, `/courses/:id` | Public |
| POST | `/courses` | Teacher |
| GET | `/courses/enrolled` | Student |
| POST | `/courses/:id/enroll` | Student |
| GET | `/courses/:id/assignments` | Owning teacher or enrolled student |
| POST | `/courses/:id/assignments` | Owning teacher |
| POST | `/assignments/:id/submit` | Enrolled student before deadline |
| GET | `/assignments/:id/submissions` | Owning teacher |
| GET | `/`, `/health`, `/ready` | Public |

- Authentication returns `{ message, token, user: { id, name, email, role } }`. JWTs use HS256 and numeric `id` plus `role` claims. Missing tokens return 401; invalid/expired tokens retain the old 403 behavior.
- Entity fields retain names such as `teacher_id`, `course_id`, `due_date`, `submitted_at`, and `updated_at`. Password hashes never appear in API responses.
- Errors use `{ error: { message, code, requestId } }`. Validation messages may differ from Joi, but the 400 status and `VALIDATION_ERROR` code remain. Rate-limit responses retain the old `{ error: "TOO_MANY_REQUESTS", message }` structure and include `Retry-After`.
- Course lists remain arrays. `page` defaults to 1; `limit` defaults to 20 and is capped at 100. Invalid/negative pagination falls back safely; results have stable ID ordering.
- Public teacher information includes only their name; enrolled-course responses also include the teacher's email.
- Student assignment responses include only that student's submissions; teacher assignment responses omit the submissions field. Teacher submission lists include student ID, name, and email.
- Duplicate enrollments/submissions return 409 even for concurrent requests. Enrollment in a missing course now returns a deliberate 404 rather than an unhandled database error.
- Unknown JSON properties and missing/invalid required fields are rejected. IDs must be positive 32-bit integers. Kestrel enforces a 10 KiB request body limit. The React client uses JSON; legacy form-urlencoded request parsing is not supported.
- Existing `timestamp(3) without time zone` columns are interpreted as UTC clock values, matching Prisma. Explicit EF conversions preserve their storage type and emit UTC JSON timestamps. `updated_at` is maintained by the context on user/course writes.
- Authorization is enforced by the backend. No new grading, deletion, password-reset, or admin features are introduced.

## Testing

```bash
bash backend-dotnet/run-tests.sh
```

Without `LMS_TEST_ADMIN_CONNECTION`, this starts the Docker test service. Alternatively supply a native Npgsql connection string for an isolated local PostgreSQL server whose account can create databases:

```bash
export LMS_TEST_ADMIN_CONNECTION='Host=127.0.0.1;Port=5436;Database=postgres;Username=lms_test;Password=lms_test_password'
bash backend-dotnet/run-tests.sh
```

Fixtures create uniquely named `lms_test_*` databases and drop them on disposal. Never point tests at a production server. Tests cover API workflows, legacy Node bcrypt/JWT compatibility, authorization, concurrent duplicates, input validation, UTC date round trips, database constraints, health/readiness, rate limiting, CORS, and adoption of the actual historical Prisma SQL. Schema drift is rejected without recording a baseline. Existing Jest tests remain in the legacy backend as reference; the active CI runs .NET integration tests and the React build.

For future schema changes:

```bash
cd backend-dotnet
dotnet tool restore
dotnet ef migrations add DescribeChange --project Lms.Api
# Review the generated SQL before applying to any shared database.
dotnet ef migrations script --idempotent --project Lms.Api
```

The initial migration explicitly preserves Prisma's PostgreSQL enum ordering and `ON UPDATE CASCADE` foreign keys. EF does not model update cascades; retain that behavior when reviewing future foreign-key migrations.

## Deployment and rollback

Build the backend with `dotnet publish backend-dotnet/Lms.Api -c Release -o publish` and React with `npm ci && npm run build` inside `frontend`. Inject environment settings into the API process. Use HTTPS and a reverse proxy that forwards `/api/*` to the API after stripping `/api`. Serve React with SPA fallback to `index.html`. Alternatively set `VITE_API_URL` to the public API origin at frontend build time and allow the frontend origin through CORS.

The API does not blindly trust forwarded client IPs. Set `TRUSTED_PROXIES` to the actual proxy IP addresses before deploying behind a reverse proxy; otherwise login rate limits apply to the proxy's IP. In-memory rate limits are per process, as in Express; multiple API instances require a shared limiter. Logs exclude bodies, query strings, authorization headers, and database parameter values.

During the initial compatibility window, switch back locally with:

```bash
LMS_BACKEND=node bash start_app.sh
```

For production rollback, route traffic back to the old API and retain the same database and JWT secret. The baseline adds only EF history, so it does not prevent the old backend from reading/writing its tables. Do not run EF's initial Down migration to roll back traffic: it drops LMS tables. If later schema changes are introduced, review their backward compatibility before using the old backend.
