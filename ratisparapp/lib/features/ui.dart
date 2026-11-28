import 'package:flutter/material.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

const coral = Color(0xfff6a28c);
const ink = Color(0xff1b141d);

void showFailure(BuildContext context, Object error) {
  ScaffoldMessenger.of(context).showSnackBar(
    SnackBar(
      content: Text(
        error is ApiFailure
            ? error.message
            : 'Something went wrong. Try again.',
      ),
    ),
  );
}

void showNotice(BuildContext context, String message) {
  ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(message)));
}

class EmptyState extends StatelessWidget {
  const EmptyState(this.icon, this.message, {this.retry, super.key});

  final IconData icon;
  final String message;
  final VoidCallback? retry;

  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 44, color: coral),
          const SizedBox(height: 16),
          Text(message, textAlign: TextAlign.center),
          if (retry != null)
            TextButton(onPressed: retry, child: const Text('Try again')),
        ],
      ),
    ),
  );
}

class MemberPhoto extends StatefulWidget {
  const MemberPhoto({
    required this.repository,
    required this.mediaId,
    this.fit = BoxFit.cover,
    super.key,
  });

  final ApiRepository repository;
  final String? mediaId;
  final BoxFit fit;

  @override
  State<MemberPhoto> createState() => _MemberPhotoState();
}

class _MemberPhotoState extends State<MemberPhoto> {
  Future<String>? _source;

  void _load() {
    final id = widget.mediaId;
    _source = id == null ? null : widget.repository.mediaUrl(id);
  }

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void didUpdateWidget(MemberPhoto oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.mediaId != widget.mediaId) _load();
  }

  @override
  Widget build(BuildContext context) {
    const placeholder = ColoredBox(
      color: Color(0xff432c43),
      child: Center(
        child: Icon(Icons.person_outline_rounded, size: 60, color: coral),
      ),
    );
    return FutureBuilder(
      future: _source,
      builder: (context, snapshot) {
        final source = snapshot.data;
        if (source == null) return placeholder;
        return Image.network(
          source,
          fit: widget.fit,
          errorBuilder: (_, __, ___) => placeholder,
        );
      },
    );
  }
}

String? primaryPhoto(Json profile) {
  final images = jsonList(
    profile['media'],
  ).where((item) => item['kind'] == 'Image' || item['kind'] == 0);
  for (final image in images) {
    if (image['isPrimary'] == true) return image['mediaId'] as String?;
  }
  return images.firstOrNull?['mediaId'] as String?;
}

String displayName(Json profile) =>
    profile['displayName'] as String? ?? 'Member';

String? mediaIdFromUrl(Object? value) {
  if (value is! String) return null;
  final segments = Uri.tryParse(value)?.pathSegments;
  if (segments == null) return null;
  final index = segments.indexOf('media');
  return index >= 0 && index + 1 < segments.length ? segments[index + 1] : null;
}
