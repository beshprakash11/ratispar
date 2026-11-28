import 'dart:async';

import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import '../core/push_device.dart';
import '../core/realtime.dart';
import 'paged_view_model.dart';

sealed class HomeEvent {}

class HomeNotificationReceived extends HomeEvent {}

class HomeConversationOpened extends HomeEvent {
  HomeConversationOpened(this.id);
  final String id;
}

class HomeViewModel {
  HomeViewModel(this._repository);

  final ApiRepository _repository;
  late final realtime = Realtime(_repository.client, _hubUrl);
  late final _push = PushDevice(_repository.client);
  final _events = StreamController<HomeEvent>.broadcast();
  final _subscriptions = <StreamSubscription<void>>[];
  final tab = 0.obs;
  final _read = <String>{}.obs;

  Stream<HomeEvent> get events => _events.stream;

  String get _hubUrl {
    const override = String.fromEnvironment('SIGNALR_HUB_URL');
    return override.isEmpty
        ? _repository.client.resolveUrl('/hubs/chat')
        : override;
  }

  void selectTab(int value) => tab.value = value;

  void start() {
    realtime.start();
    _subscriptions.addAll([
      _push.foreground.stream.listen(
        (_) => _events.add(HomeNotificationReceived()),
      ),
      _push.opened.stream.listen((message) {
        final conversation = message.data['conversationId'];
        if (conversation is String) {
          _events.add(HomeConversationOpened(conversation));
        } else {
          selectTab(3);
        }
      }),
    ]);
    _push.start();
  }

  bool isNotificationRead(Json item) {
    final readLocally = _read.contains(item['id']);
    return readLocally || item['isRead'] == true;
  }

  Future<String?> readNotification(Json item) async {
    final id = item['id'] as String;
    if (!isNotificationRead(item)) {
      await _repository.readNotification(id);
      _read.add(id);
    }
    final data = item['data'];
    return data is Map ? data['conversationId'] as String? : null;
  }

  void dispose() {
    for (final subscription in _subscriptions) {
      unawaited(subscription.cancel());
    }
    unawaited(_events.close());
    _push.dispose();
    realtime.dispose();
  }
}

class LiveFeedViewModel extends PagedViewModel {
  LiveFeedViewModel(super.repository, super.path, this._realtime, this._events);

  final Realtime _realtime;
  final Set<String> _events;
  StreamSubscription<String>? _subscription;
  Timer? _refresh;

  void start() {
    refresh();
    _subscription = _realtime.events.where(_events.contains).listen((_) {
      _refresh?.cancel();
      _refresh = Timer(const Duration(milliseconds: 350), refresh);
    });
  }

  @override
  void dispose() {
    _refresh?.cancel();
    unawaited(_subscription?.cancel());
    super.dispose();
  }
}
