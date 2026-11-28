import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:get/get.dart' show Rxn;
import 'package:uuid/uuid.dart';

typedef Json = Map<String, dynamic>;

Json jsonObject(Object? value) => value is Map
    ? Map<String, dynamic>.from(value)
    : throw const FormatException('Expected an object from the API.');

List<Json> jsonList(Object? value) =>
    (value as List? ?? []).map(jsonObject).toList();

class ApiFailure implements Exception {
  const ApiFailure(this.message, {this.status, this.traceId, this.code});
  final String message;
  final int? status;
  final String? traceId;
  final String? code;

  @override
  String toString() => message;
}

class ApiSession {
  const ApiSession(
    this.accessToken,
    this.refreshToken,
    this.userId,
    this.expiresAt,
  );
  factory ApiSession.fromJson(Json json) => ApiSession(
    json['accessToken'] as String,
    json['refreshToken'] as String,
    jsonObject(json['user'])['id'] as String,
    DateTime.tryParse(json['accessTokenExpiresAt']?.toString() ?? ''),
  );

  final String accessToken;
  final String refreshToken;
  final String userId;
  final DateTime? expiresAt;
}

class ApiClient {
  ApiClient(
    this.baseUrl, {
    FlutterSecureStorage storage = const FlutterSecureStorage(),
    Dio? transport,
  }) : _storage = storage,
       _dio =
           transport ??
           Dio(
             BaseOptions(
               baseUrl: baseUrl,
               connectTimeout: const Duration(seconds: 15),
               receiveTimeout: const Duration(seconds: 30),
               sendTimeout: const Duration(seconds: 60),
             ),
           );

  static const _refreshKey = 'ratispar.api.refresh';
  final String baseUrl;
  final FlutterSecureStorage _storage;
  final Dio _dio;
  final session = Rxn<ApiSession>();
  String? pushDeviceId;
  Future<ApiSession>? _refreshing;
  int _generation = 0;
  Future<void> _storageWrite = Future.value();

  Future<void> _persist(Future<void> Function() operation) {
    final pending = _storageWrite.then((_) => operation());
    _storageWrite = pending.then<void>(
      (_) {},
      onError: (Object _, StackTrace __) {},
    );
    return pending;
  }

  bool get configured {
    final uri = Uri.tryParse(baseUrl);
    return uri != null &&
        uri.host.isNotEmpty &&
        uri.userInfo.isEmpty &&
        (uri.scheme == 'https' ||
            (uri.scheme == 'http' &&
                const bool.fromEnvironment('ALLOW_INSECURE_API'))) &&
        uri.path.endsWith('/api/v1') &&
        !uri.hasQuery &&
        !uri.hasFragment;
  }

  String resolveUrl(String value) =>
      Uri.parse('$baseUrl/').resolve(value).toString();

  Future<String> hubToken() async {
    final current = session.value;
    if (current == null) return '';
    final expires = current.expiresAt;
    if (expires != null &&
        expires.isBefore(DateTime.now().add(const Duration(seconds: 30)))) {
      return (await _refresh(current.refreshToken)).accessToken;
    }
    return current.accessToken;
  }

  Future<void> restore() async {
    if (!configured) return;
    final refresh = await _storage.read(key: _refreshKey);
    if (refresh != null) await _refresh(refresh);
  }

  Future<void> establish(Json auth) async {
    final next = ApiSession.fromJson(auth);
    final generation = ++_generation;
    try {
      await _persist(
        () => _storage.write(key: _refreshKey, value: next.refreshToken),
      );
    } catch (_) {
      // The account can still be used during this process.
    }
    if (generation != _generation) {
      throw const ApiFailure('The session changed. Sign in again.');
    }
    session.value = next;
  }

  Future<void> signOut() async {
    final previous = session.value;
    try {
      if (previous != null) {
        final device = pushDeviceId;
        if (device != null) {
          try {
            await request('DELETE', '/devices/$device');
          } on ApiFailure {
            // Continue revoking the authentication session.
          }
        }
        await request(
          'POST',
          '/auth/logout',
          data: {'refreshToken': previous.refreshToken},
          retryUnauthorized: false,
        );
      }
    } finally {
      await clear();
    }
  }

  Future<void> clear() async {
    _generation++;
    session.value = null;
    pushDeviceId = null;
    await _persist(() => _storage.delete(key: _refreshKey));
  }

  Future<ApiSession> _refresh(String token) {
    final existing = _refreshing;
    if (existing != null) return existing;
    final generation = _generation;
    final operation = _rotate(token, generation);
    _refreshing = operation;
    return operation.whenComplete(() {
      if (identical(_refreshing, operation)) _refreshing = null;
    });
  }

  Future<ApiSession> _rotate(String token, int generation) async {
    try {
      final output = await request(
        'POST',
        '/auth/refresh-token',
        authenticated: false,
        data: {'refreshToken': token},
      );
      if (generation != _generation) {
        throw const ApiFailure('The session changed. Sign in again.');
      }
      await establish(jsonObject(output));
      return session.value!;
    } on ApiFailure catch (error) {
      if (generation == _generation &&
          (error.status == 401 || error.status == 403)) {
        await clear();
      }
      rethrow;
    }
  }

  Future<Object?> request(
    String method,
    String path, {
    Object? data,
    Map<String, dynamic>? query,
    bool authenticated = true,
    bool retryUnauthorized = true,
    Map<String, dynamic>? headers,
    CancelToken? cancelToken,
    ProgressCallback? onSendProgress,
  }) async {
    if (!configured) {
      throw const ApiFailure('Configure a valid API_BASE_URL for this build.');
    }
    final initial = authenticated ? session.value : null;
    final correlationId = const Uuid().v4();
    Future<Object?> send(String? accessToken) async {
      final response = await _dio.request<Object?>(
        '$baseUrl$path',
        data: data,
        queryParameters: query,
        options: Options(
          method: method,
          followRedirects: false,
          headers: {
            ...?headers,
            'X-Correlation-ID': correlationId,
            if (accessToken != null) 'Authorization': 'Bearer $accessToken',
          },
        ),
        cancelToken: cancelToken,
        onSendProgress: onSendProgress,
      );
      final raw = response.data;
      if (raw is Map && raw.containsKey('success')) {
        if (raw['success'] != true) {
          throw ApiFailure(raw['message']?.toString() ?? 'Request failed.');
        }
        return raw['data'];
      }
      return raw;
    }

    try {
      try {
        try {
          return await send(initial?.accessToken);
        } on DioException catch (error) {
          final transient =
              error.type == DioExceptionType.connectionTimeout ||
              error.type == DioExceptionType.receiveTimeout ||
              error.response?.statusCode == 503;
          if (method != 'GET' ||
              !transient ||
              cancelToken?.isCancelled == true) {
            rethrow;
          }
          await Future<void>.delayed(const Duration(milliseconds: 350));
          return await send(initial?.accessToken);
        }
      } on DioException catch (error) {
        if (error.response?.statusCode != 401 ||
            initial == null ||
            !retryUnauthorized ||
            data is Stream ||
            data is FormData) {
          rethrow;
        }
        final current = session.value;
        if (current == null || current.userId != initial.userId) rethrow;
        final renewed = identical(current, initial)
            ? await _refresh(initial.refreshToken)
            : current;
        return await send(renewed.accessToken);
      }
    } on DioException catch (error) {
      throw _failure(error);
    }
  }

  ApiFailure _failure(DioException error) {
    final status = error.response?.statusCode;
    Object? payload = error.response?.data;
    if (payload is String) {
      try {
        payload = jsonDecode(payload);
      } on FormatException {
        payload = null;
      }
    }
    final traceId = payload is Map
        ? (payload['traceId'] as String? ??
              error.response?.headers.value('X-Correlation-ID'))
        : error.response?.headers.value('X-Correlation-ID');
    if (payload is Map) {
      final code = payload['code'];
      final failureCode = code is String ? code : null;
      final errors = payload['errors'];
      if (errors is Map) {
        final messages = errors.values.expand(
          (value) => value is List ? value : [value],
        );
        if (messages.isNotEmpty) {
          return ApiFailure(
            messages.join('\n'),
            status: status,
            traceId: traceId,
            code: failureCode,
          );
        }
      }
      final detail =
          payload['detail'] ?? payload['message'] ?? payload['title'];
      if (detail is String && detail.isNotEmpty) {
        return ApiFailure(
          detail,
          status: status,
          traceId: traceId,
          code: failureCode,
        );
      }
    }
    return ApiFailure(
      switch (status) {
        401 => 'Sign in again to continue.',
        403 => 'You do not have access to this action.',
        404 => 'This item is no longer available.',
        429 => 'Too many requests. Try again shortly.',
        final int code when code >= 500 =>
          'The service is temporarily unavailable.',
        _ =>
          error.type == DioExceptionType.cancel
              ? 'Request cancelled.'
              : 'Could not complete the request. Check your connection.',
      },
      status: status,
      traceId: traceId,
    );
  }
}
