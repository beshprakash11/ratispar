import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import '../core/design.dart';
import 'ui.dart';

import 'discovery_view_model.dart';

class DiscoveryScreen extends StatefulWidget {
  const DiscoveryScreen(this.repository, {required this.openChat, super.key});
  final ApiRepository repository;
  final void Function(String, String) openChat;

  @override
  State<DiscoveryScreen> createState() => _DiscoveryScreenState();
}

class _DiscoveryScreenState extends State<DiscoveryScreen> {
  late final _viewModel = DiscoveryViewModel(widget.repository);

  @override
  void initState() {
    super.initState();
    _viewModel.refresh();
  }

  @override
  void dispose() {
    _viewModel.dispose();
    super.dispose();
  }

  Future<void> _filters() async {
    var range = RangeValues(
      _viewModel.minAge.toDouble(),
      _viewModel.maxAge.toDouble(),
    );
    var verified = _viewModel.verified;
    var global = _viewModel.global;
    final save = await showModalBottomSheet<bool>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, update) => SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  'Discovery filters',
                  style: Theme.of(context).textTheme.titleLarge,
                ),
                Text('Ages ${range.start.round()}–${range.end.round()}'),
                RangeSlider(
                  values: range,
                  min: 18,
                  max: 120,
                  divisions: 102,
                  onChanged: (value) => update(() => range = value),
                ),
                SwitchListTile(
                  title: const Text('Verified profiles only'),
                  value: verified,
                  onChanged: (value) => update(() => verified = value),
                ),
                SwitchListTile(
                  title: const Text('Global discovery'),
                  value: global,
                  onChanged: (value) => update(() => global = value),
                ),
                FilledButton(
                  onPressed: () => Navigator.pop(context, true),
                  child: const Text('Apply filters'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    if (mounted && save == true) {
      await _viewModel.filter(
        range.start.round(),
        range.end.round(),
        verified,
        global,
      );
    }
  }

  Future<void> _react(Json entry, String? action) async {
    try {
      final result = await _viewModel.react(entry, action);
      if (mounted && result?['isMatch'] == true) {
        final profile = jsonObject(entry['profile']);
        final name = displayName(profile);
        final chat = await showDialog<bool>(
          context: context,
          builder: (context) => AlertDialog(
            icon: const Icon(Icons.favorite_rounded, color: coral),
            title: const Text('It’s a match!'),
            content: Text('You and $name liked each other.'),
            actions: [
              TextButton(
                onPressed: () => Navigator.pop(context),
                child: const Text('Keep exploring'),
              ),
              FilledButton(
                onPressed: () => Navigator.pop(context, true),
                child: const Text('Say hello'),
              ),
            ],
          ),
        );
        if (mounted && chat == true && result?['conversationId'] is String) {
          widget.openChat(result!['conversationId'] as String, name);
        }
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _shareLocation() async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Share your location?'),
        content: const Text(
          'Allow ratispar to process your device location for discovery. Other members can see approximate distance according to your privacy settings.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Continue'),
          ),
        ],
      ),
    );
    if (!mounted || confirmed != true) return;
    try {
      await _viewModel.shareLocation();
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: const Text('Discover'),
      actions: [
        IconButton(
          onPressed: _filters,
          icon: const Icon(Icons.tune),
          tooltip: 'Discovery filters',
        ),
      ],
    ),
    body: Obx(() {
      final entry = _viewModel.items.firstOrNull;
      final busy = _viewModel.busy.value;
      final locked = _viewModel.reacting.value;
      final error = _viewModel.error.value;
      final needsLocation = _viewModel.errorCode.value == 'LOCATION_REQUIRED';
      final sharingLocation = _viewModel.sharingLocation.value;
      if (entry == null) {
        if (busy || sharingLocation) {
          return const Center(child: CircularProgressIndicator());
        }
        if (needsLocation) {
          return Center(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              spacing: 12,
              children: [
                const Text('Share your location to discover people nearby.'),
                FilledButton(
                  onPressed: _shareLocation,
                  child: const Text('Share location'),
                ),
              ],
            ),
          );
        }
        return EmptyState(
          Icons.explore_outlined,
          error ?? 'You’re all caught up. Try broadening your filters.',
          retry: _viewModel.refresh,
        );
      }
      final profile = jsonObject(entry['profile']);
      final name = displayName(profile);
      final age = profile['age'];
      final location = [
        profile['city'],
        profile['country'],
      ].whereType<String>().join(', ');
      final card = _photoCard(entry, profile, name, age, location, locked);
      final actions = _actionBar(entry, locked);
      if (context.isDesktop) {
        return Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 1120),
            child: Padding(
              padding: const EdgeInsets.all(RSpace.xl),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Expanded(
                    flex: 5,
                    child: Column(
                      children: [
                        Expanded(child: card),
                        const SizedBox(height: RSpace.lg),
                        actions,
                      ],
                    ),
                  ),
                  const SizedBox(width: RSpace.xl),
                  Expanded(
                    flex: 4,
                    child: _aboutPanel(context, profile, name, age, location),
                  ),
                ],
              ),
            ),
          ),
        );
      }
      return Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: Padding(
            padding: const EdgeInsets.fromLTRB(20, 8, 20, 16),
            child: Column(
              children: [
                Expanded(child: card),
                const SizedBox(height: RSpace.lg),
                actions,
              ],
            ),
          ),
        ),
      );
    }),
  );

  Widget _photoCard(
    Json entry,
    Json profile,
    String name,
    Object? age,
    String location,
    bool locked,
  ) => GestureDetector(
    onHorizontalDragEnd: locked
        ? null
        : (details) {
            final speed = details.primaryVelocity ?? 0;
            if (speed.abs() > 250) {
              _react(entry, speed > 0 ? null : 'pass');
            }
          },
    onTap: () async {
      final blocked = await Navigator.of(context).push<bool>(
        MaterialPageRoute(
          builder: (_) =>
              MemberDetails(widget.repository, profile['id'] as String),
        ),
      );
      if (blocked == true && mounted) _viewModel.hideMember(entry);
    },
    child: ClipRRect(
      borderRadius: BorderRadius.circular(RRadius.xl),
      child: Stack(
        fit: StackFit.expand,
        children: [
          MemberPhoto(
            repository: widget.repository,
            mediaId: primaryPhoto(profile),
          ),
          const DecoratedBox(
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: [Colors.transparent, Color(0xe6161019)],
                stops: [.35, 1],
              ),
            ),
          ),
          Positioned(
            left: 24,
            right: 24,
            bottom: 24,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  age == null ? name : '$name, $age',
                  style: Theme.of(context).textTheme.headlineMedium?.copyWith(
                    color: Colors.white,
                    fontWeight: FontWeight.w700,
                  ),
                ),
                if (location.isNotEmpty)
                  Text(
                    location,
                    style: const TextStyle(color: Colors.white70),
                  ),
                if (profile['bio'] case final String bio)
                  Padding(
                    padding: const EdgeInsets.only(top: 8),
                    child: Text(
                      bio,
                      maxLines: 3,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(color: Colors.white70),
                    ),
                  ),
              ],
            ),
          ),
        ],
      ),
    ),
  );

  Widget _actionBar(Json entry, bool locked) => Row(
    mainAxisAlignment: MainAxisAlignment.center,
    children: [
      _CircleAction(
        icon: Icons.close_rounded,
        color: Colors.redAccent,
        tooltip: 'Pass',
        size: 60,
        onTap: locked ? null : () => _react(entry, 'pass'),
      ),
      const SizedBox(width: RSpace.xl),
      _CircleAction(
        icon: Icons.star_rounded,
        color: const Color(0xff7DA8FF),
        tooltip: 'Super like',
        size: 52,
        onTap: locked ? null : () => _react(entry, 'super'),
      ),
      const SizedBox(width: RSpace.xl),
      _CircleAction(
        icon: Icons.favorite_rounded,
        color: Theme.of(context).colorScheme.primary,
        tooltip: 'Like',
        size: 60,
        onTap: locked ? null : () => _react(entry, null),
      ),
    ],
  );

  Widget _aboutPanel(
    BuildContext context,
    Json profile,
    String name,
    Object? age,
    String location,
  ) {
    final text = Theme.of(context).textTheme;
    final interestsRaw = profile['interests'];
    final interests = interestsRaw is List ? interestsRaw : const [];
    final prompts = jsonList(profile['prompts']);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(RSpace.xl),
        child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                age == null ? name : '$name, $age',
                style: text.headlineSmall?.copyWith(fontWeight: FontWeight.w700),
              ),
              if (location.isNotEmpty) ...[
                const SizedBox(height: RSpace.xs),
                Row(
                  children: [
                    const Icon(Icons.place_outlined, size: 18),
                    const SizedBox(width: 4),
                    Flexible(child: Text(location)),
                  ],
                ),
              ],
              if (profile['bio'] case final String bio) ...[
                const SizedBox(height: RSpace.lg),
                Text(bio),
              ],
              for (final key in const ['occupation', 'education'])
                if (profile[key] case final String value) ...[
                  const SizedBox(height: RSpace.sm),
                  Row(
                    children: [
                      Icon(
                        key == 'occupation'
                            ? Icons.work_outline
                            : Icons.school_outlined,
                        size: 18,
                      ),
                      const SizedBox(width: 6),
                      Flexible(child: Text(value)),
                    ],
                  ),
                ],
              if (interests.isNotEmpty) ...[
                const SizedBox(height: RSpace.lg),
                Text('Interests', style: text.labelLarge),
                const SizedBox(height: RSpace.sm),
                Wrap(
                  spacing: RSpace.sm,
                  runSpacing: RSpace.sm,
                  children: [
                    for (final interest in interests)
                      Chip(
                        label: Text(
                          interest is Map
                              ? (interest['name']?.toString() ??
                                    interest['interest']?.toString() ??
                                    '')
                              : interest.toString(),
                        ),
                      ),
                  ],
                ),
              ],
              for (final prompt in prompts) ...[
                const SizedBox(height: RSpace.lg),
                Text(
                  prompt['prompt']?.toString() ?? '',
                  style: text.labelMedium,
                ),
                const SizedBox(height: RSpace.xs),
                Text(prompt['answer']?.toString() ?? '', style: text.bodyLarge),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class MemberDetails extends StatefulWidget {
  const MemberDetails(this.repository, this.userId, {super.key});
  final ApiRepository repository;
  final String userId;

  @override
  State<MemberDetails> createState() => _MemberDetailsState();
}

class _MemberDetailsState extends State<MemberDetails> {
  late final _model = MemberDetailsViewModel(widget.repository, widget.userId);

  @override
  void initState() {
    super.initState();
    _model.load();
  }

  Future<void> _safety(bool block) async {
    const reasons = {
      'FakeProfile': 'Fake profile',
      'Harassment': 'Harassment',
      'Spam': 'Spam',
      'Scam': 'Scam',
      'Underage': 'Underage',
      'Other': 'Other',
    };
    final result = await showDialog<String>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(
          block ? 'Block this member?' : 'Why are you reporting this member?',
        ),
        content: block
            ? const Text('You will no longer be able to contact each other.')
            : Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  for (final reason in reasons.entries)
                    ListTile(
                      title: Text(reason.value),
                      onTap: () => Navigator.pop(context, reason.key),
                    ),
                ],
              ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Cancel'),
          ),
          if (block)
            FilledButton(
              onPressed: () => Navigator.pop(context, 'block'),
              child: const Text('Block'),
            ),
        ],
      ),
    );
    if (result == null || !mounted) return;
    try {
      if (block) {
        await _model.block();
        if (mounted) Navigator.pop(context, true);
      } else {
        await _model.report(result);
        if (mounted) showNotice(context, 'Report submitted.');
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: const Text('Profile'),
      actions: [
        PopupMenuButton<bool>(
          onSelected: _safety,
          itemBuilder: (_) => const [
            PopupMenuItem(value: false, child: Text('Report')),
            PopupMenuItem(value: true, child: Text('Block')),
          ],
        ),
      ],
    ),
    body: Obx(() {
      if (_model.error.value != null) {
        return const EmptyState(
          Icons.person_off_outlined,
          'This profile is unavailable.',
        );
      }
      final profile = _model.profile.value;
      if (profile == null) {
        return const Center(child: CircularProgressIndicator());
      }
      return ListView(
        padding: const EdgeInsets.all(20),
        children: [
          SizedBox(
            height: 360,
            child: ClipRRect(
              borderRadius: BorderRadius.circular(28),
              child: MemberPhoto(
                repository: widget.repository,
                mediaId: primaryPhoto(profile),
              ),
            ),
          ),
          const SizedBox(height: 18),
          Text(
            displayName(profile),
            style: Theme.of(context).textTheme.headlineMedium,
          ),
          if (profile['bio'] case final String bio) Text(bio),
          for (final key in ['occupation', 'education', 'city', 'country'])
            if (profile[key] case final String value) Text(value),
          for (final prompt in jsonList(profile['prompts']))
            ListTile(
              contentPadding: EdgeInsets.zero,
              title: Text(prompt['prompt']?.toString() ?? ''),
              subtitle: Text(prompt['answer']?.toString() ?? ''),
            ),
        ],
      );
    }),
  );
}

/// Round action button used by the discovery deck.
class _CircleAction extends StatelessWidget {
  const _CircleAction({
    required this.icon,
    required this.color,
    required this.tooltip,
    required this.onTap,
    this.size = 56,
  });
  final IconData icon;
  final Color color;
  final String tooltip;
  final VoidCallback? onTap;
  final double size;

  @override
  Widget build(BuildContext context) {
    final enabled = onTap != null;
    return Tooltip(
      message: tooltip,
      child: Material(
        shape: const CircleBorder(),
        color: Theme.of(context).colorScheme.surface,
        elevation: enabled ? 2 : 0,
        child: InkWell(
          customBorder: const CircleBorder(),
          onTap: onTap,
          child: SizedBox(
            width: size,
            height: size,
            child: Icon(
              icon,
              color: enabled ? color : Theme.of(context).disabledColor,
              size: size * .5,
            ),
          ),
        ),
      ),
    );
  }
}
