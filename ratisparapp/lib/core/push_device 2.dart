import 'dart:async';

import 'package:firebase_core/firebase_core.dart';
import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:uuid/uuid.dart';

import 'api_client.dart';

class PushDevice {
  PushDevice(this.client);

  final ApiClient client;
  final _subscriptions = <StreamSubscription<dynamic>>[];
  final foreground = StreamController<RemoteMessage>.broadcast();
  final opened = StreamController<RemoteMessage>.broadcast();
  bool _disposed = false;

  Future<void> start() async {
    if (!const bool.fromEnvironment('ENABLE_FCM') ||
        kIsWeb ||
        ![
          TargetPlatform.android,
          TargetPlatform.iOS,
        ].contains(defaultTargetPlatform)) {
      return;
    }
    final userId = client.session.value?.userId;
    try {
      if (Firebase.apps.isEmpty) await Firebase.initializeApp();
      if (_disposed) return;
      final messaging = FirebaseMessaging.instance;
      final permission = await messaging.requestPermission();
      if (_disposed ||
          permission.authorizationStatus == AuthorizationStatus.denied)
        return;
      const storage = FlutterSecureStorage();
      const key = 'ratispar.push.installation';
      final identifier = await storage.read(key: key) ?? const Uuid().v4();
      await storage.write(key: key, value: identifier);

      Future<void> register(String? token) async {
        if (_disposed ||
            token == null ||
            client.session.value?.userId != userId)
          return;
        try {
          final response = jsonObject(
            await client.request(
              'POST',
              '/devices',
              data: {
                'deviceIdentifier': identifier,
                'platform': defaultTargetPlatform == TargetPlatform.android
                    ? 'Android'
                    : 'iOS',
                'pushToken': token,
              },
            ),
          );
          if (!_disposed && client.session.value?.userId == userId) {
            client.pushDeviceId = response['id'] as String?;
          }
        } catch (_) {
          // The notification inbox and SignalR remain available.
        }
      }

      _subscriptions.addAll([
        messaging.onTokenRefresh.listen(register),
        FirebaseMessaging.onMessage.listen(foreground.add),
        FirebaseMessaging.onMessageOpenedApp.listen(opened.add),
      ]);
      final initial = await messaging.getInitialMessage();
      if (!_disposed && initial != null) opened.add(initial);
      await register(await messaging.getToken());
    } catch (_) {
      // Native push requires a matching platform Firebase configuration.
    }
  }

  Future<void> dispose() async {
    _disposed = true;
    for (final subscription in _subscriptions) {
      await subscription.cancel();
    }
    await foreground.close();
    await opened.close();
  }
}
