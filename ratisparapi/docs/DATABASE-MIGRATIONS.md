# Database migrations (EF Core, SQL Server)

- DbContext: `AppDbContext` in `src/ratisparapi.Infrastructure/Persistence`
- Migrations folder: `src/ratisparapi.Infrastructure/Persistence/Migrations`
- Design-time factory: `DesignTimeDbContextFactory`. It reads `RATISPAR_MIGRATIONS_CONNECTION` from the environment (falling back to a localhost placeholder). A real server is **not** needed to *add* a migration or generate the script, only to *apply* one.
- Tool: `dotnet-ef` 10.0.15, pinned in `.config/dotnet-tools.json`. Run `dotnet tool restore` once (`build.sh` does it for you).

## Commands

```bash
./build.sh migration InitialCreate   # add a migration
./build.sh sql                       # idempotent script for ALL migrations → deploy/sql/migrations.sql
```

Equivalent raw commands:

```bash
dotnet tool run dotnet-ef migrations add <Name> \
  --project src/ratisparapi.Infrastructure --startup-project . \
  --context AppDbContext --output-dir Persistence/Migrations

dotnet tool run dotnet-ef migrations script --idempotent \
  --project src/ratisparapi.Infrastructure --startup-project . \
  --context AppDbContext -o deploy/sql/migrations.sql
```

## Applying

Pick **one** per environment:

1. **SQL script (recommended for production).** Review `deploy/sql/migrations.sql`, then run it with a db_owner login:
   ```powershell
   sqlcmd -S <server> -d Ratispar -E -b -i deploy\sql\migrations.sql
   ```
   Then run `--migrate` (option 2) once with the same privileged login. That applies the spatial indexes from `PostMigration.sql` plus the roles and reference data, which the script doesn't contain. The app also runs these idempotent steps on every normal startup, but creating the indexes the first time needs DDL rights that the app pool login doesn't have.
2. **Migrate mode.**
   ```powershell
   $env:ConnectionStrings__DefaultConnection = "<db_owner connection string>"
   dotnet ratisparapi.dll --migrate
   ```
   This applies pending migrations, runs `Persistence/Sql/PostMigration.sql` (spatial indexes, idempotent), seeds roles, plans and reference data, then exits.
3. **On startup** (`Database:ApplyMigrationsOnStartup=true`). Fine for development, but **not recommended** in production: the app pool login would then need DDL rights.

Spatial indexes on the `geography` columns are created by `PostMigration.sql`, not by EF migrations, because EF Core can't model them. The script is safe to run repeatedly.

## Changing the model

1. Edit the entity in `src/ratisparapi.Core/Models/Domain` and its configuration in `Infrastructure/Persistence/Configurations`.
2. `./build.sh migration <DescriptiveName>`.
3. **Read the generated migration.** Look for:
   - column drops or renames (EF may emit drop + add, which **loses data**; replace it with `RenameColumn`)
   - non-nullable columns added to tables that already have rows (give them a default)
   - large index builds on big tables (consider `ONLINE = ON` via `migrationBuilder.Sql` on Enterprise edition)
4. Commit the migration together with the model snapshot.
5. Regenerate `deploy/sql/migrations.sql` for the release.

Rules: never edit a migration that has been applied anywhere shared. Add a new one instead. Prefer expand/contract changes (add new → deploy → backfill → remove old in a later release), so rollback of the app alone stays possible.

## Rollback

```bash
# Script that reverts the database from <Current> back to <Target>:
dotnet tool run dotnet-ef migrations script <Current> <Target> \
  --project src/ratisparapi.Infrastructure --startup-project . --context AppDbContext -o rollback.sql
```

- Test the rollback script against a **restored copy** of production first.
- Down migrations can't restore dropped data. For destructive changes, rollback = restore the pre-deploy backup.
- To remove the most recent migration *before it was applied anywhere*: `dotnet tool run dotnet-ef migrations remove --project src/ratisparapi.Infrastructure --startup-project .`

## Hangfire schema

Hangfire creates and upgrades its own tables in schema `HangFire` on startup (`PrepareSchemaIfNecessary`). The app login needs rights on that schema (see DEPLOYMENT-IIS.md). Or set `BackgroundJobs:Hangfire:Enabled=false` and run the scheduled jobs another way. Note that without Hangfire, the retention, expiry and cleanup jobs don't run.

## Integration tests

The integration tests create a throwaway database (`ratispar_test_<guid>`) with `EnsureCreated` and drop it afterwards. They never touch the database in `ConnectionStrings:DefaultConnection`. Point `RATISPAR_TEST_SQL` at a **non-production** server only.
