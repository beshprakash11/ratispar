import 'dart:async';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:geolocator/geolocator.dart';
import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'paged_view_model.dart';

class DiscoveryViewModel extends PagedViewModel {
  DiscoveryViewModel(ApiRepository repository)
    : super(repository, '/discovery/recommended');

  final reacting = false.obs;
  final sharingLocation = false.obs;
  bool _disposed = false;

  Future<void> shareLocation() async {
    if (_disposed || sharingLocation.value) return;
    sharingLocation.value = true;
    try {
      if (!kIsWeb) {
        var permission = await Geolocator.checkPermission();
        if (permission == LocationPermission.denied) {
          permission = await Geolocator.requestPermission();
        }
        if (permission == LocationPermission.denied ||
            permission == LocationPermission.deniedForever) {
          throw const PermissionDeniedException(
            'Location permission was declined.',
          );
        }
      }
      final position = await Geolocator.getCurrentPosition(
        locationSettings: const LocationSettings(
          accuracy: LocationAccuracy.low,
          timeLimit: Duration(seconds: 20),
        ),
      );
      if (_disposed) return;
      await repository.setLocationConsent(true);
      if (_disposed) return;
      await repository.updateLocation(position.latitude, position.longitude);
      if (!_disposed) await refresh();
    } on PermissionDeniedException {
      throw const ApiFailure(
        'Allow location access in your device or browser settings and try again.',
      );
    } on LocationServiceDisabledException {
      throw const ApiFailure('Turn on location services and try again.');
    } on TimeoutException {
      throw const ApiFailure(
        'Your location could not be determined in time. Try again.',
      );
    } finally {
      sharingLocation.value = false;
    }
  }

  @override
  void dispose() {
    _disposed = true;
    super.dispose();
  }

  int minAge = 18;
  int maxAge = 75;
  bool verified = false;
  bool global = false;

  Future<void> filter(
    int minimumAge,
    int maximumAge,
    bool verifiedOnly,
    bool globalDiscovery,
  ) {
    minAge = minimumAge;
    maxAge = maximumAge;
    verified = verifiedOnly;
    global = globalDiscovery;
    items.clear();
    return refresh(
      filters: {
        'minAge': minAge,
        'maxAge': maxAge,
        'verifiedOnly': verified,
        'global': global,
      },
    );
  }

  void hideMember(Json entry) {
    if (items.remove(entry) && items.length < 3 && hasMore.value) more();
  }

  Future<Json?> react(Json entry, String? action) async {
    if (reacting.value || !items.contains(entry)) return null;
    reacting.value = true;
    try {
      final id = jsonObject(entry['profile'])['id'] as String;
      final response = await repository.react(id, action);
      if (!_disposed) hideMember(entry);
      return response;
    } finally {
      reacting.value = false;
    }
  }
}

class MemberDetailsViewModel {
  MemberDetailsViewModel(this._repository, this._id);
  final ApiRepository _repository;
  final String _id;
  final profile = Rxn<Json>();
  final loading = false.obs;
  final error = RxnString();

  Future<void> load() async {
    loading.value = true;
    error.value = null;
    try {
      profile.value = await _repository.member(_id);
    } catch (failure) {
      error.value = failure.toString();
    } finally {
      loading.value = false;
    }
  }

  Future<void> block() => _repository.block(_id);
  Future<void> report(String reason) => _repository.report(_id, reason);
}
