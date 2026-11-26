import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/view_models/discovery_view_model.dart';
import 'package:ratispar/tabScreens/user_details_screen.dart';

class SwippingScreen extends StatefulWidget {
  const SwippingScreen({super.key, required this.viewModel});

  final DiscoveryViewModel viewModel;

  @override
  State<SwippingScreen> createState() => _SwippingScreenState();
}

class _SwippingScreenState extends State<SwippingScreen> {
  DiscoveryViewModel get viewModel => widget.viewModel;
  final _pages = PageController();

  Future<void> startChattingInWhatsApp(String phoneNumber) async {
    try {
      if (await viewModel.openChat(phoneNumber)) return;
    } on Exception {
      // Show the same message when the platform cannot open WhatsApp.
    }
    if (!mounted) return;
    showDialog<void>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('WhatsApp unavailable'),
        content: const Text('Could not open WhatsApp.'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(),
            child: const Text('OK'),
          ),
        ],
      ),
    );
  }

  void applyFilter() {
    var gender = viewModel.gender;
    var country = viewModel.country;
    var minimumAge = viewModel.minimumAge;
    showDialog(
      context: context,
      builder: (BuildContext context) {
        return StatefulBuilder(
          builder: (BuildContext context, StateSetter setState) {
            return AlertDialog(
              title: const Text("Matching Filter"),
              content: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  //start gender selection
                  const Text("I am looking for a:"),
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: DropdownButton<String>(
                      hint: const Text("Select gender"),
                      value: gender,
                      underline: Container(),
                      items: [
                        "Male",
                        "Female",
                        "Others",
                      ].map((value) {
                        return DropdownMenuItem<String>(
                          value: value,
                          child: Text(
                            value,
                            style: const TextStyle(
                              fontWeight: FontWeight.w500,
                            ),
                          ),
                        );
                      }).toList(),
                      onChanged: (String? value) {
                        setState(() {
                          gender = value;
                        });
                      },
                    ),
                  ),
                  const SizedBox(height: 20),
                  //end gender selection

                  //start Country selection
                  const Text("who lives in:"),
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: DropdownButton<String>(
                      hint: const Text("Select country"),
                      value: country,
                      underline: Container(),
                      items: [
                        "France",
                        "Germany",
                        "UK",
                        "USA",
                        "Canda",
                        "India",
                        "Nepal",
                      ].map((value) {
                        return DropdownMenuItem<String>(
                          value: value,
                          child: Text(
                            value,
                            style: const TextStyle(
                              fontWeight: FontWeight.w500,
                            ),
                          ),
                        );
                      }).toList(),
                      onChanged: (String? value) {
                        setState(() {
                          country = value;
                        });
                      },
                    ),
                  ),
                  const SizedBox(height: 20),
                  //end Country selection

                  //start age selection
                  const Text("who's age is equal to or above:"),
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: DropdownButton<String>(
                      hint: const Text("Select age"),
                      value: minimumAge,
                      underline: Container(),
                      items: ["18", "25", "30", "35", "40", "45", "50", "55"]
                          .map((value) {
                        return DropdownMenuItem<String>(
                          value: value,
                          child: Text(
                            value,
                            style: const TextStyle(
                              fontWeight: FontWeight.w500,
                            ),
                          ),
                        );
                      }).toList(),
                      onChanged: (String? value) {
                        setState(() {
                          minimumAge = value;
                        });
                      },
                    ),
                  ),
                  const SizedBox(height: 20),
                  //end age selection
                ],
              ),
              actions: [
                ElevatedButton(
                  onPressed: () {
                    Get.back();
                    viewModel.gender = gender;
                    viewModel.country = country;
                    viewModel.minimumAge = minimumAge;
                    viewModel.refresh();
                  },
                  child: const Text("Done"),
                ),
              ],
            );
          },
        );
      },
    );
  }

  @override
  void dispose() {
    _pages.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: Obx(
        () {
          final error = viewModel.error.value;
          final matches = viewModel.matches.toList();
          if (error != null && matches.isEmpty) {
            return Center(child: Text(error));
          }
          return PageView.builder(
            itemCount: matches.length,
            controller: _pages,
            scrollDirection: Axis.horizontal,
            itemBuilder: (context, index) {
              final eachProfileInfo = matches[index];
              return SafeArea(
                child: DecoratedBox(
                  decoration: BoxDecoration(
                    image: DecorationImage(
                      image: NetworkImage(
                        eachProfileInfo.imageProfile.toString(),
                      ),
                      fit: BoxFit.cover,
                    ),
                  ),
                  child: Column(
                    children: [
                      //filter icon button
                      Align(
                        alignment: Alignment.topRight,
                        child: Padding(
                          padding: const EdgeInsets.only(top: 8),
                          child: IconButton(
                            onPressed: () {
                              applyFilter();
                            },
                            icon: const Icon(
                              Icons.filter_list,
                              size: 30,
                              color: Colors.white,
                            ),
                          ),
                        ),
                      ),

                      const Spacer(),

                      // start User data
                      GestureDetector(
                        onTap: () {
                          viewModel.interact(
                            eachProfileInfo.uid.toString(),
                            ProfileInteraction.view,
                          );
                          //send user to profile person userDetailScreen
                          Get.to(
                            () => UserDetailsScreen(
                              userID: eachProfileInfo.uid.toString(),
                            ),
                          );
                        },
                        child: Column(
                          children: [
                            //name
                            Text(
                              eachProfileInfo.name.toString(),
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 24,
                                letterSpacing: 4,
                                fontWeight: FontWeight.bold,
                              ),
                            ),

                            //Age - city
                            Text(
                              "${eachProfileInfo.age} ⦿ ${eachProfileInfo.city}",
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 14,
                                letterSpacing: 4,
                              ),
                            ),

                            const SizedBox(
                              height: 4,
                            ),

                            //Profession and religion
                            Row(
                              mainAxisAlignment: MainAxisAlignment.center,
                              children: [
                                // profession
                                ElevatedButton(
                                  onPressed: () {},
                                  style: ElevatedButton.styleFrom(
                                    backgroundColor: Colors.white30,
                                    shape: RoundedRectangleBorder(
                                      borderRadius: BorderRadius.circular(16),
                                    ),
                                  ),
                                  child: Text(
                                    eachProfileInfo.profession.toString(),
                                    style: const TextStyle(
                                      color: Colors.white,
                                      fontSize: 14,
                                    ),
                                  ),
                                ),

                                const SizedBox(
                                  width: 10,
                                ),

                                // religion
                                ElevatedButton(
                                  onPressed: () {},
                                  style: ElevatedButton.styleFrom(
                                    backgroundColor: Colors.white30,
                                    shape: RoundedRectangleBorder(
                                      borderRadius: BorderRadius.circular(16),
                                    ),
                                  ),
                                  child: Text(
                                    eachProfileInfo.religion.toString(),
                                    style: const TextStyle(
                                      color: Colors.white,
                                      fontSize: 14,
                                    ),
                                  ),
                                ),
                              ],
                            ),

                            //country and ethnicity
                            Row(
                              mainAxisAlignment: MainAxisAlignment.center,
                              children: [
                                // country
                                ElevatedButton(
                                  onPressed: () {},
                                  style: ElevatedButton.styleFrom(
                                    backgroundColor: Colors.white30,
                                    shape: RoundedRectangleBorder(
                                      borderRadius: BorderRadius.circular(16),
                                    ),
                                  ),
                                  child: Text(
                                    eachProfileInfo.country.toString(),
                                    style: const TextStyle(
                                      color: Colors.white,
                                      fontSize: 14,
                                    ),
                                  ),
                                ),

                                const SizedBox(
                                  width: 10,
                                ),

                                // ethnicity
                                ElevatedButton(
                                  onPressed: () {},
                                  style: ElevatedButton.styleFrom(
                                    backgroundColor: Colors.white30,
                                    shape: RoundedRectangleBorder(
                                      borderRadius: BorderRadius.circular(16),
                                    ),
                                  ),
                                  child: Text(
                                    eachProfileInfo.ethnicity.toString(),
                                    style: const TextStyle(
                                      color: Colors.white,
                                      fontSize: 14,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ],
                        ),
                      ),
                      // end User data

                      const SizedBox(
                        height: 14,
                      ),

                      //start image button - favorite - chat - like
                      Row(
                        mainAxisAlignment: MainAxisAlignment.spaceEvenly,
                        children: [
                          //favorite button
                          GestureDetector(
                            onTap: () {
                              viewModel.interact(
                                eachProfileInfo.uid.toString(),
                                ProfileInteraction.favorite,
                              );
                            },
                            child: Image.asset(
                              "images/favorite.png",
                              width: 60,
                            ),
                          ),

                          const SizedBox(
                            width: 6,
                          ),

                          //chat button
                          GestureDetector(
                            onTap: () {
                              startChattingInWhatsApp(
                                eachProfileInfo.phoneNo.toString(),
                              );
                            },
                            child: Image.asset(
                              "images/chat.png",
                              width: 60,
                            ),
                          ),

                          const SizedBox(
                            width: 6,
                          ),

                          //like button
                          GestureDetector(
                            onTap: () {
                              viewModel.interact(
                                eachProfileInfo.uid.toString(),
                                ProfileInteraction.like,
                              );
                            },
                            child: Image.asset(
                              "images/like.png",
                              width: 60,
                            ),
                          ),
                        ],
                      ),
                      //end image button - favorite - chat - like

                      const SizedBox(
                        height: 14,
                      ),
                    ],
                  ),
                ),
              );
            },
          );
        },
      ),
    );
  }
}
