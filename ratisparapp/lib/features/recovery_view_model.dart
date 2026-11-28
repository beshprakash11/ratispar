import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

class RecoveryViewModel {
  RecoveryViewModel(this._repository, this._link);
  final ApiRepository _repository;
  final Uri _link;
  final busy = false.obs;
  final done = false.obs;

  bool get verify => _link.path == '/verify-email';

  Future<void> submit(String password) async {
    if (busy.value || done.value) return;
    final query = _link.queryParameters;
    final token = query['token'];
    final identity = query[verify ? 'userId' : 'email'];
    if (token == null ||
        token.isEmpty ||
        identity == null ||
        identity.isEmpty) {
      throw const ApiFailure(
        'This email link is incomplete. Request a new link.',
      );
    }
    if (!verify && password.isEmpty) {
      throw const ApiFailure('Enter a new password.');
    }
    busy.value = true;
    try {
      await _repository.authAction(verify ? 'verify-email' : 'reset-password', {
        'token': token,
        if (verify)
          'userId': identity
        else ...{
          'email': identity,
          'newPassword': password,
        },
      });
      done.value = true;
    } finally {
      busy.value = false;
    }
  }
}
