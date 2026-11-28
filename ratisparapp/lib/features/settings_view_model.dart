import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'paged_view_model.dart';

class SettingsViewModel {
  SettingsViewModel(this._repository);
  final ApiRepository _repository;

  Future<void> deleteAccount(String password) =>
      _repository.deleteAccount(password);
}

enum PreferenceSection {
  discovery('/preferences'),
  profilePrivacy('/users/me/settings'),
  consents('/users/me/consents'),
  notifications('/notifications/preferences');

  const PreferenceSection(this.path);
  final String path;
}

class PreferenceViewModel {
  PreferenceViewModel(this._repository, this.section);
  final ApiRepository _repository;
  final PreferenceSection section;
  final values = Rxn<Json>();
  final error = Rxn<Object>();
  final saving = false.obs;
  Json _changes = {};

  Future<void> load() async {
    error.value = null;
    try {
      values.value = section == PreferenceSection.consents
          ? await _repository.consents()
          : await _repository.object(section.path);
      _changes = {};
    } catch (failure) {
      error.value = failure;
    }
  }

  void update(Json changes) {
    final current = values.value;
    if (current != null && !saving.value) {
      _changes.addAll(changes);
      values.value = {...current, ...changes};
    }
  }

  Future<void> save() async {
    final current = values.value;
    if (saving.value || current == null) return;
    saving.value = true;
    try {
      final payload = section == PreferenceSection.consents
          ? _changes
          : current;
      if (payload.isNotEmpty) {
        await _repository.updatePreference(section.path, payload);
      }
    } finally {
      saving.value = false;
    }
  }
}

class BlockedMembersViewModel extends PagedViewModel {
  BlockedMembersViewModel(ApiRepository repository)
    : super(repository, '/blocks');

  final unblocking = false.obs;

  Future<void> unblock(String id) async {
    if (unblocking.value) return;
    unblocking.value = true;
    try {
      await repository.unblock(id);
      items.removeWhere((item) => item['userId'] == id);
      if (items.isEmpty) await refresh();
    } finally {
      unblocking.value = false;
    }
  }
}
