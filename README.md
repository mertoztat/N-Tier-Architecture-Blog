# BlogAPI

[![CI](https://github.com/mertoztat/N-Tier-Architecture-Blog/actions/workflows/ci.yml/badge.svg)](https://github.com/mertoztat/N-Tier-Architecture-Blog/actions/workflows/ci.yml)

A blog REST API built with ASP.NET Core 8 in an N-tier architecture: articles with images, categories,
user management with roles, JWT authentication with refresh tokens, and a test suite.

**Stack:** .NET 8 · EF Core 8 (SQL Server) · ASP.NET Core Identity · JWT · FluentValidation · AutoMapper ·
Swagger · xUnit

## Solution layout

```
BlogAPI.sln
├── BlogAPI           Web API: controllers, middleware, rate limiting, Swagger, Program.cs
├── BlogAPI.Service   Business rules: services, validators (FluentValidation), mapping, image helper
├── BlogAPI.Data      EF Core: DbContext, entity mappings + seed data, migrations, repositories, unit of work
├── BlogAPI.Entity    Entities and DTOs
├── BlogAPI.Core      Shared building blocks: exceptions, constants, ICurrentUserService
└── BlogAPI.Tests     xUnit tests
```

Dependencies point inwards: `BlogAPI` → `BlogAPI.Service` → `BlogAPI.Data` → `BlogAPI.Entity` / `BlogAPI.Core`.
Controllers stay thin; every rule (ownership, uniqueness, roles) lives in a service, which reports failures
with exceptions (`NotFoundException`, `ForbiddenException`, `ConflictException`, `BadRequestException`) that a
global handler turns into `ProblemDetails` responses.

## Getting started

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- A SQL Server instance (for example the Docker image below)
- The EF Core CLI: `dotnet tool install --global dotnet-ef`

```bash
# SQL Server in Docker (use your own password)
docker run -d --name blog-sql -p 1500:1433 \
  -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=<YOUR_PASSWORD>' \
  mcr.microsoft.com/mssql/server:2022-latest
```

On Apple Silicon add `--platform linux/amd64` (runs under emulation; enable Rosetta in Docker Desktop).

### Configure

1. `BlogAPI/appsettings.json` is **not in git** (it contains the database password). Create it from the template:

   ```bash
   cp BlogAPI/appsettings.example.json BlogAPI/appsettings.json
   ```

   and put your password into `ConnectionStrings:DefaultConnection`.

2. The JWT signing key is **required** (at least 32 characters) and must never be committed. Keep it in
   user-secrets:

   ```bash
   dotnet user-secrets set "Jwt:Key" "<a-random-string-of-at-least-32-characters>" --project BlogAPI
   ```

   or in the environment variable `Jwt__Key`. The app refuses to start without it.

| Setting | Meaning | Default |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | SQL Server connection string | – |
| `Jwt:Key` | Signing key, min. 32 characters | – (required) |
| `Jwt:Issuer` / `Jwt:Audience` | Token issuer / audience | `BlogAPI` / `BlogAPI.Client` |
| `Jwt:AccessTokenMinutes` | Access token lifetime | 15 |
| `Jwt:RefreshTokenDays` | Refresh token lifetime | 7 |
| `Cors:AllowedOrigins` | Frontend origins (listed explicitly because the refresh cookie needs credentials) | `localhost:5173`, `localhost:3000` |
| `ForwardedHeaders:Enabled` | Trust `X-Forwarded-For` / `-Proto` from a reverse proxy so rate limits see the visitor's IP (see [Behind a proxy](#behind-a-reverse-proxy)) | `false` |

### Create the database

Migrations are **not** applied automatically at startup:

```bash
dotnet ef database update --project BlogAPI.Data --startup-project BlogAPI
```

This also inserts the seed data: the roles, two accounts, two categories, two articles.

### Run

```bash
dotnet run --project BlogAPI --launch-profile https
```

Swagger UI (Development only): <https://localhost:7253/swagger> (or <http://localhost:5225/swagger> with the `http` profile).

### Run with Docker

`docker compose` starts SQL Server, applies the migrations once, and then starts the API, with no .NET SDK or
local SQL Server needed:

```bash
cp .env.example .env      # then set MSSQL_SA_PASSWORD and JWT_KEY
docker compose up --build
```

Swagger: <http://localhost:5225/swagger>. The compose file uses `ASPNETCORE_ENVIRONMENT=Development` by default
(which is what enables Swagger); set it to `Production` in `.env` for anything public.

- Services: `db` (SQL Server 2022, data in the `sqldata` volume), `migrate` (one-shot `dotnet ef database update`,
  the API starts only after it succeeded) and `api`. Uploaded images are kept in the `article-images` volume.
- Configuration comes from environment variables (`ConnectionStrings__DefaultConnection`, `Jwt__Key`, ...), so
  no secret is baked into the image; `appsettings.json` is excluded by `.dockerignore`.
- The SQL Server port is not published. To connect a SQL client from the host, add `ports: ["1434:1433"]` to `db`.
- `docker compose down` keeps your data; add `-v` to delete the volumes too.
- Only the API image: `docker build -t blogapi .` (the migration job is `--target migrate`).

### Seed data

| Roles | `Superadmin`, `Admin`, `User` |
|---|---|
| Accounts | `superadmin@gmail.com` (Superadmin), `admin@gmail.com` (Admin) |

The seed only contains password **hashes**, so the passwords are not in this repository. If you do not know
them, register a normal account through the API, or replace the `PasswordHash` values in
`BlogAPI.Data/Mappings/UserMap.cs` with hashes you generated (ASP.NET Core Identity `PasswordHasher`) and
create a new migration.

## Authentication

1. `POST /api/auth/register` creates a user with the `User` role (it can never grant an admin role).
2. `POST /api/auth/login` returns the **access token** in the body and sets the **refresh token** as an
   `HttpOnly`, `Secure`, `SameSite=Strict` cookie scoped to `/api/auth`.
3. Send the access token as `Authorization: Bearer <token>`. In Swagger, press **Authorize** and paste the
   token without the `Bearer ` prefix.
4. `POST /api/auth/refresh` rotates the refresh token. Presenting an already-used token revokes all of that
   user's sessions. `POST /api/auth/logout` revokes the current one.

Five wrong passwords lock an account for 5 minutes.

## API overview

| Endpoint | Access | Notes |
|---|---|---|
| `POST /api/auth/register`, `login`, `refresh`, `logout` | public | register and login are rate limited |
| `GET /api/auth/me` | logged in | identity from the token |
| `GET /api/articles` | public | paged; `page`, `pageSize` (max 50), `categoryId`, `search` (title); newest first |
| `GET /api/articles/{id}` | public | counts a view; rate limited |
| `POST /api/articles` | logged in | `multipart/form-data`, optional `Photo` |
| `PUT /api/articles/{id}` | author, Admin, Superadmin | `multipart/form-data`; a new `Photo` replaces the old one |
| `DELETE /api/articles/{id}` | author, Admin, Superadmin | soft delete |
| `GET /api/categories` | logged in | |
| `POST` / `PUT` / `DELETE /api/categories[/{id}]` | Admin, Superadmin | cannot delete a category that still has articles |
| `GET /api/users` | Admin, Superadmin | paged; `page`, `pageSize`, `search` (name or e-mail); includes roles |
| `POST /api/users` | Admin, Superadmin | with roles; Admin can only create plain `User` accounts |
| `DELETE /api/users/{id}` | Admin, Superadmin | not yourself, Admin cannot delete admins, not users who own articles |
| `GET /api/profile` | logged in | own profile, roles and photo |
| `PUT /api/profile/password` | logged in | revokes all refresh tokens |
| `PUT` / `DELETE /api/profile/photo` | logged in | name and e-mail are not editable by the user |

List endpoints answer with `{ items, page, pageSize, totalCount, totalPages }`.

### Rules worth knowing

- **Images:** `.jpg`, `.jpeg`, `.png`, `.webp`, up to 5 MB. The content is checked against its file signature,
  not just the extension or `Content-Type`. Files are stored in `BlogAPI/wwwroot/images/{article-images|users-images}/`
  with a unique name and served at `/images/{imageFileName}`.
- **Duplicates:** an author cannot have two articles with the same title (`409`); category names are unique.
- **Rate limits** (fixed window, per client IP unless noted): login 10/min, register 5 per 10 min,
  article creation 5/min per user, article detail 5 per 5 min per article. Exceeding a limit returns `429`
  with a `Retry-After` header.
- **Errors** are `ProblemDetails` JSON with Turkish messages; validation errors list the fields in `errors`.

### Behind a reverse proxy

The rate limits count per client IP. Behind a reverse proxy or load balancer every request seems to come from the
proxy, so all visitors would share one limit. Set `ForwardedHeaders:Enabled=true` (environment variable
`ForwardedHeaders__Enabled=true`) to use the address in `X-Forwarded-For` instead.

It is **off by default on purpose**: that header is sent by the client, so enabling it while the API is reachable
directly lets anyone fake their IP and dodge the limits. Turn it on only when every request goes through your
own proxy. Only the entry added by the nearest proxy is trusted (`ForwardedHeaders:ForwardLimit`, default 1).

## Tests

```bash
dotnet test
```

The service tests run the real services against an in-memory **SQLite** database (so foreign keys, Identity
and the seed roles behave like in production); only the current user and the image files on disk are faked.
Validators, the image helper (it writes real files into a throw-away folder) and the rate limiting
(an in-memory test server) are covered too.

SQLite and SQL Server differ in details such as case sensitivity of `LIKE`/`Contains`, which is why the tests
do not assert case-insensitive search.

## Continuous integration

`.github/workflows/ci.yml` runs on every push to `main` and on every pull request: restore, build (Release),
run all tests, and build the Docker images (nothing is pushed). The tests need no database server or secrets.

## Known limitations

- Rate limit counters live in memory: they reset on restart and are not shared between servers.
- Uploaded images are stored on the local disk; a deployment needs a persistent volume or object storage.
- No password reset and no e-mail confirmation; a user's e-mail cannot be changed.
