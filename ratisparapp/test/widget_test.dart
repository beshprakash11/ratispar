import 'dart:async';
import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:ratispar/core/api_client.dart';
import 'package:ratispar/core/api_repository.dart';
import 'package:ratispar/features/auth_screen.dart';
import 'package:ratispar/features/paged_view_model.dart';
import 'package:ratispar/main.dart';

Json auth(String access, String refresh) => {
  'accessToken': access,
  'refreshToken': refresh,
  'user': {'id': 'user-id'},
};

class _PagedRepository extends ApiRepository {
  _PagedRepository() : super(ApiClient(''));
  final requests = <Completer<ApiPage>>[];

  @override
  Future<ApiPage> page(String path, {String? cursor, Json? filters}) {
    final request = Completer<ApiPage>();
    requests.add(request);
    return request.future;
  }
}

void main() {
  setUp(() => FlutterSecureStorage.setMockInitialValues({}));

  testWidgets(
    'Shows sign-in and registration without Firebase authentication',
    (tester) async {
      final model = SessionViewModel(ApiRepository(ApiClient('')));
      await model.restore();
      await tester.pumpWidget(MyApp(model));
      expect(find.text('Welcome back'), findsOneWidget);
      expect(
        find.text('This build needs an API_BASE_URL before you can sign in.'),
        findsOneWidget,
      );
      await tester.ensureVisible(find.text('Create an account'));
      await tester.tap(find.text('Create an account'));
      await tester.pumpAndSettle();
      expect(find.text('Create your account'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  test('Concurrent unauthorized requests rotate the token once', () async {
    final dio = Dio();
    final refreshStarted = Completer<void>();
    final allowRefresh = Completer<void>();
    var refreshes = 0;
    dio.interceptors.add(
      InterceptorsWrapper(
        onRequest: (request, handler) async {
          if (request.path.endsWith('/auth/refresh-token')) {
            refreshes++;
            refreshStarted.complete();
            await allowRefresh.future;
            handler.resolve(
              Response(
                requestOptions: request,
                data: {
                  'success': true,
                  'data': auth('new-access', 'new-refresh'),
                },
              ),
            );
            return;
          }
          if (request.headers['Authorization'] == 'Bearer new-access') {
            handler.resolve(
              Response(
                requestOptions: request,
                data: {'success': true, 'data': request.path},
              ),
            );
            return;
          }
          handler.reject(
            DioException(
              requestOptions: request,
              response: Response(requestOptions: request, statusCode: 401),
            ),
          );
        },
      ),
    );

    final client = ApiClient('https://api.example.test/api/v1', transport: dio);
    await client.establish(auth('old-access', 'old-refresh'));
    final requests = Future.wait([
      client.request('GET', '/users/me'),
      client.request('GET', '/conversations'),
    ]);
    await refreshStarted.future;
    allowRefresh.complete();
    expect(await requests, hasLength(2));
    expect(refreshes, 1);
    expect(client.session.value?.refreshToken, 'new-refresh');
  });

  test('Reads ASP.NET Problem Details and validation errors', () async {
    final dio = Dio();
    dio.interceptors.add(
      InterceptorsWrapper(
        onRequest: (request, handler) {
          handler.reject(
            DioException(
              requestOptions: request,
              response: Response(
                requestOptions: request,
                statusCode: 400,
                data: jsonEncode({
                  'errors': {
                    'email': ['Enter a valid email.'],
                  },
                }),
              ),
            ),
          );
        },
      ),
    );
    final client = ApiClient('https://api.example.test/api/v1', transport: dio);
    await expectLater(
      client.request('POST', '/auth/register', authenticated: false),
      throwsA(
        isA<ApiFailure>().having(
          (failure) => failure.message,
          'message',
          'Enter a valid email.',
        ),
      ),
    );
  });

  test('A stale feed cannot overwrite results for newer filters', () async {
    final repository = _PagedRepository();
    final model = PagedViewModel(repository, '/discovery');
    final older = model.refresh(filters: {'minAge': 18});
    final newer = model.refresh(filters: {'minAge': 25});
    repository.requests[1].complete(
      ApiPage({
        'items': [
          {'id': 'new'},
        ],
      }),
    );
    await newer;
    repository.requests[0].complete(
      ApiPage({
        'items': [
          {'id': 'old'},
        ],
      }),
    );
    await older;
    expect(model.items.single['id'], 'new');
  });
}
