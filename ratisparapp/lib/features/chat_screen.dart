import 'dart:async';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:just_audio/just_audio.dart';
import 'package:video_player/video_player.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import '../core/realtime.dart';
import '../core/design.dart';
import 'ui.dart';

import 'chat_view_model.dart';
import 'media_player_view_model.dart';

class ChatScreen extends StatefulWidget {
  const ChatScreen(
    this.repository,
    this.realtime,
    this.id,
    this.name, {
    super.key,
  });
  final ApiRepository repository;
  final Realtime realtime;
  final String id;
  final String name;

  @override
  State<ChatScreen> createState() => _ChatScreenState();
}

class _ChatScreenState extends State<ChatScreen> {
  late final _viewModel = ChatViewModel(
    widget.repository,
    widget.realtime,
    widget.id,
  );
  final _input = TextEditingController();

  @override
  void initState() {
    super.initState();
    _viewModel.open();
  }

  @override
  void dispose() {
    _input.dispose();
    _viewModel.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    final text = _input.text.trim();
    if (text.isEmpty || _viewModel.sending.value) return;
    try {
      await _viewModel.sendText(text);
      if (mounted && _input.text.trim() == text) {
        _input.clear();
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _attachment(String action) async {
    try {
      if (action == 'Retry') {
        await _viewModel.retryAttachment();
      } else if (action == 'Discard') {
        await _viewModel.discardAttachment();
      } else {
        final (fileType, purpose, type) = switch (action) {
          'Photo' => (FileType.image, 'ChatImage', 'Image'),
          'Video' => (FileType.video, 'ChatVideo', 'Video'),
          _ => (FileType.audio, 'ChatAudio', 'Audio'),
        };
        final selected = await FilePicker.pickFile(type: fileType);
        if (selected != null && mounted) {
          await _viewModel.attach(selected.xFile, purpose, type);
        }
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _voice() async {
    try {
      if (!_viewModel.recording.value) {
        await _viewModel.startRecording();
        return;
      }
      final draft = await _viewModel.stopRecording();
      if (draft != null && mounted) await _viewModel.sendVoice(draft);
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _messageActions(Json message, bool own) async {
    final action = await showModalBottomSheet<String>(
      context: context,
      builder: (context) => SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            for (final action in [
              'Reply',
              if (own && message['type'] == 'Text') 'Edit',
              'React',
              'Remove',
              if (own) 'Delete for everyone',
            ])
              ListTile(
                title: Text(action),
                onTap: () => Navigator.pop(context, action),
              ),
          ],
        ),
      ),
    );
    if (action == null || !mounted) return;
    if (action == 'Reply') {
      _viewModel.selectReply(message);
      return;
    }
    if (action == 'Delete for everyone' || action == 'Remove') {
      await _delete(message, forEveryone: action != 'Remove');
      return;
    }
    try {
      final id = message['id'] as String;
      if (action == 'Edit') {
        final edited = await showDialog<String>(
          context: context,
          builder: (_) => _EditMessage(message['content']?.toString() ?? ''),
        );
        if (edited == null || !mounted) return;
        await _viewModel.editMessage(id, edited);
      } else {
        final reaction = await showDialog<String>(
          context: context,
          builder: (context) => AlertDialog(
            title: const Text('React'),
            content: Wrap(
              children: [
                for (final emoji in ['❤️', '👍', '😂', '😍', '😮'])
                  TextButton(
                    onPressed: () => Navigator.pop(context, emoji),
                    child: Text(emoji),
                  ),
              ],
            ),
          ),
        );
        if (reaction == null || !mounted) return;
        await _viewModel.reactToMessage(id, reaction);
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _delete(Json message, {required bool forEveryone}) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(
          forEveryone
              ? 'Delete this message for everyone?'
              : 'Remove message from your chat?',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Remove'),
          ),
        ],
      ),
    );
    if (!mounted || confirmed != true) return;
    try {
      await _viewModel.deleteMessage(
        message['id'] as String,
        forEveryone: forEveryone,
      );
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(widget.name),
      actions: [
        IconButton(
          onPressed: _viewModel.sync,
          icon: const Icon(Icons.refresh),
          tooltip: 'Refresh messages',
        ),
      ],
    ),
    body: SafeArea(
      child: Obx(() {
        final messages = _viewModel.items.toList();
        final busy = _viewModel.busy.value;
        final sending = _viewModel.sending.value;
        final recording = _viewModel.recording.value;
        final progress = _viewModel.uploadProgress.value;
        final error = _viewModel.error.value;
        final more = _viewModel.hasMore.value;
        return Column(
          children: [
            Expanded(
              child: messages.isEmpty
                  ? busy
                        ? const Center(child: CircularProgressIndicator())
                        : EmptyState(
                            Icons.chat_bubble_outline,
                            error ?? 'Say hello!',
                            retry: error == null ? null : _viewModel.sync,
                          )
                  : ListView.builder(
                      reverse: true,
                      padding: EdgeInsets.symmetric(
                        horizontal:
                            ((MediaQuery.sizeOf(context).width - 760) / 2).clamp(
                              16,
                              double.infinity,
                            ),
                        vertical: 16,
                      ),
                      itemCount: messages.length + (more ? 1 : 0),
                      itemBuilder: (context, index) {
                        if (index == messages.length) {
                          return TextButton(
                            onPressed: busy ? null : _viewModel.more,
                            child: const Text('Load earlier messages'),
                          );
                        }
                        final message = messages[index];
                        final own = message['senderId'] == _viewModel.userId;
                        final scheme = Theme.of(context).colorScheme;
                        return Align(
                          alignment: own
                              ? Alignment.centerRight
                              : Alignment.centerLeft,
                          child: GestureDetector(
                            onLongPress: message['isDeleted'] == true
                                ? null
                                : () => _messageActions(message, own),
                            child: Card(
                              color: own
                                  ? scheme.primary.withValues(alpha: 0.22)
                                  : scheme.surfaceContainerHighest,
                              shape: RoundedRectangleBorder(
                                borderRadius: BorderRadius.only(
                                  topLeft: const Radius.circular(RRadius.lg),
                                  topRight: const Radius.circular(RRadius.lg),
                                  bottomLeft: Radius.circular(
                                    own ? RRadius.lg : RRadius.xs,
                                  ),
                                  bottomRight: Radius.circular(
                                    own ? RRadius.xs : RRadius.lg,
                                  ),
                                ),
                              ),
                              child: Padding(
                                padding: const EdgeInsets.all(12),
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    if (message['isDeleted'] == true)
                                      const Text('Message removed')
                                    else ...[
                                      if (message['replyTo']
                                          case final Map reply)
                                        Text(
                                          reply['content']?.toString() ??
                                              'Reply to a message',
                                          style: Theme.of(
                                            context,
                                          ).textTheme.labelSmall,
                                        ),
                                      if (message['content']
                                          case final String content)
                                        Text(content),
                                      for (final media in jsonList(
                                        message['attachments'],
                                      ))
                                        _Attachment(
                                          repository: widget.repository,
                                          media: media,
                                        ),
                                    ],
                                    for (final reaction in jsonList(
                                      message['reactions'],
                                    ))
                                      Text(
                                        '${reaction['emoji']} ${reaction['count']}',
                                      ),
                                    if (own)
                                      if (message['status']
                                          case final String status)
                                        Text(
                                          status,
                                          style: Theme.of(
                                            context,
                                          ).textTheme.labelSmall,
                                        ),
                                  ],
                                ),
                              ),
                            ),
                          ),
                        );
                      },
                    ),
            ),
            if (_viewModel.reply case final reply?)
              ListTile(
                title: const Text('Replying to'),
                subtitle: Text(
                  reply['content']?.toString() ?? 'Attachment',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                trailing: IconButton(
                  onPressed: () => _viewModel.selectReply(null),
                  icon: const Icon(Icons.close),
                  tooltip: 'Cancel reply',
                ),
              ),
            if (progress != null)
              Row(
                children: [
                  Expanded(
                    child: LinearProgressIndicator(
                      value: progress == 1 ? null : progress,
                    ),
                  ),
                  TextButton(
                    onPressed: _viewModel.cancelUpload,
                    child: const Text('Cancel'),
                  ),
                ],
              ),
            Padding(
              padding: const EdgeInsets.fromLTRB(8, 4, 8, 10),
              child: Row(
                children: [
                  PopupMenuButton<String>(
                    enabled: !sending && !recording,
                    tooltip: 'Attach media',
                    icon: const Icon(Icons.attach_file),
                    onSelected: _attachment,
                    itemBuilder: (_) => const [
                      PopupMenuItem(value: 'Photo', child: Text('Photo')),
                      PopupMenuItem(value: 'Video', child: Text('Video')),
                      PopupMenuItem(value: 'Audio', child: Text('Audio file')),
                      PopupMenuItem(
                        value: 'Retry',
                        child: Text('Retry pending attachment'),
                      ),
                      PopupMenuItem(
                        value: 'Discard',
                        child: Text('Discard pending attachment'),
                      ),
                    ],
                  ),
                  Expanded(
                    child: recording
                        ? const Text('Recording voice message…')
                        : TextField(
                            controller: _input,
                            onChanged: _viewModel.typing,
                            onSubmitted: (_) => _send(),
                            maxLength: 4000,
                            decoration: const InputDecoration(
                              hintText: 'Message',
                              counterText: '',
                            ),
                          ),
                  ),
                  if (recording)
                    IconButton(
                      onPressed: _viewModel.cancelRecording,
                      icon: const Icon(Icons.close),
                      tooltip: 'Discard recording',
                    ),
                  IconButton(
                    onPressed: sending ? null : _voice,
                    icon: Icon(recording ? Icons.stop_circle : Icons.mic_none),
                    tooltip: recording
                        ? 'Send voice recording'
                        : 'Record voice message',
                  ),
                  if (!recording)
                    IconButton(
                      onPressed: sending ? null : _send,
                      icon: const Icon(Icons.send),
                      tooltip: 'Send message',
                    ),
                ],
              ),
            ),
          ],
        );
      }),
    ),
  );
}

class _Attachment extends StatelessWidget {
  const _Attachment({required this.repository, required this.media});
  final ApiRepository repository;
  final Json media;

  @override
  Widget build(BuildContext context) {
    final id = media['mediaId'] as String;
    final kind = media['kind'];
    if (kind == 'Image' || kind == 0) {
      return SizedBox(
        width: 220,
        height: 150,
        child: MemberPhoto(repository: repository, mediaId: id),
      );
    }
    final video = kind == 'Video' || kind == 1;
    return TextButton.icon(
      icon: Icon(video ? Icons.play_circle_outline : Icons.headphones_outlined),
      label: Text(video ? 'Play video' : 'Play audio'),
      onPressed: () => Navigator.of(context).push(
        MaterialPageRoute(
          builder: (_) => MediaPlayer(repository, id, video: video),
        ),
      ),
    );
  }
}

class MediaPlayer extends StatefulWidget {
  const MediaPlayer(this.repository, this.id, {required this.video, super.key});
  final ApiRepository repository;
  final String id;
  final bool video;

  @override
  State<MediaPlayer> createState() => _MediaPlayerState();
}

class _MediaPlayerState extends State<MediaPlayer> {
  late final _model = MediaPlayerViewModel(
    widget.repository,
    widget.id,
    widget.video,
  );

  @override
  void initState() {
    super.initState();
    _model.open();
  }

  @override
  void dispose() {
    _model.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(widget.video ? 'Video' : 'Audio')),
    body: Center(
      child: Obx(() {
        if (_model.error.value != null) {
          return const EmptyState(
            Icons.error_outline,
            'This media could not be played.',
          );
        }
        if (_model.loading.value) {
          return const CircularProgressIndicator();
        }
        final video = _model.video;
        if (video != null) {
          return ValueListenableBuilder(
            valueListenable: video,
            builder: (context, playback, _) => ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 720),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  AspectRatio(
                    aspectRatio: playback.aspectRatio,
                    child: VideoPlayer(video),
                  ),
                  VideoProgressIndicator(video, allowScrubbing: true),
                  IconButton(
                    icon: Icon(
                      playback.isPlaying ? Icons.pause : Icons.play_arrow,
                    ),
                    tooltip: playback.isPlaying ? 'Pause' : 'Play',
                    onPressed: () =>
                        playback.isPlaying ? video.pause() : video.play(),
                  ),
                ],
              ),
            ),
          );
        }
        final audio = _model.audio!;
        return ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 480),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              StreamBuilder<Duration>(
                stream: audio.positionStream,
                builder: (context, snapshot) {
                  final total = (audio.duration?.inMilliseconds ?? 0)
                      .toDouble();
                  final position = (snapshot.data?.inMilliseconds ?? 0)
                      .toDouble();
                  return Slider(
                    value: position.clamp(0, total),
                    max: total,
                    onChanged: total == 0
                        ? null
                        : (value) =>
                              audio.seek(Duration(milliseconds: value.round())),
                  );
                },
              ),
              StreamBuilder<PlayerState>(
                stream: audio.playerStateStream,
                builder: (context, snapshot) {
                  final playing = snapshot.data?.playing == true;
                  return IconButton(
                    icon: Icon(playing ? Icons.pause : Icons.play_arrow),
                    tooltip: playing ? 'Pause' : 'Play',
                    onPressed: () async {
                      if (playing) {
                        await audio.pause();
                      } else {
                        if (audio.processingState ==
                            ProcessingState.completed) {
                          await audio.seek(Duration.zero);
                        }
                        await audio.play();
                      }
                    },
                  );
                },
              ),
            ],
          ),
        );
      }),
    ),
  );
}

class _EditMessage extends StatefulWidget {
  const _EditMessage(this.content);
  final String content;
  @override
  State<_EditMessage> createState() => _EditMessageState();
}

class _EditMessageState extends State<_EditMessage> {
  late final _input = TextEditingController(text: widget.content);

  @override
  void dispose() {
    _input.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('Edit message'),
    content: TextField(controller: _input, maxLength: 4000, maxLines: 3),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Cancel'),
      ),
      FilledButton(
        onPressed: () {
          if (_input.text.trim().isNotEmpty) {
            Navigator.pop(context, _input.text.trim());
          }
        },
        child: const Text('Save'),
      ),
    ],
  );
}
