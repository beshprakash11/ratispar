import 'package:flutter/material.dart';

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
  late final _catalog = _load();
  bool _saving = false;

  late final _interests = jsonList(
    widget.profile['interests'],
  ).map((entry) => entry['id'] as String).toSet();
  late final _languages = jsonList(
    widget.profile['languages'],
  ).map((entry) => entry['id'] as String).toSet();
  late final _answers = <String, String>{
    for (final entry in jsonList(widget.profile['prompts']))
      entry['promptId'] as String: entry['answer'] as String,
  };

  Future<(List<Json>, List<Json>, List<Json>)> _load() async {
    final responses = await Future.wait([
      for (final path in ['/interests', '/languages', '/profile-prompts'])
        widget.repository.client.request('GET', path),
    ]);
    return (
      jsonList(responses[0]),
      jsonList(responses[1]),
      jsonList(responses[2]),
    );
  }

  Future<void> _save() async {
    setState(() => _saving = true);
    try {
      for (final (path, data) in <(String, Json)>[
        ('interests', {'interestIds': _interests.toList()}),
        ('languages', {'languageIds': _languages.toList()}),
        (
          'prompts',
          {
            'answers': [
              for (final answer in _answers.entries)
                if (answer.value.trim().isNotEmpty)
                  {'promptId': answer.key, 'answer': answer.value.trim()},
            ],
          },
        ),
      ]) {
        await widget.repository.client.request(
          'PUT',
          '/users/me/$path',
          data: data,
        );
      }
      if (mounted) Navigator.pop(context, true);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Widget _choices(String title, List<Json> catalog, Set<String> selected) =>
      ExpansionTile(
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
                    onSelected: _saving
                        ? null
                        : (checked) => setState(() {
                            final id = entry['id'] as String;
                            if (checked) {
                              selected.add(id);
                            } else {
                              selected.remove(id);
                            }
                          }),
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
      future: _catalog,
      builder: (context, snapshot) {
        if (snapshot.hasError) {
          return const EmptyState(
            Icons.error_outline,
            'Profile options are unavailable.',
          );
        }
        final catalog = snapshot.data;
        if (catalog == null)
          return const Center(child: CircularProgressIndicator());
        return ListView(
          padding: const EdgeInsets.all(16),
          children: [
            _choices('Interests', catalog.$1, _interests),
            _choices('Languages', catalog.$2, _languages),
            ExpansionTile(
              title: const Text('Profile prompts'),
              children: [
                for (final prompt in catalog.$3)
                  Padding(
                    padding: const EdgeInsets.only(bottom: 12),
                    child: TextFormField(
                      initialValue: _answers[prompt['id']],
                      enabled: !_saving,
                      decoration: InputDecoration(
                        labelText: prompt['text'] as String,
                      ),
                      onChanged: (value) =>
                          _answers[prompt['id'] as String] = value,
                    ),
                  ),
              ],
            ),
            const SizedBox(height: 16),
            FilledButton(
              onPressed: _saving ? null : _save,
              child: Text(_saving ? 'Saving…' : 'Save profile'),
            ),
          ],
        );
      },
    ),
  );
}
