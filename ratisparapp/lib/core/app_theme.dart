import 'package:flutter/material.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:get/get.dart';

import 'design.dart';

/// Selectable brand accents for the customization system (section 6).
class AccentOption {
  const AccentOption(this.name, this.color);
  final String name;
  final Color color;
}

const kAccentOptions = <AccentOption>[
  AccentOption('Coral', RColors.coral),
  AccentOption('Violet', RColors.violet),
  AccentOption('Magenta', RColors.magenta),
  AccentOption('Azure', Color(0xff7DA8FF)),
  AccentOption('Mint', Color(0xff5FD0B0)),
];

/// Owns the user's appearance preferences — theme mode and accent — and
/// persists them across sessions. Reactive so the whole app restyles live.
class ThemeController extends GetxController {
  ThemeController({FlutterSecureStorage storage = const FlutterSecureStorage()})
    : _storage = storage;

  static const _modeKey = 'ratispar.theme.mode';
  static const _accentKey = 'ratispar.theme.accent';

  final FlutterSecureStorage _storage;
  final mode = ThemeMode.dark.obs;
  final accent = Rx<Color>(RColors.coral);

  Future<void> load() async {
    try {
      final storedMode = await _storage.read(key: _modeKey);
      if (storedMode != null) {
        mode.value = ThemeMode.values.firstWhere(
          (m) => m.name == storedMode,
          orElse: () => ThemeMode.dark,
        );
      }
      final storedAccent = await _storage.read(key: _accentKey);
      final parsed = storedAccent == null ? null : int.tryParse(storedAccent);
      if (parsed != null) accent.value = Color(parsed);
    } catch (_) {
      // Fall back to defaults; appearance is non-critical.
    }
  }

  Future<void> setMode(ThemeMode value) async {
    mode.value = value;
    await _persist(_modeKey, value.name);
  }

  Future<void> setAccent(Color value) async {
    accent.value = value;
    await _persist(_accentKey, (value.toARGB32()).toString());
  }

  Future<void> _persist(String key, String value) async {
    try {
      await _storage.write(key: key, value: value);
    } catch (_) {
      // Ignore storage failures; the in-memory value still applies.
    }
  }

  ThemeData get dark => buildTheme(Brightness.dark, accent.value);
  ThemeData get light => buildTheme(Brightness.light, accent.value);
}

/// Builds a cohesive [ThemeData] from the design tokens for either brightness.
ThemeData buildTheme(Brightness brightness, Color seed) {
  final isDark = brightness == Brightness.dark;
  final scheme = ColorScheme.fromSeed(
    seedColor: seed,
    brightness: brightness,
  ).copyWith(
    surface: isDark ? RColors.space1 : RColors.light0,
    surfaceContainerHighest: isDark ? RColors.space3 : RColors.light1,
    outline: isDark ? RColors.outline : RColors.lightOutline,
  );

  OutlineInputBorder border(Color color) => OutlineInputBorder(
    borderRadius: BorderRadius.circular(RRadius.md),
    borderSide: BorderSide(color: color),
  );

  return ThemeData(
    useMaterial3: true,
    brightness: brightness,
    colorScheme: scheme,
    scaffoldBackgroundColor: isDark ? RColors.space0 : RColors.light0,
    fontFamily: null,
    splashFactory: InkSparkle.splashFactory,
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: isDark ? RColors.space2 : RColors.light1,
      border: border(scheme.outline),
      enabledBorder: border(scheme.outline),
      focusedBorder: border(seed),
    ),
    cardTheme: CardThemeData(
      elevation: 0,
      color: isDark ? RColors.space2 : RColors.light1,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(RRadius.lg),
      ),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(0, 52),
        shape: const StadiumBorder(),
        textStyle: const TextStyle(fontWeight: FontWeight.w600, fontSize: 15),
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(
        minimumSize: const Size(0, 52),
        shape: const StadiumBorder(),
        side: BorderSide(color: scheme.outline),
      ),
    ),
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: isDark ? RColors.space1 : RColors.light1,
      indicatorColor: seed.withValues(alpha: 0.22),
      labelBehavior: NavigationDestinationLabelBehavior.onlyShowSelected,
    ),
    navigationRailTheme: NavigationRailThemeData(
      backgroundColor: isDark ? RColors.space1 : RColors.light1,
      indicatorColor: seed.withValues(alpha: 0.22),
    ),
    snackBarTheme: SnackBarThemeData(
      behavior: SnackBarBehavior.floating,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(RRadius.md),
      ),
    ),
  );
}
