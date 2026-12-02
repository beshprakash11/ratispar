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

  // Authentication and account lifecycle
  Future<void> logoutAll() => client.request('POST', '/auth/logout-all');

  Future<Json> mfaSetup() => object('/auth/mfa/setup');

  Future<Json> mfaEnable(String code) async => jsonObject(
    await client.request('POST', '/auth/mfa/enable', data: {'code': code}),
  );

  Future<Json> externalLogin(
    String provider,
    String idToken, {
    Json? profile,
  }) async => jsonObject(
    await client.request(
      'POST',
      '/auth/$provider',
      authenticated: false,
      data: {'idToken': idToken, ...?profile},
    ),
  );

  Future<void> changePassword(String currentPassword, String newPassword) =>
      client.request(
        'POST',
        '/auth/change-password',
        data: {'currentPassword': currentPassword, 'newPassword': newPassword},
      );

  // Users, privacy, sessions, and location
  Future<Json> userSettings() => object('/users/me/settings');
  Future<void> saveUserSettings(Json values) =>
      updatePreference('/users/me/settings', values);
  Future<List<Json>> sessions() => list('/users/me/sessions');
  Future<void> revokeSession(String id) =>
      client.request('DELETE', '/users/me/sessions/$id');
  Future<List<Json>> consentsList() => list('/users/me/consents');
  Future<Json> entitlements() => object('/users/me/entitlements');
  Future<void> deactivateAccount() =>
      client.request('POST', '/users/me/deactivate');
  Future<void> reactivateAccount() =>
      client.request('POST', '/users/me/reactivate');
  Future<Json> location() => object('/users/me/location');
  Future<String> requestExport() async =>
      jsonObject(await client.request('POST', '/users/me/export'))['id']
          as String;
  Future<Json> exportStatus(String id) => object('/users/me/export/$id');
  Future<String> exportDownloadUrl(String id) async =>
      (await object('/users/me/export/$id/download'))['url'] as String;
  Future<void> acceptTerms(String version) => client.request(
    'POST',
    '/users/me/consents/accept-terms',
    data: {'version': version},
  );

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
  Future<void> readAllNotifications() =>
      client.request('POST', '/notifications/read-all');
  Future<void> deleteNotification(String id) =>
      client.request('DELETE', '/notifications/$id');
  Future<int> unreadNotifications() async =>
      (await object('/notifications/unread-count'))['unread'] as int? ?? 0;
  Future<Json> notificationPreferences() =>
      object('/notifications/preferences');
  Future<void> saveNotificationPreferences(Json values) =>
      updatePreference('/notifications/preferences', values);
  Future<Json> registerDevice(Json device) async =>
      jsonObject(await client.request('POST', '/devices', data: device));
  Future<void> removeDevice(String id) =>
      client.request('DELETE', '/devices/$id');
  Future<void> readConversation(String id) =>
      client.request('POST', '/conversations/$id/read');

  Future<void> editMessage(String id, String content) =>
      client.request('PATCH', '/messages/$id', data: {'content': content});

  Future<void> reactToMessage(String id, String emoji) =>
      client.request('POST', '/messages/$id/reactions', data: {'emoji': emoji});

  Future<void> deleteMessage(String id, {required bool forEveryone}) => client
      .request('DELETE', '/messages/$id', query: {'forEveryone': forEveryone});
  Future<void> markDelivered(String id) =>
      client.request('POST', '/messages/$id/delivered');
  Future<void> markRead(String id) =>
      client.request('POST', '/messages/$id/read');
  Future<void> removeMessageReaction(String id) =>
      client.request('DELETE', '/messages/$id/reactions');
  Future<Json> conversation(String id) => object('/conversations/$id');
  Future<void> muteConversation(String id, bool muted, {DateTime? until}) =>
      client.request(
        'PATCH',
        '/conversations/$id/mute',
        data: {
          'muted': muted,
          if (until != null) 'until': until.toUtc().toIso8601String(),
        },
      );
  Future<void> archiveConversation(String id, bool archived) => client.request(
    'PATCH',
    '/conversations/$id/archive',
    data: {'archived': archived},
  );
  Future<int> unreadMessages() async =>
      (await object('/conversations/unread-count'))['messages'] as int? ?? 0;
  Future<ApiPage> searchMessages(String id, String query, {String? cursor}) =>
      page(
        '/conversations/$id/messages/search',
        filters: {'q': query, if (cursor != null) 'cursor': cursor},
      );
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
  Future<Json> media(String id) => object('/media/$id');
  Future<Json> mediaAccess(String id) => object('/media/$id/access-url');
  Future<Json> mediaUploadStatus(String id) => object('/media/$id/status');
  String mediaStreamUrl(String id) => client.resolveUrl('/media/$id/stream');
  String mediaThumbnailUrl(String id) =>
      client.resolveUrl('/media/$id/thumbnail');
  Future<void> reorderProfileMedia(List<String> mediaIds) => client.request(
    'PUT',
    '/users/me/media/order',
    data: {'mediaIds': mediaIds},
  );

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
  Future<void> startPhoneVerification(String phoneNumber) => client.request(
    'POST',
    '/verifications/phone/start',
    data: {'phoneNumber': phoneNumber},
  );
  Future<Json> confirmPhoneVerification(String phoneNumber, String code) async =>
      jsonObject(
        await client.request(
          'POST',
          '/verifications/phone/confirm',
          data: {'phoneNumber': phoneNumber, 'code': code},
        ),
      );
  Future<List<Json>> moderationActions() => list('/moderation/actions/me');
  Future<Json> submitAppeal(Json values) async => jsonObject(
    await client.request('POST', '/moderation/appeals', data: values),
  );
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

  Future<ApiPage> discovery({String? cursor, Json? filters}) =>
      page('/discovery', cursor: cursor, filters: filters);
  Future<ApiPage> recommended({String? cursor, Json? filters}) =>
      page('/discovery/recommended', cursor: cursor, filters: filters);
  Future<ApiPage> nearby({String? cursor, Json? filters}) =>
      page('/discovery/nearby', cursor: cursor, filters: filters);
  Future<ApiPage> recentlyActive({String? cursor, Json? filters}) =>
      page('/discovery/recently-active', cursor: cursor, filters: filters);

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

  Future<Json> pass(String userId) => react(userId, 'pass');
  Future<Json> superLike(String userId) => react(userId, 'super');
  Future<void> removeLike(String userId) =>
      client.request('DELETE', '/likes/$userId');
  Future<void> rewind() => client.request('POST', '/likes/rewind');
  Future<int> likeCount() async =>
      (await object('/likes/count'))['received'] as int? ?? 0;
  Future<List<Json>> sentLikes() => list('/likes/sent');
  Future<List<Json>> receivedLikes() => list('/likes/received');
  Future<List<Json>> matches() => list('/matches');
  Future<Json> match(String id) => object('/matches/$id');
  Future<void> removeMatch(String id) =>
      client.request('DELETE', '/matches/$id');
  Future<int> matchCount() async =>
      (await object('/matches/count'))['activeMatches'] as int? ?? 0;

  Future<List<Json>> interests() => list('/interests');
  Future<List<Json>> languages() => list('/languages');
  Future<List<Json>> profilePrompts() => list('/profile-prompts');
  Future<Json> preferences() => object('/preferences');
  Future<void> savePreferences(Json values) =>
      updatePreference('/preferences', values);
  Future<void> setInterests(List<String> ids) =>
      updatePreference('/users/me/interests', {'interestIds': ids});
  Future<void> removeInterest(String id) =>
      client.request('DELETE', '/users/me/interests/$id');
  Future<void> setLanguages(List<String> ids) =>
      updatePreference('/users/me/languages', {'languageIds': ids});
  Future<void> setPromptAnswers(List<Json> answers) =>
      updatePreference('/users/me/prompts', {'answers': answers});

  Future<Json> startCall(String conversationId, String type) async =>
      jsonObject(
        await client.request(
          'POST',
          '/calls/start',
          data: {'conversationId': conversationId, 'type': type},
        ),
      );
  Future<void> acceptCall(String id) =>
      client.request('POST', '/calls/$id/accept');
  Future<void> declineCall(String id) =>
      client.request('POST', '/calls/$id/decline');
  Future<void> cancelCall(String id) =>
      client.request('POST', '/calls/$id/cancel');
  Future<void> endCall(String id) => client.request('POST', '/calls/$id/end');
  Future<ApiPage> callHistory({String? cursor}) =>
      page('/calls/history', cursor: cursor);
  Future<Json> call(String id) => object('/calls/$id');
  Future<Json> callToken(String id) => object('/calls/$id/token');

  Future<Json> payments() => object('/payments/me');
  Future<void> cancelSubscription() =>
      client.request('POST', '/subscriptions/cancel');
  Future<Json> activeBoost() => object('/boosts/me');
  Future<Json> activateBoost() =>
      client.request('POST', '/boosts').then(jsonObject);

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

  // Staff and administration. Admin ViewModels can share the same transport,
  // authentication, pagination, and API error handling as member features.
  Future<ApiPage> adminUsers({String? query, String? status, String? cursor}) =>
      page(
        '/admin/users',
        filters: {
          if (query != null && query.isNotEmpty) 'q': query,
          if (status != null) 'status': status,
          if (cursor != null) 'cursor': cursor,
        },
      );
  Future<Json> adminUser(String id) => object('/admin/users/$id');
  Future<void> adminWarn(String id, String reason) =>
      client.request('POST', '/admin/users/$id/warn', data: {'reason': reason});
  Future<void> adminSuspend(String id, String reason, {DateTime? until}) =>
      client.request(
        'POST',
        '/admin/users/$id/suspend',
        data: {
          'reason': reason,
          if (until != null) 'until': until.toUtc().toIso8601String(),
        },
      );
  Future<void> adminBan(String id, String reason) =>
      client.request('POST', '/admin/users/$id/ban', data: {'reason': reason});
  Future<void> adminUnban(String id, String reason) => client.request(
    'POST',
    '/admin/users/$id/unban',
    data: {'reason': reason},
  );
  Future<void> adminRoles(String id, List<String> roles) =>
      client.request('POST', '/admin/users/$id/roles', data: {'roles': roles});
  Future<void> adminEntitlement(String id, Json values) =>
      client.request('POST', '/admin/users/$id/entitlements', data: values);
  Future<ApiPage> adminReports({
    String? status,
    String? reason,
    String? cursor,
  }) => page(
    '/admin/reports',
    filters: {
      if (status != null) 'status': status,
      if (reason != null) 'reason': reason,
      if (cursor != null) 'cursor': cursor,
    },
  );
  Future<Json> adminReport(String id) => object('/admin/reports/$id');
  Future<Json> adminUpdateReport(String id, Json values) async => jsonObject(
    await client.request('PATCH', '/admin/reports/$id', data: values),
  );
  Future<ApiPage> pendingMedia({String? cursor}) =>
      page('/admin/media/pending', cursor: cursor);
  Future<void> approveMedia(String id, {String? notes}) => client.request(
    'POST',
    '/admin/media/$id/approve',
    data: {if (notes != null) 'notes': notes},
  );
  Future<void> rejectMedia(String id, String reason) => client.request(
    'POST',
    '/admin/media/$id/reject',
    data: {'reason': reason},
  );
  Future<ApiPage> adminVerifications({String? status, String? cursor}) => page(
    '/admin/verifications',
    filters: {
      if (status != null) 'status': status,
      if (cursor != null) 'cursor': cursor,
    },
  );
  Future<void> reviewVerification(String id, Json values) =>
      client.request('PATCH', '/admin/verifications/$id', data: values);
  Future<ApiPage> adminAppeals({String? status, String? cursor}) => page(
    '/admin/appeals',
    filters: {
      if (status != null) 'status': status,
      if (cursor != null) 'cursor': cursor,
    },
  );
  Future<void> reviewAppeal(String id, Json values) =>
      client.request('PATCH', '/admin/appeals/$id', data: values);
  Future<Json> adminDashboard() => object('/admin/dashboard');
  Future<ApiPage> adminSubscriptions({String? cursor}) =>
      page('/admin/subscriptions', cursor: cursor);
  Future<ApiPage> adminPayments({String? cursor}) =>
      page('/admin/payments', cursor: cursor);
  Future<ApiPage> adminPlans({String? cursor}) =>
      page('/admin/plans', cursor: cursor);
  Future<void> createPlan(Json values) =>
      client.request('POST', '/admin/plans', data: values);
  Future<void> updatePlan(String id, Json values) =>
      client.request('PUT', '/admin/plans/$id', data: values);
  Future<ApiPage> adminInterests({String? cursor}) =>
      page('/admin/interests', cursor: cursor);
  Future<void> createInterest(Json values) =>
      client.request('POST', '/admin/interests', data: values);
  Future<void> updateInterest(String id, Json values) =>
      client.request('PUT', '/admin/interests/$id', data: values);
  Future<ApiPage> adminPrompts({String? cursor}) =>
      page('/admin/profile-prompts', cursor: cursor);
  Future<void> createPrompt(Json values) =>
      client.request('POST', '/admin/profile-prompts', data: values);
  Future<void> updatePrompt(String id, Json values) =>
      client.request('PUT', '/admin/profile-prompts/$id', data: values);
  Future<Json> adminSettings() => object('/admin/settings');
  Future<void> saveAdminSettings(Json values) =>
      client.request('PUT', '/admin/settings', data: values);
  Future<void> announce(Json values) =>
      client.request('POST', '/admin/announcements', data: values);
  Future<ApiPage> auditLogs({String? cursor}) =>
      page('/admin/audit-logs', cursor: cursor);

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
