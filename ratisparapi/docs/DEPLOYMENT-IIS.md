# Deploying to Windows Server / IIS (no Docker)

Target: Windows Server 2019/2022/2025, IIS 10, .NET 10, SQL Server 2019+.

## 1. Server prerequisites

1. **IIS roles** (Server Manager → Add Roles → Web Server):
   - Web Server → Common HTTP Features (Static Content, Default Document)
   - Application Development → **WebSocket Protocol** (required for SignalR)
   - Security → Request Filtering
   - Management Tools → IIS Management Console
2. **ASP.NET Core 10 Hosting Bundle** from https://dotnet.microsoft.com/download/dotnet/10.0. Install it *after* IIS, then run `net stop was /y && net start w3svc`.
3. **FFmpeg** (static build, e.g. gyan.dev "release essentials") extracted to `C:\ffmpeg\bin` so that `C:\ffmpeg\bin\ffmpeg.exe` and `ffprobe.exe` exist. Test with `C:\ffmpeg\bin\ffmpeg.exe -version`. Paths are configurable (`FFmpeg__FfmpegPath`, `FFmpeg__FfprobePath`).
4. **SQL Server** reachable from the web server. Create a login and database user for the app (below).
5. A TLS certificate for the API host name.

## 2. Database

```sql
CREATE DATABASE Ratispar;
CREATE LOGIN ratispar_app WITH PASSWORD = '<generate a strong password>';
USE Ratispar;
CREATE USER ratispar_app FOR LOGIN ratispar_app;
ALTER ROLE db_datareader ADD MEMBER ratispar_app;
ALTER ROLE db_datawriter ADD MEMBER ratispar_app;
GRANT EXECUTE TO ratispar_app;               -- sp_getapplock
-- Hangfire creates/updates its own schema on startup and needs DDL on schema HangFire:
CREATE SCHEMA HangFire AUTHORIZATION ratispar_app;
```

Apply the schema migrations with a **separate, privileged** login (db_owner), either from the idempotent script or with the app's migrate mode. Details are in DATABASE-MIGRATIONS.md.

```powershell
sqlcmd -S <server> -d Ratispar -E -i deploy\sql\migrations.sql
```

## 3. Publish

On the build machine (Mac or Windows):

```bash
./build.sh publish      # → ./publish (framework-dependent, Release, win-x64 compatible)
```

Copy the `publish` folder to the server, e.g. `D:\sites\ratispar-api`. Don't copy `appsettings.Development.json` (publish excludes it).

## 4. IIS site and app pool

1. Create an app pool `RatisparApi`:
   - .NET CLR version: **No Managed Code**
   - Managed pipeline: Integrated
   - Start mode: **AlwaysRunning**
   - Idle Time-out: **0** (Hangfire, the outbox and the media worker run in-process)
   - Regular recycling interval: 0 (use a scheduled off-peak recycle instead, if needed)
   - Identity: `ApplicationPoolIdentity`
2. Create the site pointing at `D:\sites\ratispar-api`, bind HTTPS 443 with the certificate, set **Preload Enabled = True**, and redirect HTTP to HTTPS.
3. The included `web.config` already sets in-process hosting, `maxAllowedContentLength` = 120 MB for media uploads, and enables WebSockets. Leave `stdoutLogEnabled="false"`; Serilog writes the logs.
4. **Folder permissions** for `IIS AppPool\RatisparApi`:
   - Modify: `D:\sites\ratispar-api\Storage`, `D:\sites\ratispar-api\Logs` (or the paths you configure)
   - Read & execute: the site folder and `C:\ffmpeg\bin`
   - Better: point `FileStorage__RootPath` at a separate data volume such as `E:\ratispar-storage`, outside the site folder, so redeploys never touch media.

## 5. Configuration and secrets

**Never** put secrets in `appsettings.json` or source control. Set them as environment variables scoped to the app pool. Double underscore means section nesting.

```powershell
$pool = "RatisparApi"
function Set-PoolEnv($name, $value) {
  & "$env:windir\system32\inetsrv\appcmd.exe" set config -section:system.applicationHost/applicationPools `
    "/+`"[name='$pool'].environmentVariables.[name='$name',value='$value']`"" /commit:apphost
}
Set-PoolEnv "ASPNETCORE_ENVIRONMENT" "Production"
Set-PoolEnv "ConnectionStrings__DefaultConnection" "Server=sql01;Database=Ratispar;User Id=ratispar_app;Password=...;Encrypt=True;TrustServerCertificate=False"
Set-PoolEnv "Jwt__SigningKey" "<64+ random bytes, base64>"
Set-PoolEnv "Jwt__Issuer" "https://api.yourdomain.com"
```

To generate a signing key: `[Convert]::ToBase64String((1..64 | % { Get-Random -Max 256 }) -as [byte[]])`. Better still, use `RandomNumberGenerator` or a password manager.

Required in production:

| Variable | Purpose |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server. Keep `Database__Provider` at its default `SqlServer`. The `Sqlite` provider is for local development and tests only. |
| `Jwt__SigningKey` (≥ 32 bytes) | Token signing. The app refuses to start without it. |
| `Jwt__Issuer`, `Jwt__Audience` | Token validation |
| `Cors__AllowedOrigins__0` … | Web front-end origins (mobile apps don't need CORS) |
| `Authentication__Links__EmailConfirmationUrl`, `…__PasswordResetUrl` | Links in emails |

Optional integrations (each stays disabled, and reports "not configured" honestly, until set):

| Feature | Variables |
|---|---|
| Email (SMTP) | `Email__Enabled=true`, `Email__Host`, `Email__Port`, `Email__Username`, `Email__Password`, `Email__FromAddress` |
| Push (FCM) | `Firebase__Enabled=true`, `Firebase__ProjectId`, `Firebase__ServiceAccountJsonPath` (file readable only by the pool identity) |
| SMS (Twilio) | `Sms__Provider=Twilio`, `Sms__AccountSid`, `Sms__AuthToken`, `Sms__FromNumber` |
| Google / Apple sign-in | `Authentication__Google__Enabled`, `Authentication__Google__ClientIds__0`; `Authentication__Apple__Enabled`, `Authentication__Apple__ClientIds__0` |
| Stripe | `PaymentProviders__Stripe__Enabled`, `…__SecretKey`, `…__WebhookSecret` |
| App Store | `PaymentProviders__Apple__Enabled`, `…__BundleId`, `…__IssuerId`, `…__KeyId`, `…__PrivateKeyPath` (.p8), `…__RootCertificatePath` (AppleRootCA-G3.cer from apple.com/certificateauthority) |
| Google Play | `PaymentProviders__Google__Enabled`, `…__PackageName`, `…__ServiceAccountJsonPath`, `…__PubSubAudience`, `…__PubSubServiceAccountEmail` |
| TURN | `WebRTC__TurnUrls__0=turn:turn.yourdomain.com:3478`, `WebRTC__TurnSharedSecret` |
| Redis (multi-server) | `Redis__Enabled=true`, `Redis__ConnectionString` |
| Object storage | `FileStorage__Provider=S3` (+ `FileStorage__S3__*`) or `AzureBlob` (+ `FileStorage__AzureBlob__*`) |
| Malware scan | `Moderation__ClamAvEndpoint=tcp://127.0.0.1:3310`, `Moderation__RequireMalwareScan=true` |
| First admin | `Bootstrap__SuperAdminEmail`, `Bootstrap__SuperAdminPassword`. Set them for the first start, sign in, enable MFA, then **remove both variables**. |

Store the key files (FCM JSON, Apple .p8, Play JSON) outside the site folder, e.g. `D:\secrets\ratispar\`, with an ACL granting read only to `IIS AppPool\RatisparApi` and administrators.

`appsettings.Production.example.json` shows the non-secret production settings to copy as `appsettings.Production.json`.

## 6. Deploy steps (each release)

1. Back up the database (below).
2. Apply migrations: `sqlcmd ... -i migrations.sql`, or `dotnet ratisparapi.dll --migrate` run as an admin with a privileged connection string in the environment.
3. Drop `app_offline.htm` into the site folder (this stops the app gracefully).
4. Copy the new publish output over the old one, **excluding** `Storage\`, `Logs\` and `appsettings.Production.json`.
5. Delete `app_offline.htm`.
6. Check `https://api.yourdomain.com/api/v1/health/ready` returns `Healthy`.

## 7. Health checks and monitoring

- `GET /api/v1/health/live`: process is up (no dependencies checked).
- `GET /api/v1/health/ready`: SQL Server, storage writable with free space, and FFmpeg present. Point the load balancer and monitoring here.
- Logs: `Logs\ratisparapi-YYYYMMDD.log` (compact JSON, daily, 30 files, 100 MB roll). Ship them to Seq, Elastic or Azure Monitor if you have one. Logs contain correlation IDs (`X-Correlation-Id`) but never passwords, tokens, message text or precise coordinates.
- Hangfire dashboard is off by default. If enabled (`BackgroundJobs__Hangfire__DashboardEnabled=true`), it's reachable only from localhost on the server.

## 8. Backups and disaster recovery

- **SQL Server**: full backup nightly, differential every 4–6 h, transaction log every 15 min (FULL recovery model). Copy backups off the server. Test a restore monthly.
- **Media** (`FileStorage:RootPath` for local storage): nightly incremental copy (robocopy /MIR to a backup share, or Windows Server Backup). Media and DB backups should be taken close together. Orphaned files are harmless, and the cleanup job removes them.
- **Secrets**: keep the env-var values and key files in your password manager or vault, so a fresh server can be rebuilt.
- **Recovery**: build the new server (steps 1–5), restore the DB, restore media, deploy the same release, then run the health check.

## 9. Rollback

- App only: redeploy the previous publish folder (keep the last 2–3 releases zipped).
- Schema: migrations are additive wherever possible. To revert one, generate a down script (`dotnet ef migrations script <Current> <Previous>`, see DATABASE-MIGRATIONS.md) and **test it on a restored copy first**. If in doubt, restore the pre-deploy backup.

## 10. Optional components (all without Docker)

- **coturn** (TURN for calls): install on a Linux VM or the Windows build (`coturn` via WSL isn't recommended for production). Set `use-auth-secret` and `static-auth-secret=<same as WebRTC:TurnSharedSecret>`, plus TLS on 5349.
- **Redis**: Memurai, Redis on a Linux VM, or Azure Cache for Redis. Needed only for more than one web server.
- **ClamAV**: ClamAV for Windows (`clamd` on port 3310). Then set `Moderation__ClamAvEndpoint`.

## 11. Hardening checklist

- HTTPS only, HSTS (the app sends it outside Development), TLS 1.2+.
- `Swagger__Enabled=false` in production (the default).
- Firewall: SQL Server is not reachable from the internet. Only 443 is open on the web server.
- `PUT`, `PATCH` and `DELETE` must reach the app. The provided `web.config` removes the WebDAV module and handler, which would otherwise block them.
- Run `--migrate` with a privileged account; the app pool login has only data rights.
- Review `RateLimiting` values for your traffic.
