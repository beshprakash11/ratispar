import 'dart:async';

import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';
import 'package:ratispar/repositories/auth_repository.dart';

class AuthViewModel {
  AuthViewModel(this._repository) {
    userId.value = _repository.currentUserId;
    _session = _repository.userIds.listen((_) {
      if (!_registering) userId.value = _repository.currentUserId;
    });
  }

  final AuthRepository _repository;
  final userId = RxnString();
  final busy = false.obs;
  late final StreamSubscription<String?> _session;
  bool _registering = false;

  Future<void> signIn(String email, String password) async {
    if (busy.value) return;
    if (email.isEmpty || password.isEmpty) {
      throw const FormatException('Enter your email and password.');
    }
    busy.value = true;
    try {
      await _repository.signIn(email, password);
    } finally {
      busy.value = false;
    }
  }

  Future<void> signOut() => _repository.signOut();

  Future<void> dispose() => _session.cancel();

  Future<void> register({
    required XFile? imageProfile,
    required String email,
    required String password,
    required Map<String, String> profile,
  }) async {
    if (busy.value) return;
    final age = int.tryParse(profile['age'] ?? '');
    final gender = profile['gender'];
    if (imageProfile == null) {
      throw const FormatException('Select a profile image.');
    }
    if (email.isEmpty ||
        password.isEmpty ||
        age == null ||
        gender == null ||
        profile.values.any((field) => field.isEmpty)) {
      throw const FormatException(
          'Fill out every field and enter a valid age.');
    }
    busy.value = true;
    _registering = true;
    try {
      await _repository.register(
        imageProfile: imageProfile,
        email: email,
        password: password,
        profile: {...profile, 'age': age, 'gender': gender.toLowerCase()},
      );
    } finally {
      _registering = false;
      userId.value = _repository.currentUserId;
      busy.value = false;
    }
  }
}

class RegistrationViewModel {
  final image = Rxn<XFile>();
  bool _picking = false;

  Future<void> pickImage(ImageSource source) async {
    if (_picking) return;
    _picking = true;
    try {
      final selected = await ImagePicker().pickImage(source: source);
      if (selected != null) image.value = selected;
    } finally {
      _picking = false;
    }
  }
}
