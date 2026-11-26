# Security and privacy

This describes what the backend implements. It is **not** a legal opinion. Have counsel review your privacy policy, DPIA and age-assurance approach before launch, because dating apps process special-category data (sexual orientation, and often health or religion) under GDPR Art. 9.

## Authentication and sessions

- **Passwords**: ASP.NET Core Identity hashing (PBKDF2-HMAC-SHA512, 100k+ iterations, per-user salt). Minimum length 8 with complexity rules. Account lockout after 5 failures for 15 min. Login errors don't reveal whether an account exists.
- **Access tokens**: JWT HS256, 15 min, with claims `sub`, `sid` (session), `role` and `amr`. Every request validates that the session is still active, so revocation takes effect immediately rather than at expiry.
- **Refresh tokens**: 256-bit random values, stored **only as SHA-256 hashes**, rotated on every use. Reusing a rotated token (outside a 10 s race grace) revokes the whole session as a theft signal. Sessions also have a 90-day absolute lifetime.
- Logout revokes the session. Password change or reset, bans and account deletion revoke all sessions.
- **MFA**: TOTP (authenticator apps). Staff roles (Moderator, Admin, SuperAdmin) must sign in with MFA to use admin endpoints when `Authentication:RequireStaffMfa=true` (the default).
- **Social sign-in**: Google and Apple ID tokens are verified against the providers' published keys, with audience, issuer, expiry and nonce (Apple) checked. They're accepted only for configured client IDs.
- **Email verification** is required before using the app when `RequireConfirmedEmail=true`.

## Authorization

- Role policies: `Staff` (moderation), `Admin` (system and catalog), `SuperAdmin` (role management). The default policy requires authentication. Anonymous endpoints are explicitly marked.
- Resource checks are in the services, not just the controllers: conversation participation, media ownership, block relationships, and report or appeal ownership. Requests for someone else's resource return 404 or 403 without leaking whether it exists.
- `AccountGuard` blocks suspended and banned accounts, outdated terms acceptance (`TERMS_ACCEPTANCE_REQUIRED`), missing consents and under-age flags.
- Every admin action and security-relevant user action is written to `AuditLogs` (actor, action, target, details).

## Abuse protection

- Rate limiting (per user, or per IP when anonymous): global, auth, messages, likes, uploads and reports, all configurable under `RateLimiting`. SignalR has its own per-user limits.
- Daily like and super-like quotas enforced atomically in the DB (free plan).
- Users who block someone vanish from each other's discovery, likes, matches and chat. Blocking closes the conversation.
- Reports are de-duplicated. Repeated under-age reports auto-restrict the account pending review.

## Input and transport

- FluentValidation on every DTO, with central error format `{ code, message, status, errors?, correlationId }`. Stack traces are never returned outside Development.
- Request body limit is 2 MB by default (uploads use dedicated endpoints up to 110 MB).
- Security headers: HSTS (outside Development), `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Permissions-Policy`, COOP, `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'` (except Swagger), and no server banner (IIS `removeServerHeader`).
- CORS: only `Cors:AllowedOrigins`. Nothing is allowed by default.
- SQL: EF Core parameterized queries only. Raw SQL is limited to constant, parameterized statements.

## Media

- **Type detection by file signature** (magic bytes). The declared content type and file extension are not trusted. Mismatches return 415.
- Size, dimension, megapixel and duration limits are enforced before and during processing. Per-user storage quota.
- Images are decoded and **re-encoded** (SkiaSharp), which strips EXIF data including GPS. Videos and audio are transcoded with FFmpeg using `-map_metadata -1`. FFmpeg runs with an argument list (no shell), a timeout and a concurrency cap. Only the processed outputs are served. Originals are deleted after processing.
- Storage keys are server-generated. User file names are never used in paths, and path traversal is rejected.
- Files are served only through **short-lived HMAC-signed URLs** (15 min) after an authorization check, never as public static files.
- Optional ClamAV scan (`Moderation:ClamAvEndpoint`). With `RequireMalwareScan=true`, uploads fail closed if the scanner is unavailable.
- Profile media can require moderator approval before it is shown (`ProfileMediaRequiresReview`).

## Location privacy

- The precise point is stored only for distance calculation and is **never returned** by any endpoint.
- Other users see a distance computed from a coarse public point (a grid of about 1 km plus a fixed per-user offset), rounded to whole kilometres with a minimum of "1 km". This resists trilateration.
- Users can hide their distance (`showDistance=false`). Location processing requires an explicit consent.
- Logs never contain coordinates.

## Logging

- Serilog structured logs with correlation IDs. **Never logged**: passwords, tokens, refresh tokens, verification codes, message content, precise coordinates, payment details. IP addresses and user agents **are stored in full** in sessions, login history, consents and reports (needed for security and consent proof). They're personal data, covered by the retention settings. Mention them in your privacy policy.
- Login history and audit logs are pruned by the `data-retention` job (180 and 730 days by default).

## Messaging

- Chat messages are protected **in transit** (TLS) and stored in SQL Server (encrypted at rest if you enable TDE or disk encryption). They are **not end-to-end encrypted**. Don't claim E2EE in app-store listings or marketing.
- WebRTC call media is peer-to-peer with DTLS-SRTP. The server only relays signaling.

## Payments

- No card data touches the server. Stripe Checkout handles card entry.
- Webhooks are accepted only with valid signatures:
  - Stripe: HMAC with timestamp tolerance.
  - Apple: JWS with the x5c chain verified to Apple Root CA G3.
  - Google: Pub/Sub OIDC token with audience and service-account checks.
- Every event is recorded once (`PaymentWebhookEvents`, unique on provider plus event ID), so duplicates are ignored.
- Purchase verification always calls the provider's server API. Client-supplied receipts are never trusted alone. When a provider isn't configured, the API returns `PROVIDER_NOT_CONFIGURED` and never pretends success.

## GDPR features

| Right / duty | Implementation |
|---|---|
| Consent (Art. 6, 7, 9) | Separate consents for sensitive-data processing, location and marketing, recorded with version, time and source (`UserConsents`). Withdrawing consent is as easy as giving it (`PUT /users/me/consents`). |
| Transparency | Terms and privacy versions are tracked. A new version forces re-acceptance. |
| Access / portability (Art. 15, 20) | `POST /users/me/export` builds a ZIP (JSON profile, preferences, matches, own messages, consents, payments, plus own media). Limited to 1 per 24 h, downloadable for 7 days. |
| Erasure (Art. 17) | `DELETE /users/me` deactivates immediately and schedules deletion after a 30-day grace period (cancel by signing in and calling `POST /users/me/reactivate`; other sessions are revoked when deletion is requested). The `account-deletion` job then deletes profile, media, messages, locations, devices and sessions, and **anonymises** the user row. |
| Retention | `data-retention` job using the `DataRetention` settings. Payment records are kept 10 years for tax law. Moderation decisions and report evidence are kept for the configured period, for safety and legal claims. |
| Restriction / objection | Incognito mode, hiding age, distance and online status, and the marketing opt-out. |

### Caveats you must handle outside the code

- **Lawful basis and DPIA**: document it. Art. 9 data needs explicit consent, which the API records, but your UX must request it properly.
- **Age assurance**: the API enforces a self-declared 18+ age, under-age reports and optional ID verification. Some jurisdictions (e.g. UK Online Safety Act) may require stronger age assurance.
- **Backups** still contain deleted users until they rotate out. State this in your privacy policy.
- **Processors**: Firebase, Twilio, Stripe, Apple, Google, the SMTP provider and any cloud storage need DPAs and transfer mechanisms (SCCs).
- **Breach response**: no automated breach notification. Have a runbook (72-hour notification to the authority).
- **Erasure from third parties** (e.g. Stripe customer data) isn't automated.
