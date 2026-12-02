# srv
- db83024.databaseasp.net
- (DB credentials: see your secret store — do not commit)

# flutter web (local dev)
Run the API first (https profile exposes https://localhost:7168):

```bash
dotnet run --project ratisparapi --launch-profile https
```

Then run the Flutter web app on the port that is in the API's dev CORS allowlist:

```bash
cd ratisparapp
flutter run -d chrome --web-port 3000 \
  --dart-define=API_BASE_URL=https://localhost:7168/api/v1
```

A production `flutter build web` needs no API_BASE_URL: the SPA is served from the
API's own origin (wwwroot) and defaults to `<origin>/api/v1`.
