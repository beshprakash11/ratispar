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

  bool get isConfigured => client.configured;
  ApiSession? get currentSession => client.session.value;
  Future<void> restoreSession() => client.restore();
  Future<void> signOut() => client.signOut();

  Future<List<Json>> list(String path, {bool authenticated = true}) async =>
      jsonList(await client.request('GET', path, authenticated: authenticated));

  Future<Json> member(String id) => object('/users/$id');
  Future<void> block(String id) => client.request('POST', '/blocks/$id');
  Future<void> unblock(String id) => client.request('DELETE', '/blocks/$id');
  Future<void> report(String id, String reason) => client.request(
    'POST',
    '/reports',
    data: {'reportedUserId': id, 'reason': reason},
  );

  Future<void> updatePreference(String path, Json values) =>
      client.request('PUT', path, data: values);

  Future<Json> consents() async {
    final response = await list('/users/me/consents');
    const optional = {
      'LocationProcessing': 'locationProcessing',
      'SensitiveDataProcessing': 'sensitiveDataProcessing',
      'MarketingCommunications': 'marketingCommunications',
    };
    return {
      for (final entry in optional.entries)
        entry.value: response.any(
          (consent) =>
              consent['consentType'] == entry.key && consent['granted'] == true,
        ),
    };
  }

  Future<void> setLocationConsent(bool granted) =>
      updatePreference('/users/me/consents', {'locationProcessing': granted});

  Future<void> updateLocation(double latitude, double longitude) =>
      updatePreference('/users/me/location', {
        'latitude': latitude,
        'longitude': longitude,
      });

  Future<void> deleteAccount(String password) async {
    await client.request(
      'DELETE',
      '/users/me',
      data: {if (password.isNotEmpty) 'password': password},
    );
    await client.clear();
  }

  Future<void> readNotification(String id) =>
      client.request('PATCH', '/notifications/$id/read');

  Future<void> readConversation(String id) =>
      client.request('POST', '/conversations/$id/read');

  Future<void> editMessage(String id, String content) =>
      client.request('PATCH', '/messages/$id', data: {'content': content});

  Future<void> reactToMessage(String id, String emoji) =>
      client.request('POST', '/messages/$id/reactions', data: {'emoji': emoji});

  Future<void> deleteMessage(String id, {required bool forEveryone}) => client
      .request('DELETE', '/messages/$id', query: {'forEveryone': forEveryone});

  Future<Json> mediaStatus(String id, CancelToken cancellation) async =>
      jsonObject(
        await client.request(
          'GET',
          '/media/$id/status',
          cancelToken: cancellation,
        ),
      );

  Future<void> waitForMedia(
    String id,
    CancelToken cancellation, {
    bool allowPendingModeration = false,
    required String processingMessage,
  }) async {
    for (var attempt = 0; attempt < 15; attempt++) {
      final status = await mediaStatus(id, cancellation);
      final state = status['status'];
      if (state == 'Ready' ||
          state == 5 ||
          (allowPendingModeration &&
              (state == 'PendingModeration' || state == 4))) {
        return;
      }
      if (const ['Rejected', 'Failed', 'Deleted', 6, 7, 8].contains(state)) {
        throw ApiFailure(
          status['error']?.toString() ?? 'The uploaded file was rejected.',
          code: 'MEDIA_REJECTED',
        );
      }
      await Future<void>.delayed(const Duration(seconds: 2));
    }
    throw ApiFailure(processingMessage);
  }

  Future<void> deleteMedia(String id) => client.request('DELETE', '/media/$id');

  Future<Json> myProfile() => object('/users/me');
  Future<Json> saveProfile(Json fields) async =>
      jsonObject(await client.request('PATCH', '/users/me', data: fields));
  Future<List<Json>> attachProfileMedia(
    String id,
    CancelToken cancellation,
  ) async => jsonList(
    await client.request(
      'POST',
      '/users/me/media',
      data: {'mediaId': id, 'setPrimary': false},
      cancelToken: cancellation,
    ),
  );
  Future<List<Json>> makePrimaryProfileMedia(String id) async =>
      jsonList(await client.request('PATCH', '/users/me/media/$id/primary'));
  Future<void> removeProfileMedia(String id) =>
      client.request('DELETE', '/users/me/media/$id');

  Future<List<Json>> verificationHistory() => list('/verifications/me');
  Future<void> submitSelfie(String id, CancelToken cancellation) =>
      client.request(
        'POST',
        '/verifications',
        data: {'type': 'Selfie', 'evidenceMediaId': id},
        cancelToken: cancellation,
      );

  Future<List<Json>> subscriptionPlans() =>
      list('/subscriptions/plans', authenticated: false);
  Future<Json> subscription() => object('/subscriptions/me');

  Future<void> verifyPurchase({
    required bool restored,
    required bool apple,
    required String proof,
  }) => client.request(
    'POST',
    restored ? '/subscriptions/restore' : '/subscriptions/verify-purchase',
    data: {
      'provider': apple ? 'AppleAppStore' : 'GooglePlay',
      if (apple) 'transactionId': proof else 'purchaseToken': proof,
    },
  );

  Future<String?> checkout(String planCode) async =>
      jsonObject(
            await client.request(
              'POST',
              '/subscriptions/checkout',
              data: {'planCode': planCode},
            ),
          )['checkoutUrl']
          as String?;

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
    CancelToken? cancellation,
  }) async {
    return jsonObject(
      await client.request(
        'POST',
        '/conversations/$conversationId/messages',
        cancelToken: cancellation,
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
