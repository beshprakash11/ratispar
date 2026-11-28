import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:image_picker/image_picker.dart';
import 'package:mime/mime.dart';
import 'package:uuid/uuid.dart';

import 'api_client.dart';

class ApiPage {
  ApiPage(Json response)
    : items = jsonList(response['items']),
      next = response['hasMore'] == true
          ? response['nextCursor'] as String?
          : null;

  final List<Json> items;
  final String? next;
}

class ApiRepository {
  ApiRepository(this.client);
  final ApiClient client;

  Future<Json> object(String path) async =>
      jsonObject(await client.request('GET', path));

  Future<ApiPage> page(String path, {String? cursor, Json? filters}) async =>
      ApiPage(
        jsonObject(
          await client.request(
            'GET',
            path,
            query: {
              'limit': 25,
              if (cursor != null) 'cursor': cursor,
              ...?filters,
            },
          ),
        ),
      );

  Future<void> login(String login, String password, String? mfa) async {
    final result = await client.request(
      'POST',
      '/auth/login',
      authenticated: false,
      data: {
        'login': login,
        'password': password,
        if (mfa != null && mfa.isNotEmpty) 'mfaCode': mfa,
      },
    );
    await client.establish(jsonObject(result));
  }

  Future<bool> register(Json fields) async {
    final result = jsonObject(
      await client.request(
        'POST',
        '/auth/register',
        authenticated: false,
        data: fields,
      ),
    );
    final auth = result['auth'];
    if (auth != null) await client.establish(jsonObject(auth));
    return result['emailConfirmationRequired'] == true;
  }

  Future<void> authAction(String action, Json fields) async {
    await client.request(
      'POST',
      '/auth/$action',
      authenticated: false,
      data: fields,
    );
  }

  Future<Json> react(String userId, String? action) async => jsonObject(
    await client.request(
      'POST',
      '/likes/$userId${action == null ? '' : '/$action'}',
    ),
  );

  Future<Json> send(
    String conversationId,
    String clientMessageId, {
    String? content,
    String? mediaId,
    String? replyTo,
    String type = 'Text',
  }) async {
    return jsonObject(
      await client.request(
        'POST',
        '/conversations/$conversationId/messages',
        data: {
          'clientMessageId': clientMessageId,
          'type': type,
          if (content != null) 'content': content,
          if (mediaId != null) 'attachmentMediaIds': [mediaId],
          if (replyTo != null) 'replyToMessageId': replyTo,
        },
      ),
    );
  }

  String messageId() => const Uuid().v4();

  Future<String> mediaUrl(String id) async => client.resolveUrl(
    (await object('/media/$id/access-url'))['url'] as String,
  );

  Future<String> upload(
    XFile file,
    String purpose, {
    required void Function(double) progress,
    required CancelToken cancellation,
  }) async {
    final length = await file.length();
    final contentType = file.mimeType ?? lookupMimeType(file.name);
    if (contentType == null || length == 0) {
      throw const ApiFailure('Select a supported, nonempty media file.');
    }
    final result = jsonObject(
      await client.request(
        'POST',
        '/media/uploads',
        data: {
          'purpose': purpose,
          'contentType': contentType,
          'sizeBytes': length,
          'fileName': file.name,
        },
        cancelToken: cancellation,
      ),
    );
    final id = result['uploadId'] as String;
    try {
      final chunkSize = result['chunkSizeBytes'] as int?;
      final totalChunks = result['totalChunks'] as int?;
      final chunked = result['mode'] == 'Chunked' || result['mode'] == 1;
      if (chunked &&
          (chunkSize == null ||
              chunkSize <= 0 ||
              totalChunks == null ||
              totalChunks < 1)) {
        throw const ApiFailure(
          'The server returned an invalid upload session.',
        );
      }
      if (chunked) {
        for (var index = 0; index < totalChunks!; index++) {
          final offset = index * chunkSize!;
          final end = (offset + chunkSize).clamp(0, length);
          final buffer = BytesBuilder(copy: false);
          await for (final bytes in file.openRead(offset, end)) {
            buffer.add(bytes);
          }
          await client.request(
            'PUT',
            '/media/uploads/$id/chunks/$index',
            data: buffer.takeBytes(),
            headers: {'Content-Type': 'application/octet-stream'},
            cancelToken: cancellation,
          );
          progress(end / length);
        }
      } else {
        await client.request(
          'PUT',
          '/media/uploads/$id/content',
          data: file.openRead(),
          headers: {'Content-Type': contentType, 'Content-Length': length},
          cancelToken: cancellation,
          onSendProgress: (sent, _) => progress((sent / length).clamp(0, 1)),
        );
      }
      final completed = jsonObject(
        await client.request(
          'POST',
          '/media/uploads/$id/complete',
          cancelToken: cancellation,
        ),
      );
      return completed['mediaId'] as String;
    } catch (_) {
      try {
        await client.request('DELETE', '/media/uploads/$id');
      } catch (_) {
        // The server expires abandoned upload sessions.
      }
      rethrow;
    }
  }
}
