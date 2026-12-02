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
  // A local backend is the zero-configuration development default. Production
  // builds can still override this with --dart-define=API_BASE_URL=...
  final base = const String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'https://localhost:7168/api/v1',
  ).trim();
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
