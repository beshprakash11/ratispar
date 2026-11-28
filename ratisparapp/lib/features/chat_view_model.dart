import 'dart:async';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';
import 'package:path_provider/path_provider.dart';
import 'package:record/record.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import '../core/realtime.dart';
import 'paged_view_model.dart';

class ChatViewModel extends PagedViewModel {
  ChatViewModel(ApiRepository repository, this.realtime, this.id)
    : super(repository, '/conversations/$id/messages');

  final Realtime realtime;
  final String id;
  final sending = false.obs;
  final _reply = Rxn<Json>();

  Json? get reply => _reply.value;
  void selectReply(Json? message) => _reply.value = message;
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

  String? get userId => repository.currentSession?.userId;

  Future<void> editMessage(String messageId, String content) async {
    await repository.editMessage(messageId, content);
    if (!_disposed) await refresh();
  }

  Future<void> reactToMessage(String messageId, String emoji) async {
    await repository.reactToMessage(messageId, emoji);
    if (!_disposed) await refresh();
  }

  Future<void> deleteMessage(
    String messageId, {
    required bool forEveryone,
  }) async {
    await repository.deleteMessage(messageId, forEveryone: forEveryone);
    if (!_disposed) await refresh();
  }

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
      await repository.readConversation(id);
    } catch (_) {
      // Read status will reconcile on the next successful sync.
    }
  }

  Future<void> sendText(String text) async {
    if (sending.value) return;
    final selected = reply;
    final replyTo = selected?['id'] as String?;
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
    if (!_disposed && identical(selected, reply)) selectReply(null);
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
    try {
      await repository.waitForMedia(
        draft.mediaId,
        cancellation,
        processingMessage:
            'The attachment is still processing. Retry it from the attachment menu.',
      );
      final message = await repository.send(
        id,
        draft.id,
        mediaId: draft.mediaId,
        type: draft.type,
        cancellation: cancellation,
      );
      _pendingMedia = null;
      return message;
    } on ApiFailure catch (failure) {
      if (failure.code == 'MEDIA_REJECTED') _pendingMedia = null;
      rethrow;
    }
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
      await repository.deleteMedia(draft.mediaId);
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
      const RecordConfig(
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
