import 'package:get/get.dart';
import 'package:ratispar/repositories/profile_repository.dart';

class ActivityViewModel {
  ActivityViewModel(this._repository, this.userId, this.interaction);

  final ProfileRepository _repository;
  final String userId;
  final ProfileInteraction interaction;
  final isSent = true.obs;
  final profiles = <Map<String, dynamic>>[].obs;
  final loading = false.obs;
  final error = RxnString();
  int _request = 0;

  Future<void> select({required bool sent}) async {
    final request = ++_request;
    isSent.value = sent;
    profiles.clear();
    loading.value = true;
    error.value = null;
    try {
      final result =
          await _repository.interactions(userId, interaction, sent: sent);
      if (request == _request) profiles.assignAll(result);
    } catch (failure) {
      if (request == _request) error.value = failure.toString();
    } finally {
      if (request == _request) loading.value = false;
    }
  }

  void dispose() => _request++;
}
