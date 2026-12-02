# Ratispar API

Backend for the Ratispar dating app: ASP.NET Core (.NET 10), SQL Server, EF Core, SignalR. It's hosted on Windows Server / IIS, and **no Docker** is used.

## Features

- **Accounts**:
  - email/password, Google and Apple sign-in
  - JWT with rotating refresh tokens, per-device sessions
  - email verification, password reset
  - TOTP MFA (required for staff)
  - consents, terms re-acceptance
- **Profiles**: photos, video and voice intro, interests, languages, prompts, settings, incognito mode, coarse location
- **Discovery**: preference filters, scoring (shared interests, distance, goals, activity, completeness), boosts, privacy-safe distance
- **Likes and matches**: like, pass, super-like, rewind; mutual-like matching that's safe under concurrency; unmatch
- **Chat** (REST + SignalR `/hubs/chat`):
  - text, media, GIF, voice messages
  - replies, edits, deletes, reactions
  - typing, presence, delivery and read receipts
  - idempotent sends
- **Media**: signature-checked uploads (single or chunked), SkiaSharp image processing, FFmpeg video and audio transcoding, signed URLs, quotas, optional ClamAV
- **Calls**: WebRTC signaling over SignalR, STUN/TURN with time-limited credentials
- **Notifications**: in-app plus FCM push, per-type preferences, retries
- **Safety**:
  - blocks, reports, appeals
  - selfie/ID verification, phone verification (Twilio)
  - under-age safeguards
- **Billing**: plans and entitlements stored in the DB, daily quotas, Stripe Checkout, App Store and Google Play verification and server notifications, boosts
- **Admin API**: users, reports, media, verifications, appeals, plans, catalog, feature flags, announcements, stats, audit log
- **Privacy**: data export (ZIP), account deletion with a grace period, retention jobs
- **Operations**:
  - Hangfire recurring jobs, transactional outbox
  - health checks, Serilog JSON logs, correlation IDs
  - rate limiting, security headers

## Solution layout

```
ratisparapi.csproj            API host: Program.cs, Controllers/, Hubs/, Web/
src/ratisparapi.Core          Entities, enums, constants, exceptions (no dependencies)
src/ratisparapi.Application   Use-case services, DTOs, validators, abstractions, options
src/ratisparapi.Infrastructure EF Core (SQL Server), Identity, storage, FFmpeg, FCM, SMS, payments, jobs
tests/ratisparapi.Tests       xUnit unit tests + SQL Server integration tests
docs/                         SignalR, IIS deployment, migrations, security & privacy, engineering report
postman/                      Postman collection + local environment
```

## Prerequisites

- .NET 10 SDK
- For local development: SQL Server access configured in `appsettings.Development.json`. Integration tests use **SQLite** in isolated temporary files.
- For production: SQL Server 2019+
- FFmpeg and FFprobe (needed for video and voice. On macOS: `brew install ffmpeg`, then set `FFmpeg__FfmpegPath=/opt/homebrew/bin/ffmpeg` and `FFmpeg__FfprobePath=/opt/homebrew/bin/ffprobe`)

## Run locally (SQL Server)

`appsettings.Development.json` sets `Database:Provider=SqlServer`, enables migrations, and supplies the development SQL Server connection string. Keep that file local and never commit its credentials.

```bash
# 1. JWT signing key (never commit it)
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"

# 2. Build and run. Pending SQL Server migrations and seed data are applied on startup.
./build.sh
dotnet run
```

For a deliberate migration-only run, use `dotnet run -- --migrate`.

The SQLite mode is for automated testing and optional offline development only:
- No EF migrations. They're generated for SQL Server.
- No Hangfire. It needs SQL Server storage and must be disabled, so the scheduled retention, expiry and cleanup jobs don't run. Media housekeeping and the outbox still run in-process.
- Distances are computed with a haversine function instead of SQL Server `geography`. The results are the same to within about 0.5%.
- All writes are serialised: SQLite allows one writer at a time.

### Run against SQL Server (as in production)

```bash
export Database__Provider=SqlServer
export BackgroundJobs__Hangfire__Enabled=true
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=...;Database=Ratispar;User Id=...;Password=...;TrustServerCertificate=True"
./build.sh migration InitialCreate        # first time only (the migration is then committed)
dotnet run -- --migrate                   # applies migrations, spatial indexes, seed data
dotnet run
```

In Development, Swagger UI is at `/swagger` and OpenAPI JSON at `/openapi/v1.json`. Health checks: `/api/v1/health/live`, `/api/v1/health/ready`.

To create the first admin, set `Bootstrap__SuperAdminEmail` and `Bootstrap__SuperAdminPassword` for one start, then remove them.

## build.sh

| Command | What it does |
|---|---|
| `./build.sh` | restore + build (errors → `build-errors.txt`) |
| `./build.sh test` | runs unit and integration tests. Integration tests host the API in memory against a throwaway SQLite file |
| `./build.sh migration <Name>` | adds an EF Core migration |
| `./build.sh sql` | idempotent migration script → `deploy/sql/migrations.sql` |
| `./build.sh publish` | Release publish → `./publish` for IIS |

## Configuration

`appsettings.json` contains all settings with safe defaults and **no secrets**. Each external provider (SMTP, FCM, Twilio, Stripe, Apple, Google, S3/Azure, Redis, ClamAV, TURN) is off until configured. When off, the API returns an honest "not configured" error and never fakes success. See `docs/DEPLOYMENT-IIS.md` for the full variable list.

## Documentation

- [Real-time / SignalR](docs/SIGNALR.md)
- [IIS deployment](docs/DEPLOYMENT-IIS.md)
- [Database migrations](docs/DATABASE-MIGRATIONS.md)
- [Security & privacy](docs/SECURITY-PRIVACY.md)
- [Engineering report](docs/ENGINEERING-REPORT.md)
