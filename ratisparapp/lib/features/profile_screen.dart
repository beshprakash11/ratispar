import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'chat_screen.dart';
import 'ui.dart';
import 'settings_screen.dart';
import 'profile_catalog_screen.dart';

import 'profile_view_model.dart';

class ProfileScreen extends StatefulWidget {
  const ProfileScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  State<ProfileScreen> createState() => _ProfileScreenState();
}

class _ProfileScreenState extends State<ProfileScreen> {
  late final _viewModel = ProfileViewModel(widget.repository);

  @override
  void initState() {
    super.initState();
    _viewModel.load();
  }

  @override
  void dispose() {
    _viewModel.cancel();
    super.dispose();
  }

  Future<void> _edit(Json profile) async {
    final changes = await showDialog<Json>(
      context: context,
      builder: (_) => _EditProfileDialog(profile),
    );
    if (changes == null || !mounted) return;
    try {
      await _viewModel.save(changes);
      if (mounted) showNotice(context, 'Profile updated.');
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _upload(String purpose) async {
    try {
      final type = switch (purpose) {
        'ProfilePhoto' => FileType.image,
        'ProfileVideo' => FileType.video,
        _ => FileType.audio,
      };
      final file = await FilePicker.pickFile(type: type);
      if (file == null || !mounted) return;
      await _viewModel.upload(file.xFile, purpose);
      if (mounted) {
        showNotice(
          context,
          'Media added. It will appear when processing is complete.',
        );
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _pendingMediaAction({required bool discard}) async {
    try {
      if (discard) {
        await _viewModel.discardMedia();
      } else {
        await _viewModel.retryMedia();
        if (mounted) showNotice(context, 'Media added.');
      }
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  Future<void> _mediaAction(Json media, String action) async {
    try {
      final id = media['mediaId'] as String;
      if (action == 'primary') {
        await _viewModel.makePrimary(id);
      } else {
        await _viewModel.remove(id);
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _signOut() async {
    try {
      await _viewModel.signOut();
    } catch (_) {
      if (mounted) showNotice(context, 'Signed out locally.');
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: const Text('Your profile'),
      actions: [
        IconButton(
          onPressed: () => Navigator.of(context).push(
            MaterialPageRoute(
              builder: (_) => SettingsScreen(widget.repository),
            ),
          ),
          icon: const Icon(Icons.settings_outlined),
          tooltip: 'Settings',
        ),
        IconButton(
          onPressed: _signOut,
          icon: const Icon(Icons.logout),
          tooltip: 'Sign out',
        ),
      ],
    ),
    body: Obx(() {
      final profile = _viewModel.profile.value;
      final error = _viewModel.error.value;
      final progress = _viewModel.progress.value;
      final hasPendingMedia = _viewModel.hasPendingMedia;
      final busy = _viewModel.busy.value;
      final media = _viewModel.media.toList();
      if (profile == null) {
        return busy
            ? const Center(child: CircularProgressIndicator())
            : EmptyState(
                Icons.person_outline,
                error ?? 'Your profile is unavailable.',
                retry: _viewModel.load,
              );
      }
      final completion = profile['profileCompletionPercent'] as num? ?? 0;
      return RefreshIndicator(
        onRefresh: _viewModel.load,
        child: ListView(
          padding: EdgeInsets.symmetric(
            horizontal:
                ((MediaQuery.sizeOf(context).width - 720) / 2).clamp(
                  20,
                  double.infinity,
                ),
            vertical: 20,
          ),
          children: [
            Text(
              displayName(profile),
              style: Theme.of(context).textTheme.headlineMedium,
            ),
            const SizedBox(height: 8),
            Text('${completion.round()}% complete'),
            LinearProgressIndicator(value: (completion / 100).clamp(0, 1)),
            if (profile['bio'] case final String bio)
              Padding(
                padding: const EdgeInsets.only(top: 12),
                child: Text(bio),
              ),
            const SizedBox(height: 14),
            Align(
              alignment: Alignment.centerLeft,
              child: FilledButton.icon(
                onPressed: () => _edit(profile),
                icon: const Icon(Icons.edit_outlined),
                label: const Text('Edit profile'),
              ),
            ),
            const SizedBox(height: 16),
            _VisibilityControls(profile: profile, onSave: _viewModel.save),
            const SizedBox(height: 4),
            ListTile(
              contentPadding: EdgeInsets.zero,
              title: const Text('Interests, languages and prompts'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () async {
                final saved = await Navigator.of(context).push<bool>(
                  MaterialPageRoute(
                    builder: (_) =>
                        ProfileCatalogScreen(widget.repository, profile),
                  ),
                );
                if (mounted && saved == true) _viewModel.load();
              },
            ),
            const SizedBox(height: 20),
            Text(
              'Profile media',
              style: Theme.of(context).textTheme.titleLarge,
            ),
            if (error != null) Text(error),
            if (progress != null)
              Row(
                children: [
                  Expanded(
                    child: LinearProgressIndicator(
                      value: progress == 1 ? null : progress,
                    ),
                  ),
                  TextButton(
                    onPressed: _viewModel.cancel,
                    child: const Text('Cancel'),
                  ),
                ],
              ),
            if (hasPendingMedia && progress == null)
              Wrap(
                spacing: 8,
                children: [
                  TextButton(
                    onPressed: () => _pendingMediaAction(discard: false),
                    child: const Text('Retry adding media'),
                  ),
                  TextButton(
                    onPressed: () => _pendingMediaAction(discard: true),
                    child: const Text('Discard pending media'),
                  ),
                ],
              ),
            Wrap(
              spacing: 8,
              children: [
                for (final action in const [
                  ('ProfilePhoto', 'Add photo'),
                  ('ProfileVideo', 'Add video'),
                  ('ProfileVoiceIntro', 'Add audio intro'),
                ])
                  OutlinedButton(
                    onPressed: progress == null && !hasPendingMedia
                        ? () => _upload(action.$1)
                        : null,
                    child: Text(action.$2),
                  ),
              ],
            ),
            for (final item in media)
              ListTile(
                contentPadding: EdgeInsets.zero,
                leading: item['kind'] == 'Image'
                    ? SizedBox(
                        width: 52,
                        height: 52,
                        child: MemberPhoto(
                          repository: widget.repository,
                          mediaId: item['mediaId'] as String?,
                        ),
                      )
                    : const Icon(Icons.perm_media_outlined),
                title: Text(item['kind']?.toString() ?? 'Media'),
                subtitle: item['isPrimary'] == true
                    ? const Text('Primary photo')
                    : null,
                onTap: item['kind'] == 'Video' || item['kind'] == 'Audio'
                    ? () => Navigator.of(context).push(
                        MaterialPageRoute(
                          builder: (_) => MediaPlayer(
                            widget.repository,
                            item['mediaId'] as String,
                            video: item['kind'] == 'Video',
                          ),
                        ),
                      )
                    : null,
                trailing: PopupMenuButton<String>(
                  onSelected: (action) => _mediaAction(item, action),
                  itemBuilder: (_) => [
                    if (item['kind'] == 'Image' && item['isPrimary'] != true)
                      const PopupMenuItem(
                        value: 'primary',
                        child: Text('Set as primary'),
                      ),
                    const PopupMenuItem(value: 'remove', child: Text('Remove')),
                  ],
                ),
              ),
          ],
        ),
      );
    }),
  );
}

class _EditProfileDialog extends StatefulWidget {
  const _EditProfileDialog(this.profile);
  final Json profile;

  @override
  State<_EditProfileDialog> createState() => _EditProfileDialogState();
}

class _EditProfileDialogState extends State<_EditProfileDialog> {
  static const fields = {
    'displayName': 'Display name',
    'bio': 'About you',
    'occupation': 'Occupation',
    'education': 'Education',
  };
  late final _controllers = {
    for (final key in fields.keys)
      key: TextEditingController(text: widget.profile[key]?.toString() ?? ''),
  };

  @override
  void dispose() {
    for (final controller in _controllers.values) {
      controller.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('Edit your profile'),
    content: SingleChildScrollView(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        spacing: 12,
        children: [
          for (final field in fields.entries)
            TextField(
              controller: _controllers[field.key],
              maxLines: field.key == 'bio' ? 3 : 1,
              decoration: InputDecoration(labelText: field.value),
            ),
        ],
      ),
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Cancel'),
      ),
      FilledButton(
        onPressed: () => Navigator.pop(context, {
          for (final entry in _controllers.entries)
            if (entry.value.text.trim() != (widget.profile[entry.key] ?? ''))
              entry.key: entry.value.text.trim(),
        }),
        child: const Text('Save'),
      ),
    ],
  );
}

/// Discovery visibility and incognito toggles, wired to PATCH /users/me.
class _VisibilityControls extends StatelessWidget {
  const _VisibilityControls({required this.profile, required this.onSave});
  final Json profile;
  final Future<void> Function(Json) onSave;

  @override
  Widget build(BuildContext context) {
    final visible =
        (profile['profileVisibility']?.toString() ?? 'Visible') == 'Visible';
    final incognito = profile['isIncognito'] == true;
    Future<void> save(Json changes) async {
      try {
        await onSave(changes);
      } catch (error) {
        if (context.mounted) showFailure(context, error);
      }
    }

    return Card(
      child: Column(
        children: [
          SwitchListTile(
            title: const Text('Show me in Discovery'),
            subtitle: const Text(
              'Turn off to hide your profile from new people.',
            ),
            value: visible,
            onChanged: (value) =>
                save({'profileVisibility': value ? 'Visible' : 'Hidden'}),
          ),
          SwitchListTile(
            title: const Text('Incognito mode'),
            subtitle: const Text(
              'Browse privately — you appear only to people you like. (Premium)',
            ),
            value: incognito,
            onChanged: (value) => save({'isIncognito': value}),
          ),
        ],
      ),
    );
  }
}
