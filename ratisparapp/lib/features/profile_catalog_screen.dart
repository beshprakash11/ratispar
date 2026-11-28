import 'package:flutter/material.dart';
import 'package:get/get.dart';

import 'profile_catalog_view_model.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';

class ProfileCatalogScreen extends StatefulWidget {
  const ProfileCatalogScreen(this.repository, this.profile, {super.key});

  final ApiRepository repository;
  final Json profile;

  @override
  State<ProfileCatalogScreen> createState() => _ProfileCatalogScreenState();
}

class _ProfileCatalogScreenState extends State<ProfileCatalogScreen> {
  late final _model = ProfileCatalogViewModel(
    widget.repository,
    widget.profile,
  );

  Future<void> _save() async {
    try {
      await _model.save();
      if (mounted) Navigator.pop(context, true);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  Widget _choices(
    String title,
    List<Json> catalog,
    Set<String> selected,
    void Function(String, bool) onSelect,
  ) => ExpansionTile(
    title: Text(title),
    subtitle: Text('${selected.length} selected'),
    children: [
      Padding(
        padding: const EdgeInsets.all(12),
        child: Wrap(
          spacing: 8,
          runSpacing: 8,
          children: [
            for (final entry in catalog)
              FilterChip(
                label: Text(entry['name'] as String),
                selected: selected.contains(entry['id']),
                onSelected: _model.saving.value
                    ? null
                    : (checked) => onSelect(entry['id'] as String, checked),
              ),
          ],
        ),
      ),
    ],
  );

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Make your profile yours')),
    body: FutureBuilder(
      future: _model.catalog,
      builder: (context, snapshot) {
        if (snapshot.hasError) {
          return const EmptyState(
            Icons.error_outline,
            'Profile options are unavailable.',
          );
        }
        final catalog = snapshot.data;
        if (catalog == null) {
          return const Center(child: CircularProgressIndicator());
        }
        return Obx(
          () => ListView(
            padding: const EdgeInsets.all(16),
            children: [
              _choices(
                'Interests',
                catalog.interests,
                _model.interests,
                _model.selectInterest,
              ),
              _choices(
                'Languages',
                catalog.languages,
                _model.languages,
                _model.selectLanguage,
              ),
              ExpansionTile(
                title: const Text('Profile prompts'),
                children: [
                  for (final prompt in catalog.prompts)
                    Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: TextFormField(
                        initialValue: _model.answers[prompt['id']],
                        enabled: !_model.saving.value,
                        decoration: InputDecoration(
                          labelText: prompt['text'] as String,
                        ),
                        onChanged: (value) =>
                            _model.answer(prompt['id'] as String, value),
                      ),
                    ),
                ],
              ),
              const SizedBox(height: 16),
              FilledButton(
                onPressed: _model.saving.value ? null : _save,
                child: Text(_model.saving.value ? 'Saving…' : 'Save profile'),
              ),
            ],
          ),
        );
      },
    ),
  );
}
