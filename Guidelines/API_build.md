# Migration
## Migration setup
- migration: dotnet ef migrations add ApiMigration --output-dir Migrations
- migration: dotnet ef remove
- create database: dotnet ef database update
- drop database: dotnet ef database drop