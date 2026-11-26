import 'package:firebase_core/firebase_core.dart';
import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:permission_handler/permission_handler.dart';
import 'package:ratispar/authenticationScreen/login_screen.dart';
import 'package:ratispar/homeScreen/home_screen.dart';
import 'package:ratispar/repositories/auth_repository.dart';
import 'package:ratispar/repositories/notification_repository.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/view_models/auth_view_model.dart';

Future main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await Firebase.initializeApp(
    options: const FirebaseOptions(
        apiKey: "AIzaSyABOs5zw1kF12_LXAQjIsd0nPYDwT0T89M",
        authDomain: "dating-app-eb8d5.firebaseapp.com",
        projectId: "dating-app-eb8d5",
        storageBucket: "dating-app-eb8d5.appspot.com",
        messagingSenderId: "499981639119",
        appId: "1:499981639119:web:109497be6852a5666146ba"),
  );
  final profiles = Get.put(ProfileRepository(), permanent: true);
  Get.put(NotificationRepository(profiles), permanent: true);
  Get.put(AuthViewModel(AuthRepository()), permanent: true);

  await Permission.notification.isDenied.then((value) {
    if (value) {
      Permission.notification.request();
    }
  });
  runApp(const MyApp());
}

class MyApp extends StatelessWidget {
  const MyApp({super.key});

  @override
  Widget build(BuildContext context) {
    return GetMaterialApp(
      title: 'ratispar',
      theme: ThemeData.dark().copyWith(scaffoldBackgroundColor: Colors.black),
      debugShowCheckedModeBanner: false,
      home: Obx(() {
        final userId = Get.find<AuthViewModel>().userId.value;
        return userId == null
            ? const LoginScreen()
            : HomeScreen(key: ValueKey(userId), userId: userId);
      }),
    );
  }
}
