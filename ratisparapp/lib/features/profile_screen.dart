import 'package:dio/dio.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'chat_screen.dart';
import 'ui.dart';
import 'settings_screen.dart';
import 'profile_catalog_screen.dart';

class ProfileViewModel {
  ProfileViewModel(this.repository);
  final ApiRepository repository;
  final profile = Rxn<Json>();
  final media = <Json>[].obs;
  final error = RxnString();
  final busy = false.obs;
  final progress = Rxn<double>();
  CancelToken? _cancel;
  String? _unattached;

  Future<void> load() async {
    busy.value = true;
    error.value = null;
    try {
      profile.value = await repository.object('/users/me');
      media.assignAll(
        jsonList(await repository.client.request('GET', '/users/me/media')),
      );
    } catch (failure) {
      error.value = failure is ApiFailure
          ? failure.message
          : 'Your profile could not be loaded.';
    } finally {
      busy.value = false;
    }
  }

  Future<void> save(Json fields) async {
    profile.value = jsonObject(
      await repository.client.request('PATCH', '/users/me', data: fields),
    );
  }

  Future<void> upload(PlatformFile file, String purpose) async {
    if (progress.value != null) return;
    final cancel = _cancel = CancelToken();
    progress.value = 0;
    try {
      _unattached ??= await repository.upload(
        file.xFile,
        purpose,
        progress: (value) => progress.value = value,
        cancellation: cancel,
      );
      media.assignAll(
        jsonList(
          await repository.client.request(
            'POST',
            '/users/me/media',
            data: {'mediaId': _unattached, 'setPrimary': false},
            cancelToken: cancel,
          ),
        ),
      );
      _unattached = null;
    } finally {
      _cancel = null;
      progress.value = null;
    }
  }

  void cancel() => _cancel?.cancel();

  Future<void> remove(String id) async {
    await repository.client.request('DELETE', '/users/me/media/$id');
    media.removeWhere((entry) => entry['mediaId'] == id);
  }

  Future<void> makePrimary(String id) async => media.assignAll(
    jsonList(
      await repository.client.request('PATCH', '/users/me/media/$id/primary'),
    ),
  );
}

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
      await _viewModel.upload(file, purpose);
      if (mounted)
        showNotice(
          context,
          'Media added. It will appear when processing is complete.',
        );
    } catch (error) {
      if (mounted) showFailure(context, error);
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
      await widget.repository.client.signOut();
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
          padding: const EdgeInsets.all(20),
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
            Wrap(
              spacing: 8,
              children: [
                for (final action in const [
                  ('ProfilePhoto', 'Add photo'),
                  ('ProfileVideo', 'Add video'),
                  ('ProfileVoiceIntro', 'Add audio intro'),
                ])
                  OutlinedButton(
                    onPressed: progress == null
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
