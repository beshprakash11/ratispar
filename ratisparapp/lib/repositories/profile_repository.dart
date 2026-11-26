import 'package:cloud_firestore/cloud_firestore.dart';
import 'package:firebase_storage/firebase_storage.dart';
import 'package:image_picker/image_picker.dart';
import 'package:ratispar/models/person.dart';

enum ProfileInteraction { view, favorite, like }

class ProfileRepository {
  CollectionReference<Map<String, dynamic>> get _users =>
      FirebaseFirestore.instance.collection('users');

  Future<Map<String, dynamic>?> read(String userId) async =>
      (await _users.doc(userId).get()).data();

  Future<void> update(String userId, Map<String, dynamic> fields) =>
      _users.doc(userId).update(fields);

  Future<String> uploadPhoto(String userId, int index, XFile image) async {
    final reference = FirebaseStorage.instance.ref(
      'images/${DateTime.now().microsecondsSinceEpoch}_${userId}_$index.jpg',
    );
    await reference.putData(await image.readAsBytes());
    return reference.getDownloadURL();
  }

  Stream<List<Person>> watchMatches(
    String userId, {
    String? gender,
    String? country,
    int? minimumAge,
  }) {
    final query = gender == null || country == null || minimumAge == null
        ? _users.where('uid', isNotEqualTo: userId)
        : _users
            .where('gender', isEqualTo: gender.toLowerCase())
            .where('country', isEqualTo: country)
            .where('age', isGreaterThanOrEqualTo: minimumAge);
    return query.snapshots().map(
          (snapshot) => snapshot.docs
              .where((doc) => doc.id != userId && doc.data()['uid'] != userId)
              .map((doc) => Person.fromJson(doc.data()))
              .toList(),
        );
  }

  Future<List<Map<String, dynamic>>> interactions(
    String userId,
    ProfileInteraction interaction, {
    required bool sent,
  }) async {
    final suffix = sent ? 'Sent' : 'Received';
    final links =
        await _users.doc(userId).collection('${interaction.name}$suffix').get();
    if (links.docs.isEmpty) return [];
    final ids = links.docs.map((doc) => doc.id).toSet();
    final profiles = await _users.get();
    return profiles.docs
        .map((doc) => doc.data())
        .where((profile) => ids.contains(profile['uid']))
        .toList();
  }

  Future<bool> recordInteraction(
    String userId,
    String recipientId,
    ProfileInteraction interaction,
  ) {
    final received = _users
        .doc(recipientId)
        .collection('${interaction.name}Received')
        .doc(userId);
    final sent = _users
        .doc(userId)
        .collection('${interaction.name}Sent')
        .doc(recipientId);

    return FirebaseFirestore.instance.runTransaction((transaction) async {
      final existing = await transaction.get(received);
      if (!existing.exists) {
        transaction.set(received, {});
        transaction.set(sent, {});
        return true;
      }
      if (interaction != ProfileInteraction.view) {
        transaction.delete(received);
        transaction.delete(sent);
      }
      return false;
    });
  }
}
