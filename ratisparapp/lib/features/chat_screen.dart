import 'dart:async';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';
import 'package:just_audio/just_audio.dart';
import 'package:path_provider/path_provider.dart';
import 'package:record/record.dart';
import 'package:video_player/video_player.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import '../core/realtime.dart';
import 'paged_view_model.dart';
import 'ui.dart';

class ChatViewModel extends PagedViewModel {
  ChatViewModel(ApiRepository repository, this.realtime, this.id)
    : super(repository, '/conversations/$id/messages');

  final Realtime realtime;
  final String id;
  final sending = false.obs;
  final uploadProgress = Rxn<double>();
  final _recorder = AudioRecorder();
  final recording = false.obs;
  CancelToken? _cancel;
  StreamSubscription<String>? _events;
  Timer? _syncTimer;
  Timer? _typingTimer;
  Timer? _recordingTimer;
  ({String id, String content, String? replyTo})? _failedText;
  ({String id, String mediaId, String type})? _pendingMedia;
  XFile? _voiceDraft;
  bool _disposed = false;

  Future<void> open() async {
    _events = realtime.events.listen((event) {
      if (event == 'Reconnected') realtime.invoke('JoinConversation', id);
      if (event != 'UserTyping' && event != 'UserStoppedTyping') {
        _syncTimer?.cancel();
        _syncTimer = Timer(const Duration(milliseconds: 350), sync);
      }
    });
    await realtime.invoke('JoinConversation', id);
    await sync();
  }

  Future<void> sync() async {
    if (_disposed) return;
    await refresh();
    if (_disposed) return;
    try {
      await repository.client.request('POST', '/conversations/$id/read');
    } catch (_) {
      // Read status will reconcile on the next successful sync.
    }
  }

  Future<void> sendText(String text, {String? replyTo}) async {
    if (sending.value) return;
    final draft = _failedText;
    final messageId =
        draft != null && draft.content == text && draft.replyTo == replyTo
        ? draft.id
        : repository.messageId();
    _failedText = (id: messageId, content: text, replyTo: replyTo);
    await _send(
      () => repository.send(id, messageId, content: text, replyTo: replyTo),
    );
    _failedText = null;
  }

  Future<void> _send(Future<Json> Function() send) async {
    sending.value = true;
    try {
      final sent = await send();
      if (_disposed) return;
      if (!items.any((message) => message['id'] == sent['id'])) {
        items.insert(0, sent);
      }
    } finally {
      sending.value = false;
    }
  }

  void typing(String value) {
    if (_typingTimer == null && value.isNotEmpty) {
      realtime.invoke('StartTyping', id);
    }
    _typingTimer?.cancel();
    _typingTimer = Timer(const Duration(seconds: 2), () {
      _typingTimer = null;
      realtime.invoke('StopTyping', id);
    });
  }

  Future<void> attach(XFile file, String purpose, String type) async {
    if (sending.value) return;
    final pending = _pendingMedia;
    if (pending != null) {
      throw const ApiFailure('Retry or discard the pending attachment first.');
    }
    await _send(() async {
      final cancellation = _cancel = CancelToken();
      uploadProgress.value = 0;
      final mediaId = await repository.upload(
        file,
        purpose,
        cancellation: cancellation,
        progress: (value) => uploadProgress.value = value,
      );
      final draft = _pendingMedia = (
        id: repository.messageId(),
        mediaId: mediaId,
        type: type,
      );
      return _sendAttachment(draft, cancellation);
    }).whenComplete(() {
      _cancel = null;
      uploadProgress.value = null;
    });
  }

  Future<Json> _sendAttachment(
    ({String id, String mediaId, String type}) draft,
    CancelToken cancellation,
  ) async {
    for (var check = 0; check < 15; check++) {
      final status = jsonObject(
        await repository.client.request(
          'GET',
          '/media/${draft.mediaId}/status',
          cancelToken: cancellation,
        ),
      );
      final state = status['status'];
      if (state == 'Ready' || state == 5) {
        final message = await repository.send(
          id,
          draft.id,
          mediaId: draft.mediaId,
          type: draft.type,
        );
        _pendingMedia = null;
        return message;
      }
      if (['Rejected', 'Failed', 'Deleted', 6, 7, 8].contains(state)) {
        _pendingMedia = null;
        throw ApiFailure(
          status['error']?.toString() ?? 'The attachment was rejected.',
        );
      }
      await Future<void>.delayed(const Duration(seconds: 2));
    }
    throw const ApiFailure(
      'The attachment is still processing. Retry it from the attachment menu.',
    );
  }

  Future<void> retryAttachment() async {
    if (sending.value) return;
    final draft = _pendingMedia;
    if (draft == null) {
      final voice = _voiceDraft;
      if (voice != null) return sendVoice(voice);
      throw const ApiFailure('There is no attachment to retry.');
    }
    final cancellation = _cancel = CancelToken();
    try {
      await _send(() => _sendAttachment(draft, cancellation));
      await _removeVoiceDraft();
    } finally {
      _cancel = null;
    }
  }

  Future<void> discardAttachment() async {
    final draft = _pendingMedia;
    if (draft != null) {
      await repository.client.request('DELETE', '/media/${draft.mediaId}');
      _pendingMedia = null;
    }
    await _removeVoiceDraft();
  }

  Future<void> sendVoice(XFile voice) async {
    _voiceDraft = voice;
    await attach(voice, 'VoiceNote', 'VoiceNote');
    await _removeVoiceDraft();
  }

  Future<void> _removeVoiceDraft() async {
    final voice = _voiceDraft;
    _voiceDraft = null;
    if (!kIsWeb && voice != null) {
      try {
        await File(voice.path).delete();
      } on FileSystemException {
        // The temporary file may already have been removed by the OS.
      }
    }
  }

  void cancelUpload() => _cancel?.cancel();

  Future<void> startRecording() async {
    if (!await _recorder.hasPermission()) {
      throw const ApiFailure(
        'Allow microphone access to record a voice message.',
      );
    }
    final name = 'voice-${repository.messageId()}${kIsWeb ? '.wav' : '.m4a'}';
    final path = kIsWeb
        ? name
        : '${(await getTemporaryDirectory()).path}/$name';
    await _recorder.start(
      RecordConfig(
        encoder: kIsWeb ? AudioEncoder.wav : AudioEncoder.aacLc,
        numChannels: 1,
      ),
      path: path,
    );
    recording.value = true;
    _recordingTimer = Timer(const Duration(minutes: 2), () async {
      final voice = await stopRecording();
      if (voice != null) _voiceDraft = voice;
    });
  }

  Future<XFile?> stopRecording() async {
    _recordingTimer?.cancel();
    final path = await _recorder.stop();
    recording.value = false;
    if (path == null) return null;
    return XFile(
      path,
      name: kIsWeb ? 'voice.wav' : 'voice.m4a',
      mimeType: kIsWeb ? 'audio/wav' : 'audio/mp4',
    );
  }

  Future<void> cancelRecording() async {
    _recordingTimer?.cancel();
    await _recorder.cancel();
    recording.value = false;
  }

  @override
  void dispose() {
    _disposed = true;
    _syncTimer?.cancel();
    _typingTimer?.cancel();
    _recordingTimer?.cancel();
    _events?.cancel();
    _recorder.dispose();
    cancelUpload();
    _removeVoiceDraft();
    realtime.invoke('StopTyping', id);
    realtime.invoke('LeaveConversation', id);
    super.dispose();
  }
}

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
  Json? _reply;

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
      await _viewModel.sendText(text, replyTo: _reply?['id'] as String?);
      if (mounted && _input.text.trim() == text) {
        _input.clear();
        setState(() => _reply = null);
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
      setState(() => _reply = message);
      return;
    }
    if (action == 'Delete for everyone' || action == 'Remove') {
      await _delete(message, forEveryone: action != 'Remove');
      return;
    }
    try {
      final path = '/messages/${message['id']}';
      if (action == 'Edit') {
        final edited = await showDialog<String>(
          context: context,
          builder: (_) => _EditMessage(message['content']?.toString() ?? ''),
        );
        if (edited == null || !mounted) return;
        await widget.repository.client.request(
          'PATCH',
          path,
          data: {'content': edited},
        );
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
        await widget.repository.client.request(
          'POST',
          '$path/reactions',
          data: {'emoji': reaction},
        );
      }
      if (mounted) await _viewModel.refresh();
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
      await widget.repository.client.request(
        'DELETE',
        '/messages/${message['id']}',
        query: {'forEveryone': forEveryone},
      );
      await _viewModel.refresh();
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
                      padding: const EdgeInsets.all(16),
                      itemCount: messages.length + (more ? 1 : 0),
                      itemBuilder: (context, index) {
                        if (index == messages.length)
                          return TextButton(
                            onPressed: busy ? null : _viewModel.more,
                            child: const Text('Load earlier messages'),
                          );
                        final message = messages[index];
                        final own =
                            message['senderId'] ==
                            widget.repository.client.session.value?.userId;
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
                                  ? const Color(0xff513544)
                                  : const Color(0xff312433),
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
            if (_reply case final reply?)
              ListTile(
                title: const Text('Replying to'),
                subtitle: Text(
                  reply['content']?.toString() ?? 'Attachment',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                trailing: IconButton(
                  onPressed: () => setState(() => _reply = null),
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
    if (kind == 'Image' || kind == 0)
      return SizedBox(
        width: 220,
        height: 150,
        child: MemberPhoto(repository: repository, mediaId: id),
      );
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
  VideoPlayerController? _video;
  AudioPlayer? _audio;
  late final _ready = _open();

  Future<void> _open() async {
    final url = await widget.repository.mediaUrl(widget.id);
    if (!mounted) return;
    if (widget.video) {
      final player = _video = VideoPlayerController.networkUrl(Uri.parse(url));
      await player.initialize();
      player.addListener(_update);
    } else {
      final player = _audio = AudioPlayer();
      await player.setUrl(url);
    }
  }

  void _update() {
    if (mounted) setState(() {});
  }

  @override
  void dispose() {
    _video?.removeListener(_update);
    _video?.dispose();
    _audio?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(widget.video ? 'Video' : 'Audio')),
    body: Center(
      child: FutureBuilder(
        future: _ready,
        builder: (context, snapshot) {
          if (snapshot.hasError)
            return const EmptyState(
              Icons.error_outline,
              'This media could not be played.',
            );
          if (snapshot.connectionState != ConnectionState.done)
            return const CircularProgressIndicator();
          final video = _video;
          if (video != null)
            return ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 720),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  AspectRatio(
                    aspectRatio: video.value.aspectRatio,
                    child: VideoPlayer(video),
                  ),
                  VideoProgressIndicator(video, allowScrubbing: true),
                  IconButton(
                    icon: Icon(
                      video.value.isPlaying ? Icons.pause : Icons.play_arrow,
                    ),
                    tooltip: video.value.isPlaying ? 'Pause' : 'Play',
                    onPressed: () =>
                        video.value.isPlaying ? video.pause() : video.play(),
                  ),
                ],
              ),
            );
          final audio = _audio!;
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
                          : (value) => audio.seek(
                              Duration(milliseconds: value.round()),
                            ),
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
                              ProcessingState.completed)
                            await audio.seek(Duration.zero);
                          await audio.play();
                        }
                      },
                    );
                  },
                ),
              ],
            ),
          );
        },
      ),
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
          if (_input.text.trim().isNotEmpty)
            Navigator.pop(context, _input.text.trim());
        },
        child: const Text('Save'),
      ),
    ],
  );
}
