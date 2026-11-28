import 'package:flutter/material.dart';
import 'package:get/get.dart';

import 'auth_screen.dart';
import 'auth_theme.dart';
import 'auth_view_model.dart';

class WelcomeScreen extends StatelessWidget {
  const WelcomeScreen(this.viewModel, {super.key});
  final SessionViewModel viewModel;

  void _open(BuildContext context, {required bool register}) {
    Navigator.of(context).push(
      MaterialPageRoute(
        builder: (_) => AuthScreen(viewModel, register: register),
      ),
    );
  }

  @override
  Widget build(BuildContext context) => AuthTheme(
    child: Scaffold(
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, viewport) => SingleChildScrollView(
            child: ConstrainedBox(
              constraints: BoxConstraints(minHeight: viewport.maxHeight),
              child: Column(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  ConstrainedBox(
                    constraints: BoxConstraints(
                      maxWidth: 1040,
                      maxHeight: viewport.maxHeight.clamp(320.0, 900.0) * .74,
                    ),
                    child: Image.asset(
                      'images/welcome_hero.png',
                      width: double.infinity,
                      fit: BoxFit.contain,
                      semanticLabel:
                          'Welcome to ratispar. Connect, Match, Belong.',
                    ),
                  ),
                  Padding(
                    padding: const EdgeInsets.fromLTRB(24, 12, 24, 32),
                    child: ConstrainedBox(
                      constraints: const BoxConstraints(maxWidth: 360),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        spacing: 12,
                        children: [
                          Obx(() {
                            final error = viewModel.startupError.value;
                            if (error == null) return const SizedBox.shrink();
                            return TextButton(
                              onPressed: viewModel.restore,
                              child: Text('$error Retry saved session'),
                            );
                          }),
                          FilledButton(
                            onPressed: () => _open(context, register: true),
                            child: const Text('Create an account'),
                          ),
                          OutlinedButton(
                            onPressed: () => _open(context, register: false),
                            child: const Text('Sign in'),
                          ),
                        ],
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    ),
  );
}
