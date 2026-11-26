-- Idempotent objects EF Core migrations cannot express. Applied by DatabaseInitializer after migrations,
-- and safe to run manually: sqlcmd -S <server> -d <db> -i PostMigration.sql
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'SIX_UserLocations_PublicPoint' AND object_id = OBJECT_ID('dbo.UserLocations'))
    CREATE SPATIAL INDEX [SIX_UserLocations_PublicPoint] ON [dbo].[UserLocations]([PublicPoint]) USING GEOGRAPHY_AUTO_GRID;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'SIX_UserLocations_Point' AND object_id = OBJECT_ID('dbo.UserLocations'))
    CREATE SPATIAL INDEX [SIX_UserLocations_Point] ON [dbo].[UserLocations]([Point]) USING GEOGRAPHY_AUTO_GRID;
