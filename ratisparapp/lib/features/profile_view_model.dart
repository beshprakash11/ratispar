import 'package:dio/dio.dart';
import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

class ProfileViewModel {
  ProfileViewModel(this.repository);
  final ApiRepository repository;
  final profile = Rxn<Json>();
  final media = <Json>[].obs;
  final error = RxnString();
  final busy = false.obs;
  final progress = Rxn<double>();
  CancelToken? _cancel;
  final _unattached = RxnString();
  bool get hasPendingMedia => _unattached.value != null;

  Future<void> signOut() => repository.signOut();

  Future<void> load() async {
    if (busy.value) return;
    busy.value = true;
    error.value = null;
    try {
      _setProfile(await repository.myProfile());
    } catch (failure) {
      error.value = failure is ApiFailure
          ? failure.message
          : 'Your profile could not be loaded.';
    } finally {
      busy.value = false;
    }
  }

  Future<void> save(Json fields) async {
    _setProfile(await repository.saveProfile(fields));
  }

  void _setProfile(Json value) {
    profile.value = value;
    media.assignAll(jsonList(value['media']));
  }

  Future<void> upload(XFile file, String purpose) => _attach(file, purpose);
  Future<void> retryMedia() => _attach();

  Future<void> _attach([XFile? file, String? purpose]) async {
    if (progress.value != null) return;
    if (hasPendingMedia && file != null) {
      throw const ApiFailure(
        'Finish adding the pending media before choosing another file.',
      );
    }
    if (!hasPendingMedia && file == null) return;
    final cancel = _cancel = CancelToken();
    progress.value = hasPendingMedia ? 1 : 0;
    try {
      _unattached.value ??= await repository.upload(
        file!,
        purpose!,
        progress: (value) => progress.value = value,
        cancellation: cancel,
      );
      final mediaId = _unattached.value!;
      media.assignAll(await repository.attachProfileMedia(mediaId, cancel));
      _unattached.value = null;
    } finally {
      _cancel = null;
      progress.value = null;
    }
  }

  Future<void> discardMedia() async {
    final id = _unattached.value;
    if (progress.value != null || id == null) return;
    progress.value = 1;
    try {
      await repository.deleteMedia(id);
      _unattached.value = null;
      await load();
    } finally {
      progress.value = null;
    }
  }

  void cancel() => _cancel?.cancel();

  Future<void> remove(String id) async {
    await repository.removeProfileMedia(id);
    media.removeWhere((entry) => entry['mediaId'] == id);
  }

  Future<void> makePrimary(String id) async =>
      media.assignAll(await repository.makePrimaryProfileMedia(id));
}
