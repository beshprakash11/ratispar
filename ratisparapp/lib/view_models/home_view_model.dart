import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:get/get.dart';
import 'package:ratispar/repositories/notification_repository.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/view_models/discovery_view_model.dart';

class HomeViewModel {
  HomeViewModel(this.userId, this._profiles, this._notifications)
      : discovery = DiscoveryViewModel(_profiles, _notifications, userId);

  final String userId;
  final ProfileRepository _profiles;
  final NotificationRepository _notifications;
  final DiscoveryViewModel discovery;
  final selectedTab = 0.obs;
  final _subscriptions = <StreamSubscription<ProfileNotification>>[];
  bool _disposed = false;

  void start(void Function(String, Map<String, dynamic>) onNotification) {
    discovery.refresh();

    Future<void> receive(ProfileNotification message) async {
      final senderId = message.senderId;
      if (_disposed || senderId == null || message.recipientId != userId) {
        return;
      }
      try {
        final profile = await _profiles.read(senderId);
        if (!_disposed && profile != null) onNotification(senderId, profile);
      } catch (failure) {
        debugPrint('Profile notification could not be loaded: $failure');
      }
    }

    _subscriptions.addAll([
      _notifications.foregroundMessages.listen(receive),
      _notifications.openedMessages.listen(receive),
    ]);
    _initializeNotifications(receive);
  }

  Future<void> _initializeNotifications(
    Future<void> Function(ProfileNotification) receive,
  ) async {
    try {
      final initial = await _notifications.initialMessage();
      if (initial != null) await receive(initial);
      if (!_disposed) await _notifications.registerDevice(userId);
    } catch (failure) {
      debugPrint('Profile notifications could not be initialized: $failure');
    }
  }

  void dispose() {
    _disposed = true;
    discovery.dispose();
    for (final subscription in _subscriptions) {
      subscription.cancel();
    }
  }
}
