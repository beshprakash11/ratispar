import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:flutter/material.dart';
import 'package:get/get.dart';

import 'core/api_client.dart';
import 'core/api_repository.dart';
import 'features/auth_screen.dart';
import 'features/auth_view_model.dart';
import 'features/home_screen.dart';
import 'features/recovery_screen.dart';
import 'features/ui.dart';
import 'features/welcome_screen.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  // Resolution order for the API origin:
  //   1. An explicit --dart-define=API_BASE_URL=... always wins.
  //   2. On web with no override, talk to the origin that served the app
  //      (the API hosts the SPA from wwwroot), so a plain `flutter build web`
  //      works in production without baking in a host.
  //   3. On native (and SSR) with no override, fall back to the local dev API.
  const defined = String.fromEnvironment('API_BASE_URL');
  final base = (defined.trim().isNotEmpty
          ? defined.trim()
          : kIsWeb
              ? '${Uri.base.origin}/api/v1'
              : 'https://localhost:7168/api/v1')
      .trim();
  final normalized = base.replaceFirst(RegExp(r'/+$'), '');
  final client = Get.put(ApiClient(normalized), permanent: true);
  final repository = Get.put(ApiRepository(client), permanent: true);
  final session = Get.put(SessionViewModel(repository), permanent: true);
  session.restore();
  runApp(MyApp(session));
}

class MyApp extends StatelessWidget {
  const MyApp(this.session, {super.key});
  final SessionViewModel session;

  @override
  Widget build(BuildContext context) => GetMaterialApp(
    title: 'ratispar',
    debugShowCheckedModeBanner: false,
    theme: ThemeData(
      useMaterial3: true,
      brightness: Brightness.dark,
      colorScheme: ColorScheme.fromSeed(
        seedColor: coral,
        brightness: Brightness.dark,
      ),
      scaffoldBackgroundColor: ink,
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        border: OutlineInputBorder(borderRadius: BorderRadius.circular(18)),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(minimumSize: const Size(64, 48)),
      ),
      navigationBarTheme: const NavigationBarThemeData(
        labelBehavior: NavigationDestinationLabelBehavior.onlyShowSelected,
      ),
    ),
    home: Obx(() {
      final current = session.currentSession;
      if (session.loading.value) {
        return const Scaffold(body: Center(child: CircularProgressIndicator()));
      }
      return Navigator(
        key: ValueKey(current?.userId),
        onGenerateRoute: (_) => MaterialPageRoute(
          builder: (_) {
            if (current != null) return HomeScreen(session.repository);
            final signIn = AuthScreen(session);
            final base = Uri.base;
            final link = base.fragment.startsWith('/')
                ? Uri.parse(base.fragment)
                : base;
            if (link.path == '/verify-email' ||
                link.path == '/reset-password') {
              return RecoveryScreen(session.repository, link, signIn);
            }
            return WelcomeScreen(session);
          },
        ),
      );
    }),
  );
}
