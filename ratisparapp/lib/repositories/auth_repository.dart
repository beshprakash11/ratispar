import 'package:cloud_firestore/cloud_firestore.dart';
import 'package:firebase_auth/firebase_auth.dart';
import 'package:firebase_storage/firebase_storage.dart';
import 'package:image_picker/image_picker.dart';

class AuthRepository {
  String? get currentUserId => FirebaseAuth.instance.currentUser?.uid;

  Stream<String?> get userIds =>
      FirebaseAuth.instance.authStateChanges().map((user) => user?.uid);

  Future<void> signIn(String email, String password) async {
    await FirebaseAuth.instance.signInWithEmailAndPassword(
      email: email,
      password: password,
    );
  }

  Future<void> signOut() => FirebaseAuth.instance.signOut();

  Future<void> register({
    required XFile imageProfile,
    required String email,
    required String password,
    required Map<String, dynamic> profile,
  }) async {
    final credential =
        await FirebaseAuth.instance.createUserWithEmailAndPassword(
      email: email,
      password: password,
    );
    final user = credential.user!;
    final image = FirebaseStorage.instance.ref('Profile Images/${user.uid}');
    try {
      await image.putData(await imageProfile.readAsBytes());
      final urlOfDownloadedImage = await image.getDownloadURL();
      await FirebaseFirestore.instance.collection('users').doc(user.uid).set({
        ...profile,
        'uid': user.uid,
        'imageProfile': urlOfDownloadedImage,
        'email': email,
        'publishedDateTime': DateTime.now().microsecondsSinceEpoch,
      });
    } catch (_) {
      try {
        await image.delete();
      } on FirebaseException {
        // The upload may not have completed.
      }
      try {
        await user.delete();
      } finally {
        await signOut();
      }
      rethrow;
    }
  }
}
