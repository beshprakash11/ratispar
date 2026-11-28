import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

class SessionViewModel {
  SessionViewModel(this.repository);
  final ApiRepository repository;
  final loading = true.obs;
  final busy = false.obs;
  final startupError = RxnString();
  final authenticatorRequired = false.obs;

  Future<void> restore() async {
    loading.value = true;
    startupError.value = null;
    try {
      await repository.restoreSession();
    } on ApiFailure catch (error) {
      if (error.status != 401 && error.status != 403) {
        startupError.value = error.message;
      }
    } catch (_) {
      startupError.value = 'The saved session is unavailable.';
    } finally {
      loading.value = false;
    }
  }

  bool get configured => repository.isConfigured;
  ApiSession? get currentSession => repository.currentSession;

  Future<void> signIn(String login, String password, String? mfa) =>
      _run(() async {
        try {
          await repository.login(login.trim(), password, mfa?.trim());
          authenticatorRequired.value = false;
        } on ApiFailure catch (failure) {
          if (failure.code == 'MFA_REQUIRED') {
            authenticatorRequired.value = true;
          }
          rethrow;
        }
      });

  Future<bool> register({
    required String email,
    required String username,
    required String firstName,
    required String password,
    required DateTime? birthday,
    required String gender,
    required bool termsAccepted,
    required bool sensitiveConsent,
  }) => _run(() {
    if (birthday == null || !termsAccepted) {
      throw const ApiFailure(
        'Enter your date of birth and accept the terms and privacy policy.',
      );
    }
    return repository.register({
      'email': email.trim(),
      'userName': username.trim(),
      'firstName': firstName.trim(),
      'password': password,
      'dateOfBirth': birthday.toIso8601String().split('T').first,
      'gender': gender,
      'acceptedTermsVersion': const String.fromEnvironment(
        'TERMS_VERSION',
        defaultValue: '1.0',
      ),
      'acceptedPrivacyVersion': const String.fromEnvironment(
        'PRIVACY_VERSION',
        defaultValue: '1.0',
      ),
      'consentToSensitiveDataProcessing': sensitiveConsent,
      'consentToMarketing': false,
    });
  });

  Future<void> requestEmail(String action, String email) =>
      _run(() => repository.authAction(action, {'email': email}));

  Future<T> _run<T>(Future<T> Function() action) async {
    if (busy.value) {
      throw const ApiFailure('Please wait for the current request.');
    }
    busy.value = true;
    try {
      return await action();
    } finally {
      busy.value = false;
    }
  }
}
