import 'package:dio/dio.dart';
import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

class VerificationViewModel {
  VerificationViewModel(this._repository);

  final ApiRepository _repository;
  final history = Rxn<List<Json>>();
  final loading = false.obs;
  final error = RxnString();
  final progress = Rxn<double>();
  CancelToken? _cancellation;
  String? _evidence;

  bool get hasEvidence => _evidence != null;

  Future<void> reload() async {
    loading.value = true;
    error.value = null;
    try {
      history.value = await _repository.verificationHistory();
    } catch (failure) {
      error.value = failure.toString();
    } finally {
      loading.value = false;
    }
  }

  void cancel() => _cancellation?.cancel();

  Future<bool> submit(XFile? file) async {
    if (_cancellation != null || (!hasEvidence && file == null)) return false;
    final cancellation = _cancellation = CancelToken();
    progress.value = hasEvidence ? 1 : 0;
    try {
      _evidence ??= await _repository.upload(
        file!,
        'VerificationSelfie',
        cancellation: cancellation,
        progress: (value) => progress.value = value,
      );
      progress.value = 1;
      await _repository.waitForMedia(
        _evidence!,
        cancellation,
        allowPendingModeration: true,
        processingMessage:
            'Your selfie is still processing. Retry submission in a moment.',
      );
      await _repository.submitSelfie(_evidence!, cancellation);
      _evidence = null;
      reload();
      return true;
    } on ApiFailure catch (failure) {
      if (failure.code == 'MEDIA_REJECTED') _evidence = null;
      rethrow;
    } finally {
      _cancellation = null;
      progress.value = null;
    }
  }
}
