import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:ratispar/core/api_client.dart';
import 'package:ratispar/core/api_repository.dart';
import 'package:ratispar/features/auth_view_model.dart';
import 'package:ratispar/features/discovery_screen.dart';
import 'package:ratispar/features/verification_view_model.dart';
import 'package:ratispar/features/recovery_view_model.dart';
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
      expect(
        find.bySemanticsLabel('Welcome to ratispar. Connect, Match, Belong.'),
        findsOneWidget,
      );
      await tester.tap(find.text('Sign in'));
      await tester.pumpAndSettle();
      expect(find.text('Welcome back'), findsOneWidget);
      expect(
        find.text('This build needs an API_BASE_URL before you can sign in.'),
        findsOneWidget,
      );
      await tester.pageBack();
      await tester.pumpAndSettle();
      await tester.tap(find.text('Create an account'));
      await tester.pumpAndSettle();
      expect(find.text('Create your account'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'Auth cards scroll and support password visibility on a narrow phone',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(320, 568));
      addTearDown(() => tester.binding.setSurfaceSize(null));
      final model = SessionViewModel(ApiRepository(ApiClient('')));
      await model.restore();
      await tester.pumpWidget(MyApp(model));

      await tester.tap(find.text('Create an account'));
      await tester.pumpAndSettle();
      expect(find.byType(Card), findsOneWidget);
      final password = find.widgetWithText(TextFormField, 'Password');
      await tester.ensureVisible(password);
      await tester.enterText(password, 'example-password');
      final editable = find.descendant(
        of: password,
        matching: find.byType(EditableText),
      );
      expect(tester.widget<EditableText>(editable).obscureText, isTrue);
      final showPassword = find.byWidgetPredicate(
        (widget) => widget is IconButton && widget.tooltip == 'Show password',
      );
      await tester.pumpAndSettle();
      await Scrollable.ensureVisible(
        tester.element(showPassword),
        alignment: 0.5,
      );
      await tester.tap(showPassword);
      await tester.pumpAndSettle();
      expect(tester.widget<EditableText>(editable).obscureText, isFalse);

      final signIn = find.text('Back to sign in');
      await tester.ensureVisible(signIn);
      await tester.tap(signIn);
      await tester.pumpAndSettle();
      expect(find.text('Welcome back'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  test(
    'Registration and account recovery use the API request contracts',
    () async {
      final requests = <RequestOptions>[];
      final dio = Dio()
        ..interceptors.add(
          InterceptorsWrapper(
            onRequest: (request, handler) {
              requests.add(request);
              handler.resolve(
                Response(
                  requestOptions: request,
                  data: {
                    'success': true,
                    'data': request.path.endsWith('/register')
                        ? {'emailConfirmationRequired': true}
                        : null,
                  },
                ),
              );
            },
          ),
        );
      final repository = ApiRepository(
        ApiClient('https://api.example.test/api/v1', transport: dio),
      );
      final session = SessionViewModel(repository);
      expect(
        await session.register(
          email: ' member@example.test ',
          username: ' member ',
          firstName: ' Alex ',
          password: 'Password!23',
          birthday: DateTime(1999, 4, 3),
          gender: 'Unspecified',
          termsAccepted: true,
          sensitiveConsent: false,
        ),
        isTrue,
      );
      expect(repository.currentSession, isNull);
      expect(requests.single.path, endsWith('/auth/register'));
      expect(requests.single.data, containsPair('userName', 'member'));
      expect(requests.single.data, containsPair('dateOfBirth', '1999-04-03'));
      expect(
        requests.single.data,
        containsPair('consentToSensitiveDataProcessing', false),
      );

      final recovery = RecoveryViewModel(
        repository,
        Uri.https('app.example.test', '/reset-password', {
          'email': 'member@example.test',
          'token': 'token+/',
        }),
      );
      await recovery.submit('NewPassword!23');
      expect(recovery.done.value, isTrue);
      expect(requests.last.path, endsWith('/auth/reset-password'));
      expect(requests.last.data, {
        'email': 'member@example.test',
        'token': 'token+/',
        'newPassword': 'NewPassword!23',
      });
    },
  );

  test(
    'MFA_REQUIRED opens the authenticator step for the next sign-in attempt',
    () async {
      final dio = Dio()
        ..interceptors.add(
          InterceptorsWrapper(
            onRequest: (request, handler) {
              if ((request.data as Map)['mfaCode'] == '123456') {
                handler.resolve(
                  Response(
                    requestOptions: request,
                    data: {'success': true, 'data': auth('access', 'refresh')},
                  ),
                );
              } else {
                handler.reject(
                  DioException(
                    requestOptions: request,
                    response: Response(
                      requestOptions: request,
                      statusCode: 401,
                      data: {
                        'code': 'MFA_REQUIRED',
                        'detail': 'Enter your code.',
                      },
                    ),
                  ),
                );
              }
            },
          ),
        );
      final repository = ApiRepository(
        ApiClient('https://api.example.test/api/v1', transport: dio),
      );
      final model = SessionViewModel(repository);
      await expectLater(
        model.signIn('member', 'password', null),
        throwsA(isA<ApiFailure>()),
      );
      expect(model.authenticatorRequired.value, isTrue);
      await model.signIn('member', 'password', '123456');
      expect(model.authenticatorRequired.value, isFalse);
      expect(model.currentSession?.userId, 'user-id');
    },
  );

  testWidgets('Discovery offers a location opt-in for LOCATION_REQUIRED', (
    tester,
  ) async {
    final dio = Dio()
      ..interceptors.add(
        InterceptorsWrapper(
          onRequest: (request, handler) {
            handler.reject(
              DioException(
                requestOptions: request,
                response: Response(
                  requestOptions: request,
                  statusCode: 409,
                  data: {
                    'code': 'LOCATION_REQUIRED',
                    'detail': 'Location is required.',
                  },
                ),
              ),
            );
          },
        ),
      );
    final client = ApiClient('https://api.example.test/api/v1', transport: dio);
    await client.establish(auth('access', 'refresh'));

    await tester.pumpWidget(
      MaterialApp(
        home: DiscoveryScreen(ApiRepository(client), openChat: (_, _) {}),
      ),
    );
    await tester.pumpAndSettle();
    await tester.tap(find.text('Share location'));
    await tester.pumpAndSettle();
    expect(find.text('Share your location?'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();
    expect(find.text('Share location'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  test(
    'Selfie evidence is submitted after the API reports it can be reviewed',
    () async {
      final actions = <String>[];
      final dio = Dio()
        ..interceptors.add(
          InterceptorsWrapper(
            onRequest: (request, handler) {
              final path = request.path.split('/api/v1').last;
              final action = '${request.method} $path';
              actions.add(action);
              final response = switch (action) {
                'POST /media/uploads' => {
                  'uploadId': 'upload',
                  'mode': 'Direct',
                },
                'POST /media/uploads/upload/complete' => {'mediaId': 'selfie'},
                'GET /media/selfie/status' => {'status': 'PendingModeration'},
                'GET /verifications/me' => <Json>[],
                _ => null,
              };
              if (action == 'POST /verifications') {
                expect(request.data, {
                  'type': 'Selfie',
                  'evidenceMediaId': 'selfie',
                });
              }
              handler.resolve(
                Response(
                  requestOptions: request,
                  data: {'success': true, 'data': response},
                ),
              );
            },
          ),
        );
      final client = ApiClient(
        'https://api.example.test/api/v1',
        transport: dio,
      );
      await client.establish(auth('access', 'refresh'));
      final model = VerificationViewModel(ApiRepository(client));
      await model.reload();
      actions.clear();

      expect(
        await model.submit(
          XFile.fromData(
            Uint8List.fromList([1, 2, 3]),
            name: 'selfie.jpg',
            mimeType: 'image/jpeg',
          ),
        ),
        isTrue,
      );
      await model.reload();
      expect(actions, [
        'POST /media/uploads',
        'PUT /media/uploads/upload/content',
        'POST /media/uploads/upload/complete',
        'GET /media/selfie/status',
        'POST /verifications',
        'GET /verifications/me',
        'GET /verifications/me',
      ]);
      expect(model.hasEvidence, isFalse);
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
                  'code': 'VALIDATION_FAILED',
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
        isA<ApiFailure>()
            .having(
              (failure) => failure.message,
              'message',
              'Enter a valid email.',
            )
            .having((failure) => failure.code, 'code', 'VALIDATION_FAILED'),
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
