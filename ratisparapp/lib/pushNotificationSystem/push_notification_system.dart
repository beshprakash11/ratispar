import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:ratispar/tabScreens/user_details_screen.dart';

Future<void> showProfileNotification(
  BuildContext context,
  String senderId,
  Map<String, dynamic> profile,
) {
  return showDialog<void>(
    context: context,
    builder: (context) => _notificationDialog(
      context,
      senderId,
      profile['imageProfile']?.toString() ?? '',
      profile['name']?.toString() ?? '',
      profile['age']?.toString() ?? '',
      profile['city']?.toString() ?? '',
      profile['country']?.toString() ?? '',
      profile['profession']?.toString() ?? '',
    ),
  );
}

Widget _notificationDialog(
  BuildContext context,
  String senderID,
  String profileImage,
  String name,
  String age,
  String city,
  String country,
  String profession,
) {
  return Dialog(
    child: GridTile(
      child: Padding(
        padding: const EdgeInsets.all(2),
        child: SizedBox(
          height: 300,
          child: Card(
            color: Colors.blue.shade200,
            child: DecoratedBox(
              decoration: BoxDecoration(
                image: DecorationImage(
                  image: NetworkImage(
                    profileImage,
                  ),
                  fit: BoxFit.cover,
                ),
              ),
              child: Padding(
                padding: const EdgeInsets.all(8),
                child: Center(
                  child: Column(
                    mainAxisAlignment: MainAxisAlignment.start,
                    children: [
                      // name and age
                      Text(
                        name + " - " + age.toString(),
                        style: const TextStyle(
                          color: Colors.white,
                          fontSize: 16,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                      const SizedBox(
                        height: 8,
                      ),

                      // location
                      Row(
                        children: [
                          const Icon(
                            Icons.location_on_outlined,
                            color: Colors.white,
                            size: 16,
                          ),
                          const SizedBox(
                            width: 2,
                          ),
                          Expanded(
                            child: Text(
                              city + ", " + country.toString(),
                              maxLines: 4,
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 14,
                              ),
                            ),
                          ),
                        ],
                      ),

                      const Spacer(),

                      // routing to user detail screen
                      Row(
                        children: [
                          Center(
                            child: ElevatedButton(
                              onPressed: () {
                                Get.back();
                                Get.to(
                                  () => UserDetailsScreen(
                                    userID: senderID,
                                  ),
                                );
                              },
                              style: ElevatedButton.styleFrom(
                                backgroundColor: Colors.green,
                              ),
                              child: const Text(
                                "View Profile",
                              ),
                            ),
                          ),
                          Center(
                            child: ElevatedButton(
                              onPressed: () {
                                Get.back();
                              },
                              style: ElevatedButton.styleFrom(
                                backgroundColor: Colors.redAccent,
                              ),
                              child: const Text(
                                "Close",
                              ),
                            ),
                          )
                        ],
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    ),
  );
}
