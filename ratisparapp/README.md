# ratispar Flutter app

The Flutter client uses GetX and feature view models. The ASP.NET Core API owns accounts, profiles, discovery, matches, messages, and media. Firebase is optional and is used only for native push.

## Run and configure

Use Flutter 3.44 or later and Dart 3.12 or later. From this directory:

```bash
flutter pub get
flutter run -d chrome --dart-define=API_BASE_URL=https://api.example.com/api/v1
```

Supply a real API origin for each environment. The example hostname above is a placeholder.

| Build define | Purpose |
| --- | --- |
| `API_BASE_URL` | Optional API URL ending in `/api/v1`; defaults to the local development API at `https://localhost:7168/api/v1`. |
| `SIGNALR_HUB_URL` | Optional hub URL. Defaults to `/hubs/chat` on the API origin. |
| `TERMS_URL`, `PRIVACY_URL` | HTTPS links to the policies shown during registration. |
| `TERMS_VERSION`, `PRIVACY_VERSION` | Must match the backend consent versions. Defaults to `1.0`. |
| `ENABLE_FCM` | Opts in to native Android and iOS push. Defaults to false. |
| `ALLOW_INSECURE_API` | Enables HTTP for local testing. Leave disabled for release builds. |

For web, add the frontend origin to the API CORS allowlist and forward WebSocket upgrades to the hub. Route `/verify-email` and `/reset-password` to the Flutter entry point and configure the API email templates to link there. Email delivery requires the backend mail provider. For media processing, the backend needs its storage and FFmpeg/FFprobe configuration and running jobs. The app polls media status before sending chat attachments.

For native push, use Firebase app registrations for `com.beshpd.ratispar`. Put `google-services.json` in `android/app/` and add `GoogleService-Info.plist` to the iOS Runner target. Enable Push Notifications and the remote-notification background mode in Xcode and configure APNs in Firebase. Configure the server's FCM service account on the server only. Store billing requires purchase products on App Store Connect and Google Play, matching product IDs in the API plans, and working provider verification. The web checkout flow requires Stripe and its webhook.

## Build and release

```bash
flutter analyze --no-fatal-infos
flutter test
flutter build web --dart-define=API_BASE_URL=https://api.example.com/api/v1
flutter build appbundle --release --dart-define=API_BASE_URL=https://api.example.com/api/v1
flutter build ipa --release --dart-define=API_BASE_URL=https://api.example.com/api/v1
```

Android requires API level 24 or later. For Play distribution, create a local `android/key.properties` with `storeFile` (absolute path), `storePassword`, `keyAlias`, and `keyPassword`. Keep the file and keystore out of Git. Builds without this file produce an unsigned release bundle for validation. iOS requires iOS 15 or later. Select the Apple Developer team, configure signing for Runner, and use distribution profiles for App Store archives.

## Entry points

- `lib/main.dart` initializes the session, theme, and navigation.
- `lib/core/` contains the Dio client, secure session rotation, API repository, media uploads, SignalR, and optional native push registration.
- `lib/features/` contains authentication and recovery, discovery, likes, matches, inbox and chat, profile editing, privacy settings, verification, and subscriptions.
- `test/widget_test.dart` covers startup, token rotation, API validation errors, and concurrent feed refreshes.

## Integration status

The client connects to the server's authentication, profile and catalog, discovery, likes, matches, conversations, messages, media uploads and signed playback URLs, notifications and devices, blocking and reporting, verification, and subscription endpoints. Chat sends over REST with stable client message IDs and uses SignalR events to reconcile state. It joins and leaves the viewed conversation and sends typing signals. Media uses the upload mode assigned by the server, with cancellation and processing checks.

The API rollout does not import historical Firebase accounts or Firestore content. Production sign-in, cross-device chat, device recording and playback, push delivery, and purchase verification require a configured server and devices for end-to-end validation. Live calls, persistent offline synchronization, localization, and a staff moderation interface are outside the functionality currently implemented.
