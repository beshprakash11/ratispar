import 'dart:async';

import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import '../core/realtime.dart';
import 'chat_screen.dart';
import 'discovery_screen.dart';
import 'home_view_model.dart';
import 'profile_screen.dart';
import 'ui.dart';

class HomeScreen extends StatefulWidget {
  const HomeScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  late final _model = HomeViewModel(widget.repository);
  StreamSubscription<HomeEvent>? _events;

  @override
  void initState() {
    super.initState();
    _events = _model.events.listen((event) {
      if (!mounted) return;
      switch (event) {
        case HomeNotificationReceived():
          showNotice(context, 'You have a new notification.');
        case HomeConversationOpened(:final id):
          _openChat(id, 'Conversation');
      }
    });
    _model.start();
  }

  @override
  void dispose() {
    _events?.cancel();
    _model.dispose();
    super.dispose();
  }

  void _openChat(String id, String name) {
    Navigator.of(context).push(
      MaterialPageRoute(
        builder: (_) =>
            ChatScreen(widget.repository, _model.realtime, id, name),
      ),
    );
  }

  void _likes() {
    Navigator.of(context).push(
      MaterialPageRoute(
        builder: (context) {
          Widget feed(String path, String title) => _ListScreen(
            widget.repository,
            _model.realtime,
            title: title,
            path: path,
            events: const {'ReceiveNotification', 'NewMatch'},
            empty: 'No likes in this list yet.',
            item: (item) {
              final raw = item['profile'];
              if (raw is! Map) {
                return const ListTile(
                  leading: Icon(Icons.lock_outline),
                  title: Text('Profile unavailable for your plan'),
                );
              }
              final profile = jsonObject(raw);
              return _member(
                profile,
                tap: () => Navigator.of(context).push(
                  MaterialPageRoute(
                    builder: (_) => MemberDetails(
                      widget.repository,
                      item['userId'] as String,
                    ),
                  ),
                ),
              );
            },
          );
          return DefaultTabController(
            length: 2,
            child: Scaffold(
              appBar: AppBar(
                title: const Text('Likes'),
                bottom: const TabBar(
                  tabs: [
                    Tab(text: 'Received'),
                    Tab(text: 'Sent'),
                  ],
                ),
              ),
              body: TabBarView(
                children: [
                  feed('/likes/received', 'Received'),
                  feed('/likes/sent', 'Sent'),
                ],
              ),
            ),
          );
        },
      ),
    );
  }

  Widget _member(Json profile, {String? subtitle, VoidCallback? tap}) =>
      ListTile(
        leading: ClipOval(
          child: SizedBox(
            width: 54,
            height: 54,
            child: MemberPhoto(
              repository: widget.repository,
              mediaId:
                  primaryPhoto(profile) ?? mediaIdFromUrl(profile['photoUrl']),
            ),
          ),
        ),
        title: Text(displayName(profile)),
        subtitle: subtitle == null
            ? null
            : Text(subtitle, maxLines: 1, overflow: TextOverflow.ellipsis),
        trailing: const Icon(Icons.chevron_right),
        onTap: tap,
      );

  @override
  Widget build(BuildContext context) => Obx(() {
    final tab = _model.tab.value;
    final page = switch (tab) {
      0 => DiscoveryScreen(widget.repository, openChat: _openChat),
      1 => _ListScreen(
        widget.repository,
        _model.realtime,
        title: 'Matches',
        actions: [
          IconButton(
            onPressed: _likes,
            tooltip: 'Likes',
            icon: const Icon(Icons.favorite),
          ),
        ],
        path: '/matches',
        events: const {'NewMatch', 'Reconnected'},
        empty: 'When you both like each other, your match will appear here.',
        item: (item) {
          final profile = jsonObject(item['otherUser']);
          return _member(
            profile,
            tap: () => _openChat(
              item['conversationId'] as String,
              displayName(profile),
            ),
          );
        },
      ),
      2 => _ListScreen(
        widget.repository,
        _model.realtime,
        title: 'Messages',
        path: '/conversations',
        events: const {
          'ReceiveMessage',
          'MessageSent',
          'ConversationUpdated',
          'NewMatch',
          'Reconnected',
        },
        empty: 'No conversations yet.',
        item: (item) {
          final profile = jsonObject(item['otherUser']);
          final last = item['lastMessage'];
          final unread = item['unreadCount'] as int? ?? 0;
          return _member(
            profile,
            subtitle: unread > 0
                ? '$unread unread'
                : last is Map
                ? last['content'] as String? ?? 'Attachment'
                : 'Start a conversation',
            tap: () => _openChat(item['id'] as String, displayName(profile)),
          );
        },
      ),
      3 => _ListScreen(
        widget.repository,
        _model.realtime,
        title: 'Notifications',
        path: '/notifications',
        events: const {'ReceiveNotification', 'Reconnected'},
        empty: 'No notifications yet.',
        item: (item) => Obx(
          () => ListTile(
            leading: Icon(
              _model.isNotificationRead(item)
                  ? Icons.notifications_none
                  : Icons.notifications_active,
              color: coral,
            ),
            title: Text(item['title']?.toString() ?? 'Notification'),
            subtitle: Text(item['message']?.toString() ?? ''),
            onTap: () async {
              try {
                final conversation = await _model.readNotification(item);
                if (mounted && conversation != null) {
                  _openChat(conversation, 'Conversation');
                } else if (mounted) {
                  showNotice(this.context, 'Marked as read.');
                }
              } catch (error) {
                if (mounted) showFailure(this.context, error);
              }
            },
          ),
        ),
      ),
      _ => ProfileScreen(widget.repository),
    };
    return Scaffold(
      body: KeyedSubtree(key: ValueKey(tab), child: page),
      bottomNavigationBar: NavigationBar(
        selectedIndex: tab,
        onDestinationSelected: _model.selectTab,
        destinations: const [
          NavigationDestination(
            icon: Icon(Icons.explore_outlined),
            label: 'Discover',
          ),
          NavigationDestination(
            icon: Icon(Icons.favorite_border),
            label: 'Matches',
          ),
          NavigationDestination(
            icon: Icon(Icons.chat_bubble_outline),
            label: 'Messages',
          ),
          NavigationDestination(
            icon: Icon(Icons.notifications_none),
            label: 'Alerts',
          ),
          NavigationDestination(
            icon: Icon(Icons.person_outline),
            label: 'Profile',
          ),
        ],
      ),
    );
  });
}

class _ListScreen extends StatefulWidget {
  const _ListScreen(
    this.repository,
    this.realtime, {
    required this.title,
    required this.path,
    required this.events,
    required this.empty,
    required this.item,
    this.actions = const [],
  });
  final ApiRepository repository;
  final Realtime realtime;
  final String title;
  final String path;
  final Set<String> events;
  final String empty;
  final Widget Function(Json) item;
  final List<Widget> actions;

  @override
  State<_ListScreen> createState() => _ListScreenState();
}

class _ListScreenState extends State<_ListScreen> {
  late final _model = LiveFeedViewModel(
    widget.repository,
    widget.path,
    widget.realtime,
    widget.events,
  );

  @override
  void initState() {
    super.initState();
    _model.start();
  }

  @override
  void dispose() {
    _model.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(widget.title),
      actions: [
        ...widget.actions,
        IconButton(
          onPressed: _model.refresh,
          icon: const Icon(Icons.refresh),
          tooltip: 'Refresh',
        ),
      ],
    ),
    body: Obx(() {
      final items = _model.items.toList();
      final more = _model.hasMore.value;
      final busy = _model.busy.value;
      final error = _model.error.value;
      if (items.isEmpty) {
        if (busy) return const Center(child: CircularProgressIndicator());
        return EmptyState(
          Icons.inbox_outlined,
          error ?? widget.empty,
          retry: error == null ? null : _model.refresh,
        );
      }
      return RefreshIndicator(
        onRefresh: _model.refresh,
        child: ListView.builder(
          physics: const AlwaysScrollableScrollPhysics(),
          itemCount: items.length + (more || error != null ? 1 : 0),
          itemBuilder: (context, index) {
            if (index < items.length) return widget.item(items[index]);
            return TextButton(
              onPressed: busy ? null : (more ? _model.more : _model.refresh),
              child: Text(error == null ? 'Load more' : '$error Try again'),
            );
          },
        ),
      );
    }),
  );
}
