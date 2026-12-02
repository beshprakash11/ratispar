import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/design.dart';
import 'auth_screen.dart';
import 'auth_view_model.dart';

/// Landing screen. The shared responsive cosmic backdrop scales to any
/// viewport, the brand hero blends into it (its square edges are feathered
/// away), and the call-to-action sits beside the hero on wide screens and
/// below it on phones.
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
  Widget build(BuildContext context) => Scaffold(
    body: CosmicBackground(
      child: SafeArea(
        child: LayoutBuilder(
          builder: (context, viewport) {
            final wide = viewport.maxWidth >= RBreak.desktop;
            final hero = _Hero(
              maxWidth: wide
                  ? (viewport.maxWidth * .46).clamp(320.0, 540.0).toDouble()
                  : (viewport.maxWidth * .82).clamp(220.0, 420.0).toDouble(),
            );
            final actions = _Actions(
              viewModel: viewModel,
              onCreate: () => _open(context, register: true),
              onSignIn: () => _open(context, register: false),
              wide: wide,
            );

            if (wide) {
              return Center(
                child: Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: RSpace.xxxl,
                    vertical: RSpace.xxl,
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.center,
                    children: [
                      Flexible(child: hero),
                      const SizedBox(width: 56),
                      Flexible(child: actions),
                    ],
                  ),
                ),
              );
            }

            return SingleChildScrollView(
              child: ConstrainedBox(
                constraints: BoxConstraints(minHeight: viewport.maxHeight),
                child: Column(
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    const SizedBox(height: RSpace.xl),
                    hero,
                    const SizedBox(height: RSpace.sm),
                    Padding(
                      padding: const EdgeInsets.fromLTRB(
                        RSpace.xl,
                        RSpace.md,
                        RSpace.xl,
                        RSpace.xxl,
                      ),
                      child: actions,
                    ),
                  ],
                ),
              ),
            );
          },
        ),
      ),
    ),
  );
}

/// Brand hero with its square edges feathered to transparent so the image's
/// own dark backdrop melts into the page instead of showing a hard box.
class _Hero extends StatelessWidget {
  const _Hero({required this.maxWidth});
  final double maxWidth;

  @override
  Widget build(BuildContext context) => ConstrainedBox(
    constraints: BoxConstraints(maxWidth: maxWidth, maxHeight: maxWidth),
    child: ShaderMask(
      blendMode: BlendMode.dstIn,
      shaderCallback: (rect) => const RadialGradient(
        radius: 0.72,
        colors: [Colors.white, Colors.white, Colors.transparent],
        stops: [0.0, 0.70, 1.0],
      ).createShader(rect),
      child: Image.asset(
        'images/welcome_hero.png',
        width: double.infinity,
        fit: BoxFit.contain,
        filterQuality: FilterQuality.medium,
        semanticLabel: 'Welcome to ratispar. Connect, Match, Belong.',
      ),
    ),
  );
}

class _Actions extends StatelessWidget {
  const _Actions({
    required this.viewModel,
    required this.onCreate,
    required this.onSignIn,
    required this.wide,
  });

  final SessionViewModel viewModel;
  final VoidCallback onCreate;
  final VoidCallback onSignIn;
  final bool wide;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 380),
      child: Column(
        crossAxisAlignment: wide
            ? CrossAxisAlignment.start
            : CrossAxisAlignment.stretch,
        mainAxisSize: MainAxisSize.min,
        children: [
          if (wide) ...[
            Text(
              'Find your person.',
              style: theme.textTheme.headlineMedium?.copyWith(
                fontWeight: FontWeight.w700,
                color: Colors.white,
              ),
            ),
            const SizedBox(height: RSpace.sm),
            Text(
              'Connect, match, and belong on Ratispar.',
              style: theme.textTheme.bodyLarge?.copyWith(color: Colors.white70),
            ),
            const SizedBox(height: RSpace.xl),
          ],
          Obx(() {
            final error = viewModel.startupError.value;
            if (error == null) return const SizedBox.shrink();
            return Padding(
              padding: const EdgeInsets.only(bottom: RSpace.sm),
              child: TextButton(
                onPressed: viewModel.restore,
                child: Text('$error Retry saved session'),
              ),
            );
          }),
          SizedBox(
            width: double.infinity,
            child: FilledButton(
              onPressed: onCreate,
              child: const Text('Create an account'),
            ),
          ),
          const SizedBox(height: RSpace.md),
          SizedBox(
            width: double.infinity,
            child: OutlinedButton(
              onPressed: onSignIn,
              child: const Text('Sign in'),
            ),
          ),
        ],
      ),
    );
  }
}
