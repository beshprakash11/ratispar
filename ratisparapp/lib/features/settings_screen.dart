import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/api_repository.dart';
import '../core/app_theme.dart';
import '../core/design.dart';
import 'ui.dart';
import 'settings_view_model.dart';
import 'verification_screen.dart';
import 'subscriptions_screen.dart';

class SettingsScreen extends StatelessWidget {
  const SettingsScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Settings')),
    body: ListView(
      padding: centeredContentPadding(context, vertical: 8),
      children: [
        const _AppearanceCard(),
        for (final setting in const [
          (
            'Discovery preferences',
            PreferenceSection.discovery,
            {
              'globalDiscovery': 'Global discovery',
              'verifiedOnly': 'Verified profiles only',
              'recentlyActiveOnly': 'Recently active only',
            },
          ),
          (
            'Profile privacy',
            PreferenceSection.profilePrivacy,
            {
              'showAge': 'Show my age',
              'showDistance': 'Show approximate distance',
              'showOnlineStatus': 'Show when I am online',
              'showLastActive': 'Show when I was last active',
              'sendReadReceipts': 'Send read receipts',
            },
          ),
          (
            'Privacy consents',
            PreferenceSection.consents,
            {
              'locationProcessing': 'Allow location processing',
              'sensitiveDataProcessing':
                  'Allow sensitive preference processing',
              'marketingCommunications': 'Allow marketing communications',
            },
          ),
          (
            'Notifications',
            PreferenceSection.notifications,
            {
              'pushNewLike': 'New likes',
              'pushSuperLike': 'Super likes',
              'pushNewMatch': 'New matches',
              'pushNewMessage': 'New messages',
              'pushMessagePreview': 'Show message previews',
            },
          ),
        ])
          ListTile(
            title: Text(setting.$1),
            trailing: const Icon(Icons.chevron_right),
            onTap: () => Navigator.of(context).push(
              MaterialPageRoute(
                builder: (_) => _PreferencePage(
                  repository,
                  setting.$1,
                  setting.$2,
                  setting.$3,
                ),
              ),
            ),
          ),
        ListTile(
          title: const Text('Subscriptions'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.of(context).push(
            MaterialPageRoute(builder: (_) => SubscriptionsScreen(repository)),
          ),
        ),
        ListTile(
          title: const Text('Profile verification'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.of(context).push(
            MaterialPageRoute(builder: (_) => VerificationScreen(repository)),
          ),
        ),
        ListTile(
          title: const Text('Blocked members'),
          trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.of(context).push(
            MaterialPageRoute(builder: (_) => _BlockedMembers(repository)),
          ),
        ),
        ListTile(
          title: const Text('Delete account'),
          leading: const Icon(Icons.delete_outline),
          onTap: () async {
            final password = await showDialog<String>(
              context: context,
              builder: (_) => const _DeleteAccountDialog(),
            );
            if (!context.mounted || password == null) return;
            try {
              await SettingsViewModel(repository).deleteAccount(password);
            } catch (failure) {
              if (context.mounted) showFailure(context, failure);
            }
          },
        ),
      ],
    ),
  );
}

class _PreferencePage extends StatefulWidget {
  const _PreferencePage(this.repository, this.title, this.section, this.labels);
  final ApiRepository repository;
  final String title;
  final PreferenceSection section;
  final Map<String, String> labels;

  @override
  State<_PreferencePage> createState() => _PreferencePageState();
}

class _PreferencePageState extends State<_PreferencePage> {
  late final _model = PreferenceViewModel(widget.repository, widget.section);

  @override
  void initState() {
    super.initState();
    _model.load();
  }

  Future<void> _save() async {
    try {
      await _model.save();
      if (mounted) Navigator.pop(context);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  @override
  Widget build(BuildContext context) => Obx(() {
    final values = _model.values.value;
    return Scaffold(
      appBar: AppBar(title: Text(widget.title)),
      body: _model.error.value != null
          ? EmptyState(
              Icons.error_outline,
              'Could not load these settings.',
              retry: _model.load,
            )
          : values == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: [
                if (widget.section == PreferenceSection.discovery)
                  if (values['minAge'] case final int minAge)
                    if (values['maxAge'] case final int maxAge) ...[
                      Text('Age range: $minAge–$maxAge'),
                      RangeSlider(
                        min: 18,
                        max: 120,
                        divisions: 102,
                        values: RangeValues(
                          minAge.clamp(18, 120).toDouble(),
                          maxAge.clamp(18, 120).toDouble(),
                        ),
                        onChanged: _model.saving.value
                            ? null
                            : (value) => _model.update({
                                'minAge': value.start.round(),
                                'maxAge': value.end.round(),
                              }),
                      ),
                    ],
                for (final label in widget.labels.entries)
                  if (values[label.key] is bool)
                    SwitchListTile(
                      title: Text(label.value),
                      value: values[label.key] as bool,
                      onChanged: _model.saving.value
                          ? null
                          : (value) => _model.update({label.key: value}),
                    ),
                FilledButton(
                  onPressed: _model.saving.value ? null : _save,
                  child: Text(_model.saving.value ? 'Saving…' : 'Save'),
                ),
              ],
            ),
    );
  });
}

class _BlockedMembers extends StatefulWidget {
  const _BlockedMembers(this.repository);
  final ApiRepository repository;

  @override
  State<_BlockedMembers> createState() => _BlockedMembersState();
}

class _BlockedMembersState extends State<_BlockedMembers> {
  late final _model = BlockedMembersViewModel(widget.repository);

  @override
  void initState() {
    super.initState();
    _model.refresh();
  }

  @override
  void dispose() {
    _model.dispose();
    super.dispose();
  }

  Future<void> _unblock(String id) async {
    try {
      await _model.unblock(id);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Blocked members')),
    body: Obx(() {
      final items = _model.items.toList();
      final error = _model.error.value;
      final busy = _model.busy.value;
      final more = _model.hasMore.value;
      final updating = _model.unblocking.value;
      if (items.isEmpty) {
        if (busy) return const Center(child: CircularProgressIndicator());
        return EmptyState(
          Icons.block,
          error ?? 'You have no blocked members.',
          retry: error == null ? null : _model.refresh,
        );
      }
      return ListView(
        padding: centeredContentPadding(context),
        children: [
          for (final item in items)
            ListTile(
              title: Text(displayName(item)),
              trailing: TextButton(
                onPressed: updating
                    ? null
                    : () => _unblock(item['userId'] as String),
                child: const Text('Unblock'),
              ),
            ),
          if (error != null) Text(error),
          if (more)
            TextButton(
              onPressed: busy ? null : _model.more,
              child: const Text('Load more'),
            ),
        ],
      );
    }),
  );
}

class _DeleteAccountDialog extends StatefulWidget {
  const _DeleteAccountDialog();
  @override
  State<_DeleteAccountDialog> createState() => _DeleteAccountDialogState();
}

class _DeleteAccountDialogState extends State<_DeleteAccountDialog> {
  final _password = TextEditingController();

  @override
  void dispose() {
    _password.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('Schedule account deletion?'),
    content: Column(
      mainAxisSize: MainAxisSize.min,
      spacing: 8,
      children: [
        const Text(
          'Your profile will stop appearing in discovery. The server schedules removal of your account data.',
        ),
        TextField(
          controller: _password,
          obscureText: true,
          decoration: const InputDecoration(labelText: 'Current password'),
        ),
      ],
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Cancel'),
      ),
      FilledButton(
        onPressed: () => Navigator.pop(context, _password.text),
        child: const Text('Delete account'),
      ),
    ],
  );
}

/// Appearance customization (theme mode + accent) wired to [ThemeController].
class _AppearanceCard extends StatelessWidget {
  const _AppearanceCard();

  @override
  Widget build(BuildContext context) {
    final theme = Get.find<ThemeController>();
    final text = Theme.of(context).textTheme;
    return Card(
      margin: const EdgeInsets.fromLTRB(
        RSpace.lg,
        RSpace.lg,
        RSpace.lg,
        RSpace.sm,
      ),
      child: Padding(
        padding: const EdgeInsets.all(RSpace.lg),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Appearance', style: text.titleMedium),
            const SizedBox(height: RSpace.md),
            Obx(
              () => SegmentedButton<ThemeMode>(
                segments: const [
                  ButtonSegment(
                    value: ThemeMode.light,
                    icon: Icon(Icons.light_mode_outlined),
                    label: Text('Light'),
                  ),
                  ButtonSegment(
                    value: ThemeMode.dark,
                    icon: Icon(Icons.dark_mode_outlined),
                    label: Text('Dark'),
                  ),
                  ButtonSegment(
                    value: ThemeMode.system,
                    icon: Icon(Icons.brightness_auto_outlined),
                    label: Text('System'),
                  ),
                ],
                selected: {theme.mode.value},
                onSelectionChanged: (selection) =>
                    theme.setMode(selection.first),
              ),
            ),
            const SizedBox(height: RSpace.lg),
            Text('Accent color', style: text.labelLarge),
            const SizedBox(height: RSpace.sm),
            Obx(
              () => Wrap(
                spacing: RSpace.md,
                runSpacing: RSpace.sm,
                children: [
                  for (final option in kAccentOptions)
                    _Swatch(
                      color: option.color,
                      selected:
                          theme.accent.value.toARGB32() ==
                          option.color.toARGB32(),
                      onTap: () => theme.setAccent(option.color),
                    ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _Swatch extends StatelessWidget {
  const _Swatch({
    required this.color,
    required this.selected,
    required this.onTap,
  });
  final Color color;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => InkWell(
    borderRadius: BorderRadius.circular(RRadius.pill),
    onTap: onTap,
    child: Container(
      width: 36,
      height: 36,
      decoration: BoxDecoration(
        color: color,
        shape: BoxShape.circle,
        border: Border.all(
          color: selected
              ? Theme.of(context).colorScheme.onSurface
              : Colors.transparent,
          width: 2,
        ),
      ),
      child: selected
          ? const Icon(Icons.check, size: 18, color: Colors.black)
          : null,
    ),
  );
}
