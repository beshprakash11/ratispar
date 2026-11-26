import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:get/get.dart';
import 'package:image_picker/image_picker.dart';
import 'package:ratispar/main.dart';
import 'package:ratispar/models/person.dart';
import 'package:ratispar/repositories/notification_repository.dart';
import 'package:ratispar/repositories/auth_repository.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/tabScreens/swipping_screen.dart';
import 'package:ratispar/view_models/activity_view_model.dart';
import 'package:ratispar/view_models/auth_view_model.dart';

class _AuthRepository extends AuthRepository {
  final changes = StreamController<String?>();
  final registration = Completer<void>();
  String? _userId;

  @override
  String? get currentUserId => _userId;

  @override
  Stream<String?> get userIds => changes.stream;

  void setSession(String? userId) {
    _userId = userId;
    changes.add(userId);
  }

  @override
  Future<void> register({
    required XFile imageProfile,
    required String email,
    required String password,
    required Map<String, dynamic> profile,
  }) async {
    setSession('new-user');
    await registration.future;
  }
}

class _ProfileRepository extends ProfileRepository {
  final sentProfiles = Completer<List<Map<String, dynamic>>>();
  final receivedProfiles = Completer<List<Map<String, dynamic>>>();

  @override
  Stream<List<Person>> watchMatches(
    String userId, {
    String? gender,
    String? country,
    int? minimumAge,
  }) =>
      const Stream.empty();

  @override
  Future<List<Map<String, dynamic>>> interactions(
    String userId,
    ProfileInteraction interaction, {
    required bool sent,
  }) =>
      sent ? sentProfiles.future : receivedProfiles.future;
}

class _NotificationRepository extends NotificationRepository {
  _NotificationRepository(super.profiles);

  @override
  Future<ProfileNotification?> initialMessage() async => null;

  @override
  Stream<ProfileNotification> get foregroundMessages => const Stream.empty();

  @override
  Stream<ProfileNotification> get openedMessages => const Stream.empty();

  @override
  Future<void> registerDevice(String userId) async {}
}

void main() {
  testWidgets('The app switches between login and home as the session changes',
      (tester) async {
    final repository = _AuthRepository();
    final profiles = Get.put<ProfileRepository>(_ProfileRepository());
    Get.put<NotificationRepository>(_NotificationRepository(profiles));
    final viewModel = Get.put(AuthViewModel(repository));
    addTearDown(() async {
      await viewModel.dispose();
      await repository.changes.close();
      Get.reset();
    });

    await tester.pumpWidget(const MyApp());

    expect(find.text('ratispar'), findsOneWidget);
    expect(find.text('Welcome'), findsOneWidget);

    repository.setSession('signed-in-user');
    await tester.pumpAndSettle();
    expect(find.text('Welcome'), findsNothing);
    expect(find.byType(SwippingScreen), findsOneWidget);

    repository.setSession(null);
    await tester.pumpAndSettle();
    expect(find.text('Welcome'), findsOneWidget);
    expect(find.byType(SwippingScreen), findsNothing);
    expect(tester.takeException(), isNull);
  });

  test('Registration waits for the profile write before exposing the session',
      () async {
    final repository = _AuthRepository();
    final viewModel = AuthViewModel(repository);
    addTearDown(() async {
      await viewModel.dispose();
      await repository.changes.close();
    });

    final attempt = viewModel.register(
      imageProfile: XFile('profile.jpg'),
      email: 'new@example.com',
      password: 'password-for-test',
      profile: {'age': '24', 'gender': 'Female'},
    );
    await Future<void>.delayed(Duration.zero);

    expect(viewModel.userId.value, isNull);
    expect(viewModel.busy.value, isTrue);

    repository.registration.complete();
    await attempt;

    expect(viewModel.userId.value, 'new-user');
    expect(viewModel.busy.value, isFalse);
  });

  test('A stale activity request cannot overwrite the selected tab', () async {
    final repository = _ProfileRepository();
    final viewModel =
        ActivityViewModel(repository, 'me', ProfileInteraction.like);
    addTearDown(viewModel.dispose);

    final sent = viewModel.select(sent: true);
    final received = viewModel.select(sent: false);
    repository.receivedProfiles.complete([
      {'uid': 'received'}
    ]);
    await received;
    repository.sentProfiles.complete([
      {'uid': 'sent'}
    ]);
    await sent;

    expect(viewModel.isSent.value, isFalse);
    expect(viewModel.profiles.single['uid'], 'received');
    expect(viewModel.loading.value, isFalse);
  });
}
