import 'package:flutter/material.dart';
import 'package:flutter_image_slider/carousel.dart';
import 'package:get/get.dart';
import 'package:ratispar/accountSettingScreen/account_settings_screen.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/view_models/auth_view_model.dart';
import 'package:ratispar/view_models/profile_view_model.dart';

class UserDetailsScreen extends StatefulWidget {
  final String? userID;
  const UserDetailsScreen({
    super.key,
    this.userID,
  });

  @override
  // ignore: library_private_types_in_public_api
  State<UserDetailsScreen> createState() => _UserDetailsScreenState();
}

class _UserDetailsScreenState extends State<UserDetailsScreen> {
  static const _placeholder =
      'https://firebasestorage.googleapis.com/v0/b/dating-app-eb8d5.appspot.com/o/Place%20Holder%2Fprofile_avatar.jpg?alt=media&token=83b4c24a-2204-4e85-ad1c-8d82308c76cc';
  final _auth = Get.find<AuthViewModel>();
  late final _viewModel = ProfileViewModel(
    Get.find<ProfileRepository>(),
    widget.userID ?? _auth.userId.value!,
  );

  @override
  void initState() {
    super.initState();
    _viewModel.load();
  }

  @override
  void dispose() {
    _viewModel.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Obx(() => _buildProfile(context));

  Widget _buildProfile(BuildContext context) {
    final currentUserID = _auth.userId.value;
    final fields = _viewModel.fields;
    final error = _viewModel.error.value;
    final urlImage1 = fields['urlImage1']?.toString() ?? _placeholder;
    final urlImage2 = fields['urlImage2']?.toString() ?? _placeholder;
    final urlImage3 = fields['urlImage3']?.toString() ?? _placeholder;
    final urlImage4 = fields['urlImage4']?.toString() ?? _placeholder;
    final urlImage5 = fields['urlImage5']?.toString() ?? _placeholder;
    final name = fields['name']?.toString() ?? '';
    final age = fields['age']?.toString() ?? '';
    final gender = fields['gender']?.toString() ?? '';
    final phoneNo = fields['phoneNo']?.toString() ?? '';
    final city = fields['city']?.toString() ?? '';
    final country = fields['country']?.toString() ?? '';
    final profileHeading = fields['profileHeading']?.toString() ?? '';
    final lookingForInaPartner =
        fields['lookingForInaPartner']?.toString() ?? '';
    final height = fields['height']?.toString() ?? '';
    final weight = fields['weight']?.toString() ?? '';
    final bodyType = fields['bodyType']?.toString() ?? '';
    final drink = fields['drink']?.toString() ?? '';
    final smoke = fields['smoke']?.toString() ?? '';
    final martialStatus = fields['martialStatus']?.toString() ?? '';
    final haveChildren = fields['haveChildren']?.toString() ?? '';
    final noOfChildren = fields['noOfChildren']?.toString() ?? '';
    final profession = fields['profession']?.toString() ?? '';
    final employmentStatus = fields['employmentStatus']?.toString() ?? '';
    final income = fields['income']?.toString() ?? '';
    final livingSituatin = fields['livingSituatin']?.toString() ?? '';
    final willingToRelocate = fields['willingToRelocate']?.toString() ?? '';
    final relationshipYouAreLookingFor =
        fields['relationshipYouAreLookingFor']?.toString() ?? '';
    final nationality = fields['nationality']?.toString() ?? '';
    final education = fields['education']?.toString() ?? '';
    final languageSpoken = fields['languageSpoken']?.toString() ?? '';
    final religion = fields['religion']?.toString() ?? '';
    final ethnicity = fields['ethnicity']?.toString() ?? '';

    return Scaffold(
      appBar: AppBar(
        title: const Text(
          "User Profile",
          style: TextStyle(
            color: Colors.white,
          ),
        ),
        centerTitle: true,
        //automaticallyImplyLeading: _viewModel.userId == currentUserID ? false : true,
        leading: _viewModel.userId != currentUserID
            ? IconButton(
                onPressed: () {
                  Get.back();
                },
                icon: const Icon(
                  Icons.arrow_back_outlined,
                  size: 30,
                ),
              )
            : Container(),
        actions: [
          _viewModel.userId == currentUserID
              ? Row(
                  children: [
                    IconButton(
                      onPressed: () async {
                        final saved = await Get.to<bool>(
                          () => const AccountSettingsScreen(),
                        );
                        if (mounted && saved == true) _viewModel.load();
                      },
                      icon: const Icon(
                        Icons.settings,
                        size: 30,
                      ),
                    ),
                    IconButton(
                      onPressed: () async {
                        try {
                          await _auth.signOut();
                        } catch (failure) {
                          if (mounted)
                            Get.snackbar('Sign-out failed', failure.toString());
                        }
                      },
                      icon: const Icon(
                        Icons.logout,
                        size: 30,
                      ),
                    ),
                  ],
                )
              : Container(),
        ],
      ),
      body: error != null
          ? Center(child: Text(error))
          : SingleChildScrollView(
              child: Padding(
                padding: const EdgeInsets.all(30),
                child: Column(
                  children: [
                    //image slider
                    SizedBox(
                      height: MediaQuery.of(context).size.height * 0.4,
                      width: MediaQuery.of(context).size.width,
                      child: Padding(
                        padding: const EdgeInsets.all(2),
                        child: Carousel(
                          indicatorBarColor: Colors.black.withOpacity(0.3),
                          autoScrollDuration: const Duration(seconds: 2),
                          animationPageDuration:
                              const Duration(milliseconds: 500),
                          activateIndicatorColor: Colors.green,
                          animationPageCurve: Curves.easeIn,
                          indicatorBarHeight: 30,
                          indicatorHeight: 10,
                          indicatorWidth: 10,
                          unActivatedIndicatorColor: Colors.grey,
                          stopAtEnd: false,
                          autoScroll: true,
                          items: [
                            Image.network(
                              urlImage1,
                              fit: BoxFit.cover,
                            ),
                            Image.network(
                              urlImage2,
                              fit: BoxFit.cover,
                            ),
                            Image.network(
                              urlImage3,
                              fit: BoxFit.cover,
                            ),
                            Image.network(
                              urlImage4,
                              fit: BoxFit.cover,
                            ),
                            Image.network(
                              urlImage5,
                              fit: BoxFit.cover,
                            ),
                          ],
                        ),
                      ),
                    ),
                    //end of image slider

                    const SizedBox(
                      height: 10,
                    ),

                    //start personal info
                    const SizedBox(
                      height: 30,
                    ),
                    _buildMainTitle("Personal Info:"),
                    const Divider(
                      color: Colors.white,
                      thickness: 2,
                    ),
                    Container(
                      color: Colors.black,
                      padding: const EdgeInsets.all(20),
                      child: Table(
                        children: [
                          //Personal info
                          //name
                          _buildDataTableRow("Name: ", name),
                          _buildTableRowspacing(),

                          //age
                          _buildDataTableRow("Age: ", age),
                          _buildTableRowspacing(),

                          //gender
                          _buildDataTableRow("Gender: ", gender),
                          _buildTableRowspacing(),

                          //phone no
                          _buildDataTableRow("PhoneNo: ", phoneNo),
                          _buildTableRowspacing(),

                          //City
                          _buildDataTableRow("City: ", city),
                          _buildTableRowspacing(),

                          //Country
                          _buildDataTableRow("Country: ", country),
                          _buildTableRowspacing(),

                          //Profile heading
                          _buildDataTableRow(
                              "Profile heading: ", profileHeading),
                          _buildTableRowspacing(),

                          //looking for
                          _buildDataTableRow(
                              "Looking for: ", lookingForInaPartner),
                          _buildTableRowspacing(),
                        ],
                      ),
                    ),
                    //end start personal info

                    //start Appearance
                    const SizedBox(
                      height: 30,
                    ),
                    _buildMainTitle("Appearance:"),
                    const Divider(
                      color: Colors.white,
                      thickness: 2,
                    ),
                    Container(
                      color: Colors.black,
                      padding: const EdgeInsets.all(20),
                      child: Table(
                        children: [
                          //Height
                          _buildDataTableRow("Height: ", height),
                          _buildTableRowspacing(),

                          //Weight
                          _buildDataTableRow("Weight: ", weight),
                          _buildTableRowspacing(),

                          //boy type
                          _buildDataTableRow("Body Type: ", bodyType),
                          _buildTableRowspacing(),
                        ],
                      ),
                    ),
                    //end Appearance

                    //start Life style
                    const SizedBox(
                      height: 30,
                    ),
                    _buildMainTitle("Life style:"),
                    const Divider(
                      color: Colors.white,
                      thickness: 2,
                    ),
                    Container(
                      color: Colors.black,
                      padding: const EdgeInsets.all(20),
                      child: Table(
                        children: [
                          //Drink
                          _buildDataTableRow("Drink: ", drink),
                          _buildTableRowspacing(),

                          //Smoke
                          _buildDataTableRow("Smoke: ", smoke),
                          _buildTableRowspacing(),

                          //Married
                          _buildDataTableRow("Married: ", martialStatus),
                          _buildTableRowspacing(),

                          //Childresn
                          _buildDataTableRow("Have Children: ", haveChildren),
                          _buildTableRowspacing(),

                          //Noof child
                          _buildDataTableRow("No of Children: ", noOfChildren),
                          _buildTableRowspacing(),

                          //Profession
                          _buildDataTableRow("Profession: ", profession),
                          _buildTableRowspacing(),

                          //empoyment
                          _buildDataTableRow(
                              "Employment Status: ", employmentStatus),
                          _buildTableRowspacing(),

                          //income
                          _buildDataTableRow("Income: ", income),
                          _buildTableRowspacing(),

                          //Living situation
                          _buildDataTableRow(
                              "Living Situation: ", livingSituatin),
                          _buildTableRowspacing(),

                          //Willing to reloacate
                          _buildDataTableRow(
                              "Willing to Relocate: ", willingToRelocate),
                          _buildTableRowspacing(),

                          //looking relationship
                          _buildDataTableRow("Looking Relationship: ",
                              relationshipYouAreLookingFor),
                          _buildTableRowspacing(),
                        ],
                      ),
                    ),
                    //end Life style

                    //start Background - Cultureal values
                    const SizedBox(
                      height: 30,
                    ),
                    _buildMainTitle("Background - Cultureal values:"),
                    const Divider(
                      color: Colors.white,
                      thickness: 2,
                    ),
                    Container(
                      color: Colors.black,
                      padding: const EdgeInsets.all(20),
                      child: Table(
                        children: [
                          //Nationality
                          _buildDataTableRow("Nationality: ", nationality),
                          _buildTableRowspacing(),

                          //Education
                          _buildDataTableRow("Education: ", education),
                          _buildTableRowspacing(),

                          //Language Spoken
                          _buildDataTableRow(
                              "Language Spoken: ", languageSpoken),
                          _buildTableRowspacing(),

                          //religion
                          _buildDataTableRow("Religion: ", religion),
                          _buildTableRowspacing(),

                          //ethnicity
                          _buildDataTableRow("Ethnicity: ", ethnicity),
                          _buildTableRowspacing(),
                        ],
                      ),
                    ),
                    //end Background - Cultureal values
                  ],
                ),
              ),
            ),
    );
  }

  Align _buildMainTitle(String title) {
    return Align(
      alignment: Alignment.topLeft,
      child: Text(
        title,
        style: const TextStyle(
          color: Colors.white,
          fontSize: 22,
          fontWeight: FontWeight.bold,
        ),
      ),
    );
  }

  TableRow _buildDataTableRow(String title, String data) {
    return TableRow(
      children: [
        Text(
          title,
          style: const TextStyle(
            color: Colors.white,
            fontSize: 18,
          ),
        ),
        Text(
          data,
          style: const TextStyle(
            color: Colors.white,
            fontSize: 18,
          ),
        )
      ],
    );
  }

  TableRow _buildTableRowspacing() {
    return const TableRow(
      children: [
        Text(""),
        Text(""),
      ],
    );
  }
}
