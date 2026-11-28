import 'package:flutter/material.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';
import 'verification_screen.dart';
import 'subscriptions_screen.dart';

class SettingsScreen extends StatelessWidget {
  const SettingsScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Settings')),
    body: ListView(
      children: [
        for (final setting in const [
          (
            'Discovery preferences',
            '/preferences',
            {
              'globalDiscovery': 'Global discovery',
              'verifiedOnly': 'Verified profiles only',
              'recentlyActiveOnly': 'Recently active only',
            },
          ),
          (
            'Profile privacy',
            '/users/me/settings',
            {
              'showAge': 'Show my age',
              'showDistance': 'Show approximate distance',
              'showOnlineStatus': 'Show when I am online',
              'showLastActive': 'Show when I was last active',
              'sendReadReceipts': 'Send read receipts',
            },
          ),
          (
            'Notifications',
            '/notifications/preferences',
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
              await repository.client.request(
                'DELETE',
                '/users/me',
                data: {if (password.isNotEmpty) 'password': password},
              );
              await repository.client.clear();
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
  const _PreferencePage(this.repository, this.title, this.path, this.labels);
  final ApiRepository repository;
  final String title;
  final String path;
  final Map<String, String> labels;

  @override
  State<_PreferencePage> createState() => _PreferencePageState();
}

class _PreferencePageState extends State<_PreferencePage> {
  Json? _values;
  Object? _error;
  bool _saving = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _error = null);
    try {
      final values = await widget.repository.object(widget.path);
      if (mounted) setState(() => _values = values);
    } catch (failure) {
      if (mounted) setState(() => _error = failure);
    }
  }

  Future<void> _save() async {
    setState(() => _saving = true);
    try {
      await widget.repository.client.request('PUT', widget.path, data: _values);
      if (mounted) Navigator.pop(context);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final values = _values;
    return Scaffold(
      appBar: AppBar(title: Text(widget.title)),
      body: _error != null
          ? EmptyState(
              Icons.error_outline,
              'Could not load these settings.',
              retry: _load,
            )
          : values == null
          ? const Center(child: CircularProgressIndicator())
          : ListView(
              padding: const EdgeInsets.all(16),
              children: [
                if (widget.path == '/preferences')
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
                        onChanged: _saving
                            ? null
                            : (value) => setState(() {
                                values['minAge'] = value.start.round();
                                values['maxAge'] = value.end.round();
                              }),
                      ),
                    ],
                for (final label in widget.labels.entries)
                  if (values[label.key] is bool)
                    SwitchListTile(
                      title: Text(label.value),
                      value: values[label.key] as bool,
                      onChanged: _saving
                          ? null
                          : (value) =>
                                setState(() => values[label.key] = value),
                    ),
                FilledButton(
                  onPressed: _saving ? null : _save,
                  child: Text(_saving ? 'Saving…' : 'Save'),
                ),
              ],
            ),
    );
  }
}

class _BlockedMembers extends StatefulWidget {
  const _BlockedMembers(this.repository);
  final ApiRepository repository;

  @override
  State<_BlockedMembers> createState() => _BlockedMembersState();
}

class _BlockedMembersState extends State<_BlockedMembers> {
  late Future<ApiPage> _page = widget.repository.page('/blocks');

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Blocked members')),
    body: FutureBuilder(
      future: _page,
      builder: (context, snapshot) {
        if (snapshot.hasError)
          return EmptyState(
            Icons.error_outline,
            'Could not load blocked members.',
            retry: () =>
                setState(() => _page = widget.repository.page('/blocks')),
          );
        final page = snapshot.data;
        if (page == null)
          return const Center(child: CircularProgressIndicator());
        if (page.items.isEmpty)
          return const EmptyState(Icons.block, 'You have no blocked members.');
        return ListView(
          children: [
            for (final item in page.items)
              ListTile(
                title: Text(displayName(item)),
                trailing: TextButton(
                  onPressed: () async {
                    try {
                      await widget.repository.client.request(
                        'DELETE',
                        '/blocks/${item['userId']}',
                      );
                      if (mounted)
                        setState(
                          () => _page = widget.repository.page('/blocks'),
                        );
                    } catch (failure) {
                      if (context.mounted) showFailure(context, failure);
                    }
                  },
                  child: const Text('Unblock'),
                ),
              ),
            if (page.next != null)
              TextButton(
                onPressed: () => setState(() {
                  _page = widget.repository.page('/blocks', cursor: page.next);
                }),
                child: const Text('Next page'),
              ),
          ],
        );
      },
    ),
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
