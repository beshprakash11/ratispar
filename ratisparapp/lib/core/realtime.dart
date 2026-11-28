import 'dart:async';

import 'package:signalr_netcore/signalr_client.dart';

import 'api_client.dart';

class Realtime {
  Realtime(ApiClient client, String url) {
    connection = HubConnectionBuilder()
        .withUrl(
          url,
          options: HttpConnectionOptions(accessTokenFactory: client.hubToken),
        )
        .withAutomaticReconnect()
        .build();
    for (final event in const [
      'ReceiveMessage',
      'MessageSent',
      'MessageEdited',
      'MessageDeleted',
      'MessageDelivered',
      'MessageRead',
      'ReactionAdded',
      'ReactionRemoved',
      'NewMatch',
      'ReceiveNotification',
      'ConversationUpdated',
      'ConversationClosed',
      'UserTyping',
      'UserStoppedTyping',
    ]) {
      connection.on(event, (arguments) {
        if (!_events.isClosed) _events.add(event);
      });
    }
    connection.onclose(({error}) => _scheduleReconnect());
    connection.onreconnected(({connectionId}) {
      if (!_events.isClosed) _events.add('Reconnected');
    });
  }

  late final HubConnection connection;
  final _events = StreamController<String>.broadcast();
  Stream<String> get events => _events.stream;
  Timer? _retry;
  bool _disposed = false;

  void _scheduleReconnect() {
    if (_disposed || _retry?.isActive == true) return;
    _retry = Timer(const Duration(seconds: 12), start);
  }

  Future<void> start() async {
    if (_disposed || connection.state != HubConnectionState.Disconnected)
      return;
    try {
      await connection.start();
      if (!_disposed) _events.add('Reconnected');
    } catch (_) {
      _scheduleReconnect();
    }
  }

  Future<void> invoke(String method, String conversationId) async {
    if (connection.state != HubConnectionState.Connected) return;
    try {
      await connection.invoke(method, args: [conversationId]);
    } catch (_) {
      // Conversation state is reconciled through REST.
    }
  }

  Future<void> dispose() async {
    _disposed = true;
    _retry?.cancel();
    await connection.stop();
    await _events.close();
  }
}
