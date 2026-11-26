import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';
import 'package:ratispar/repositories/profile_repository.dart';

class ProfileViewModel {
  ProfileViewModel(this._repository, this.userId);

  final ProfileRepository _repository;
  final String userId;
  final fields = <String, dynamic>{}.obs;
  final error = RxnString();
  int _request = 0;

  Future<Map<String, dynamic>?> load() async {
    final request = ++_request;
    error.value = null;
    try {
      final profile = await _repository.read(userId);
      if (request != _request) return null;
      fields.assignAll(profile ?? {});
      return profile;
    } catch (failure) {
      if (request == _request) error.value = failure.toString();
      return null;
    }
  }

  void dispose() => _request++;
}

class EditProfileViewModel extends ProfileViewModel {
  EditProfileViewModel(super.repository, super.userId);

  static const photoCount = 5;
  final photos = <XFile>[].obs;
  final editing = false.obs;
  final saving = false.obs;
  final Map<int, String> _uploaded = {};
  bool _picking = false;

  Future<void> choosePhoto() async {
    if (photos.length >= photoCount || _picking || editing.value) return;
    _picking = true;
    try {
      final image = await ImagePicker().pickImage(source: ImageSource.gallery);
      if (image != null) photos.add(image);
    } finally {
      _picking = false;
    }
  }

  bool edit() {
    if (photos.length != photoCount) return false;
    editing.value = true;
    return true;
  }

  Future<void> save(Map<String, String> form) async {
    if (saving.value) return;
    final age = int.tryParse(form['age'] ?? '');
    if (form.values.any((value) => value.isEmpty) || age == null) {
      throw const FormatException(
          'Fill out every field and enter a valid age.');
    }
    if (photos.length != photoCount) {
      throw const FormatException('Choose five profile photos.');
    }
    saving.value = true;
    try {
      for (var index = 0; index < photos.length; index++) {
        _uploaded[index] ??=
            await _repository.uploadPhoto(userId, index, photos[index]);
      }
      await _repository.update(userId, {
        ...form,
        'age': age,
        'gender': form['gender']!.toLowerCase(),
        for (final entry in _uploaded.entries)
          'urlImage${entry.key + 1}': entry.value,
      });
    } finally {
      saving.value = false;
    }
  }
}
