import 'dart:convert';

import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:http/http.dart' as http;
import 'package:ratispar/repositories/profile_repository.dart';

typedef ProfileNotification = ({String? senderId, String? recipientId});

class NotificationRepository {
  NotificationRepository(this._profiles);

  final ProfileRepository _profiles;

  Future<ProfileNotification?> initialMessage() async {
    final message = await FirebaseMessaging.instance.getInitialMessage();
    return message == null ? null : _readMessage(message);
  }

  Stream<ProfileNotification> get foregroundMessages =>
      FirebaseMessaging.onMessage.map(_readMessage);

  Stream<ProfileNotification> get openedMessages =>
      FirebaseMessaging.onMessageOpenedApp.map(_readMessage);

  ProfileNotification _readMessage(RemoteMessage message) {
    final sender = message.data['senderID'];
    final recipient = message.data['userID'];
    return (
      senderId: sender is String ? sender : null,
      recipientId: recipient is String ? recipient : null,
    );
  }

  Future<void> registerDevice(String userId) async {
    final token = await FirebaseMessaging.instance.getToken();
    await _profiles.update(userId, {'userDeviceToken': token});
  }

  Future<void> send(
    String senderId,
    String recipientId,
    String feature,
    String senderName,
  ) async {
    final token = (await _profiles.read(recipientId))?['userDeviceToken'];
    if (token == null || token == '') return;
    await http.post(
      Uri.parse('https://fcm.googleapis.com/fcm/send'),
      headers: {
        'Content-Type': 'application/json',
        'Authorization': _legacyServerToken,
      },
      body: jsonEncode({
        'notification': {
          'body':
              'You have received a new $feature from $senderName. Click to see.',
          'title': 'New $feature',
        },
        'data': {
          'click_action': 'FLUTTER_NOTIFICATION_CLICK',
          'id': '1',
          'status': 'done',
          'userID': recipientId,
          'senderID': senderId,
        },
        'priority': 'high',
        'to': token,
      }),
    );
  }
}

const _legacyServerToken =
    "key=AAAAdGk6Xc8:APA91bGahsn71HHaJQh-QgD_SVVLoVaa9gcQkCXaDWTT_9UcLBb96-yX_2u3tzzmXIIUeJuCzeayMihWLtuVAR5zve-4UIvDRYvUB2fvc5EyvgMdJaaN5M6XYGqtU7XqrcL-IHg2DHQS";
