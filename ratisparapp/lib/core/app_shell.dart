import 'package:flutter/material.dart';

import 'design.dart';

/// One navigation entry in the app shell.
class NavItem {
  const NavItem({
    required this.icon,
    required this.selectedIcon,
    required this.label,
    this.badge = 0,
  });
  final IconData icon;
  final IconData selectedIcon;
  final String label;

  /// Unread/activity count shown as a badge; 0 hides it.
  final int badge;
}

/// Adaptive navigation scaffold that satisfies the responsive spec:
///  - mobile  (< 640): bottom NavigationBar
///  - tablet  (640–1023): compact NavigationRail
///  - desktop (>= 1024): labelled left sidebar
///
/// [primary] items drive the main content; [secondary] items (e.g. Settings)
/// sit at the foot of the rail/sidebar and are hidden from the mobile bottom
/// bar (reachable from Profile instead).
class AppShell extends StatelessWidget {
  const AppShell({
    required this.primary,
    required this.selectedIndex,
    required this.onSelect,
    required this.body,
    this.secondary = const [],
    this.onSelectSecondary,
    this.brand,
    super.key,
  });

  final List<NavItem> primary;
  final int selectedIndex;
  final ValueChanged<int> onSelect;
  final Widget body;
  final List<NavItem> secondary;
  final ValueChanged<int>? onSelectSecondary;
  final Widget? brand;

  @override
  Widget build(BuildContext context) => LayoutBuilder(
    builder: (context, c) {
      if (c.maxWidth >= RBreak.desktop) return _sidebarLayout(context);
      if (c.maxWidth >= RBreak.tablet) return _railLayout(context);
      return _bottomLayout(context);
    },
  );

  Widget _bottomLayout(BuildContext context) => Scaffold(
    body: body,
    bottomNavigationBar: NavigationBar(
      selectedIndex: selectedIndex.clamp(0, primary.length - 1),
      onDestinationSelected: onSelect,
      destinations: [
        for (final item in primary)
          NavigationDestination(
            icon: _Badged(item.badge, child: Icon(item.icon)),
            selectedIcon: _Badged(item.badge, child: Icon(item.selectedIcon)),
            label: item.label,
          ),
      ],
    ),
  );

  Widget _railLayout(BuildContext context) => Scaffold(
    body: Row(
      children: [
        NavigationRail(
          selectedIndex: selectedIndex.clamp(0, primary.length - 1),
          onDestinationSelected: onSelect,
          labelType: NavigationRailLabelType.all,
          leading: brand == null
              ? null
              : Padding(
                  padding: const EdgeInsets.symmetric(vertical: RSpace.md),
                  child: brand,
                ),
          trailing: _railTrailing(context),
          destinations: [
            for (final item in primary)
              NavigationRailDestination(
                icon: _Badged(item.badge, child: Icon(item.icon)),
                selectedIcon:
                    _Badged(item.badge, child: Icon(item.selectedIcon)),
                label: Text(item.label),
              ),
          ],
        ),
        const VerticalDivider(width: 1, thickness: 1),
        Expanded(child: body),
      ],
    ),
  );

  Widget? _railTrailing(BuildContext context) {
    if (secondary.isEmpty) return null;
    return Expanded(
      child: Align(
        alignment: Alignment.bottomCenter,
        child: Padding(
          padding: const EdgeInsets.only(bottom: RSpace.md),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              for (var i = 0; i < secondary.length; i++)
                IconButton(
                  tooltip: secondary[i].label,
                  onPressed: () => onSelectSecondary?.call(i),
                  icon: Icon(secondary[i].icon),
                ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _sidebarLayout(BuildContext context) {
    final theme = Theme.of(context);
    return Scaffold(
      body: Row(
        children: [
          Container(
            width: 248,
            color: theme.navigationRailTheme.backgroundColor,
            child: SafeArea(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  if (brand != null)
                    Padding(
                      padding: const EdgeInsets.fromLTRB(
                        RSpace.xl,
                        RSpace.xl,
                        RSpace.xl,
                        RSpace.lg,
                      ),
                      child: Align(alignment: Alignment.centerLeft, child: brand),
                    ),
                  Expanded(
                    child: ListView(
                      padding: const EdgeInsets.symmetric(
                        horizontal: RSpace.md,
                      ),
                      children: [
                        for (var i = 0; i < primary.length; i++)
                          _SidebarTile(
                            item: primary[i],
                            selected: i == selectedIndex,
                            onTap: () => onSelect(i),
                          ),
                      ],
                    ),
                  ),
                  const Divider(height: 1),
                  Padding(
                    padding: const EdgeInsets.all(RSpace.md),
                    child: Column(
                      children: [
                        for (var i = 0; i < secondary.length; i++)
                          _SidebarTile(
                            item: secondary[i],
                            selected: false,
                            onTap: () => onSelectSecondary?.call(i),
                          ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ),
          const VerticalDivider(width: 1, thickness: 1),
          Expanded(child: body),
        ],
      ),
    );
  }
}

class _SidebarTile extends StatelessWidget {
  const _SidebarTile({
    required this.item,
    required this.selected,
    required this.onTap,
  });
  final NavItem item;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 2),
      child: Material(
        color: selected
            ? scheme.primary.withValues(alpha: 0.18)
            : Colors.transparent,
        borderRadius: BorderRadius.circular(RRadius.md),
        child: InkWell(
          borderRadius: BorderRadius.circular(RRadius.md),
          onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.symmetric(
              horizontal: RSpace.lg,
              vertical: RSpace.md,
            ),
            child: Row(
              children: [
                _Badged(
                  item.badge,
                  child: Icon(
                    selected ? item.selectedIcon : item.icon,
                    color: selected ? scheme.primary : scheme.onSurfaceVariant,
                    size: 22,
                  ),
                ),
                const SizedBox(width: RSpace.lg),
                Expanded(
                  child: Text(
                    item.label,
                    style: TextStyle(
                      fontWeight: selected ? FontWeight.w600 : FontWeight.w500,
                      color: selected ? scheme.onSurface : scheme.onSurfaceVariant,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _Badged extends StatelessWidget {
  const _Badged(this.count, {required this.child});
  final int count;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    if (count <= 0) return child;
    return Badge(
      label: Text(count > 99 ? '99+' : '$count'),
      child: child,
    );
  }
}
