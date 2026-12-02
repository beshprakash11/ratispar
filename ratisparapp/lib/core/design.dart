import 'package:flutter/material.dart';

/// Ratispar design system — the single source of truth for the expressive,
/// cosmic brand look. Tokens here are used by the theme, the app shell and
/// feature screens so the whole product reads as one design language.
abstract final class RColors {
  // Brand accents.
  static const coral = Color(0xffF4A58C);
  static const violet = Color(0xffDCB1FF);
  static const magenta = Color(0xffF26DAE);

  // Deep-space neutrals.
  static const space0 = Color(0xff05030F); // darkest backdrop
  static const space1 = Color(0xff0B0A24); // mid backdrop
  static const space2 = Color(0xff12152E); // raised surface
  static const space3 = Color(0xff1B1F3B); // card / elevated
  static const outline = Color(0xff394365);

  // Light scheme neutrals (for the light theme variant).
  static const light0 = Color(0xffF7F5FB);
  static const light1 = Color(0xffFFFFFF);
  static const lightOutline = Color(0xffE2DDF0);
  static const lightInk = Color(0xff1A1726);
}

/// Spacing scale (4-pt based). Use these instead of ad-hoc numbers.
abstract final class RSpace {
  static const xs = 4.0;
  static const sm = 8.0;
  static const md = 12.0;
  static const lg = 16.0;
  static const xl = 24.0;
  static const xxl = 32.0;
  static const xxxl = 48.0;
}

/// Corner radii.
abstract final class RRadius {
  static const xs = 4.0;
  static const sm = 12.0;
  static const md = 16.0;
  static const lg = 20.0;
  static const xl = 28.0;
  static const pill = 999.0;
}

/// Responsive breakpoints (logical pixels of the layout area).
abstract final class RBreak {
  static const tablet = 640.0;
  static const desktop = 1024.0;
  static const wide = 1360.0;
}

abstract final class RGradients {
  /// Brand gradient for buttons, highlights and the wordmark glow.
  static const brand = LinearGradient(
    begin: Alignment.topLeft,
    end: Alignment.bottomRight,
    colors: [RColors.coral, RColors.magenta, RColors.violet],
  );
}

/// Resolution-independent cosmic backdrop: a vertical base gradient with two
/// soft radial glows anchored by fractional alignment. Fills and scales to any
/// size with no raster asset, so it works on phones through ultrawide displays.
class CosmicBackground extends StatelessWidget {
  const CosmicBackground({this.child, this.intensity = 1.0, super.key});

  /// Optional foreground laid over the backdrop.
  final Widget? child;

  /// 0 = flat dark, 1 = full glow. Lets dense screens dial the glow down.
  final double intensity;

  @override
  Widget build(BuildContext context) {
    final coralGlow = RColors.coral.withValues(alpha: 0.24 * intensity);
    final violetGlow = RColors.violet.withValues(alpha: 0.20 * intensity);
    return DecoratedBox(
      decoration: const BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [RColors.space0, RColors.space1, RColors.space0],
        ),
      ),
      child: Stack(
        fit: StackFit.passthrough,
        children: [
          Positioned.fill(
            child: IgnorePointer(
              child: Stack(
                children: [
                  Align(
                    alignment: const Alignment(0, -0.8),
                    child: FractionallySizedBox(
                      widthFactor: 1.1,
                      heightFactor: 0.55,
                      child: DecoratedBox(
                        decoration: BoxDecoration(
                          gradient: RadialGradient(
                            radius: 0.62,
                            colors: [coralGlow, coralGlow.withValues(alpha: 0)],
                          ),
                        ),
                      ),
                    ),
                  ),
                  Align(
                    alignment: const Alignment(0, 1.15),
                    child: FractionallySizedBox(
                      widthFactor: 1.5,
                      heightFactor: 0.7,
                      child: DecoratedBox(
                        decoration: BoxDecoration(
                          gradient: RadialGradient(
                            radius: 0.6,
                            colors: [violetGlow, violetGlow.withValues(alpha: 0)],
                          ),
                        ),
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ),
          if (child != null) child!,
        ],
      ),
    );
  }
}

/// Padding that centers a list's content at [maxWidth] on wide screens and
/// keeps a comfortable gutter on narrow ones — the standard page inset.
EdgeInsets centeredContentPadding(
  BuildContext context, {
  double maxWidth = 720,
  double horizontalMin = 20,
  double vertical = 20,
}) {
  final side = ((MediaQuery.sizeOf(context).width - maxWidth) / 2)
      .clamp(horizontalMin, double.infinity)
      .toDouble();
  return EdgeInsets.symmetric(horizontal: side, vertical: vertical);
}

/// Convenience responsive helpers.
extension RResponsive on BuildContext {
  double get _w => MediaQuery.sizeOf(this).width;
  bool get isMobile => _w < RBreak.tablet;
  bool get isTablet => _w >= RBreak.tablet && _w < RBreak.desktop;
  bool get isDesktop => _w >= RBreak.desktop;
}
