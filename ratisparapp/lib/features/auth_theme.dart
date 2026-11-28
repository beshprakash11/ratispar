import 'package:flutter/material.dart';

const authBackground = Color(0xff030514);
const authSurface = Color(0xff10142b);
const authOutline = Color(0xff394365);
const authAccent = Color(0xffdcb1ff);

class AuthTheme extends StatelessWidget {
  const AuthTheme({required this.child, super.key});

  final Widget child;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme.copyWith(
      primary: authAccent,
      onPrimary: const Color(0xff230c37),
      surface: authSurface,
      outline: authOutline,
    );
    return Theme(
      data: theme.copyWith(
        colorScheme: scheme,
        scaffoldBackgroundColor: authBackground,
        inputDecorationTheme: InputDecorationTheme(
          filled: true,
          fillColor: authBackground,
          border: OutlineInputBorder(borderRadius: BorderRadius.circular(14)),
          enabledBorder: OutlineInputBorder(
            borderRadius: BorderRadius.circular(14),
            borderSide: const BorderSide(color: authOutline),
          ),
        ),
        filledButtonTheme: FilledButtonThemeData(
          style: FilledButton.styleFrom(minimumSize: const Size(0, 52)),
        ),
        outlinedButtonTheme: OutlinedButtonThemeData(
          style: OutlinedButton.styleFrom(
            minimumSize: const Size(0, 52),
            side: const BorderSide(color: authOutline),
          ),
        ),
      ),
      child: child,
    );
  }
}
