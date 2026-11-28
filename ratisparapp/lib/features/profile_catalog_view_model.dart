import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

class ProfileCatalogViewModel {
  ProfileCatalogViewModel(this._repository, this._profile);
  final ApiRepository _repository;
  final Json _profile;

  late final catalog = load();
  final saving = false.obs;

  late final interests = jsonList(
    _profile['interests'],
  ).map((entry) => entry['id'] as String).toSet().obs;
  late final languages = jsonList(
    _profile['languages'],
  ).map((entry) => entry['id'] as String).toSet().obs;
  late final answers = <String, String>{
    for (final entry in jsonList(_profile['prompts']))
      entry['promptId'] as String: entry['answer'] as String,
  };

  Future<({List<Json> interests, List<Json> languages, List<Json> prompts})>
  load() async {
    final responses = await Future.wait([
      for (final path in ['/interests', '/languages', '/profile-prompts'])
        _repository.list(path),
    ]);
    return (
      interests: responses[0],
      languages: responses[1],
      prompts: responses[2],
    );
  }

  Future<void> save() async {
    if (saving.value) return;
    saving.value = true;
    try {
      for (final (path, data) in <(String, Json)>[
        ('interests', {'interestIds': interests.toList()}),
        ('languages', {'languageIds': languages.toList()}),
        (
          'prompts',
          {
            'answers': [
              for (final answer in answers.entries)
                if (answer.value.trim().isNotEmpty)
                  {'promptId': answer.key, 'answer': answer.value.trim()},
            ],
          },
        ),
      ]) {
        await _repository.updatePreference('/users/me/$path', data);
      }
    } finally {
      saving.value = false;
    }
  }

  void selectInterest(String id, bool checked) =>
      _select(interests, id, checked);
  void selectLanguage(String id, bool checked) =>
      _select(languages, id, checked);

  void _select(RxSet<String> selected, String id, bool checked) {
    if (checked) {
      selected.add(id);
    } else {
      selected.remove(id);
    }
  }

  void answer(String id, String value) => answers[id] = value;
}
