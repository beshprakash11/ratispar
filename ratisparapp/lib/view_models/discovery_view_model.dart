import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:get/get.dart';
import 'package:ratispar/models/person.dart';
import 'package:ratispar/repositories/notification_repository.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:url_launcher/url_launcher.dart';

class DiscoveryViewModel {
  DiscoveryViewModel(this._profiles, this._notifications, this.userId);

  final ProfileRepository _profiles;
  final NotificationRepository _notifications;
  final String userId;
  final matches = <Person>[].obs;
  final error = RxnString();
  String? gender;
  String? country;
  String? minimumAge;
  StreamSubscription<List<Person>>? _subscription;
  int _request = 0;

  Future<void> refresh() async {
    final request = ++_request;
    await _subscription?.cancel();
    if (request != _request) return;
    error.value = null;
    _subscription = _profiles
        .watchMatches(
      userId,
      gender: gender,
      country: country,
      minimumAge: int.tryParse(minimumAge ?? ''),
    )
        .listen(matches.assignAll, onError: (Object failure) {
      error.value = failure.toString();
    });
  }

  Future<void> interact(
      String recipient, ProfileInteraction interaction) async {
    try {
      final added =
          await _profiles.recordInteraction(userId, recipient, interaction);
      if (added) {
        final sender = await _profiles.read(userId);
        await _notifications.send(
          userId,
          recipient,
          interaction.name.capitalizeFirst!,
          sender?['name']?.toString() ?? '',
        );
      }
    } catch (failure) {
      error.value = failure.toString();
    }
  }

  Future<bool> openChat(String phone) {
    const message = 'Hi, I found your profile on ratispar.';
    final uri = kIsWeb || defaultTargetPlatform == TargetPlatform.iOS
        ? Uri.https('wa.me', '/$phone', {'text': message})
        : Uri(
            scheme: 'whatsapp',
            host: 'send',
            query:
                'phone=${Uri.encodeComponent(phone)}&text=${Uri.encodeComponent(message)}',
          );
    return launchUrl(uri);
  }

  void dispose() {
    _request++;
    _subscription?.cancel();
  }
}
