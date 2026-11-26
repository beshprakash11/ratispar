import 'package:get/get.dart';
import 'package:flutter/cupertino.dart';
import 'package:flutter/material.dart';
import 'package:flutter/widgets.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/view_models/auth_view_model.dart';
import 'package:ratispar/view_models/activity_view_model.dart';

class FavoriteSentFavoriteRecievedScreen extends StatefulWidget {
  const FavoriteSentFavoriteRecievedScreen({super.key});

  @override
  State<FavoriteSentFavoriteRecievedScreen> createState() =>
      _FavoriteSentFavoriteRecievedScreenState();
}

class _FavoriteSentFavoriteRecievedScreenState
    extends State<FavoriteSentFavoriteRecievedScreen> {
  final viewModel = ActivityViewModel(
    Get.find<ProfileRepository>(),
    Get.find<AuthViewModel>().userId.value!,
    ProfileInteraction.favorite,
  );

  @override
  void initState() {
    super.initState();
    viewModel.select(sent: true);
  }

  @override
  void dispose() {
    viewModel.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Obx(() => _buildActivity(context));

  Widget _buildActivity(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        automaticallyImplyLeading: false,
        title: Row(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            TextButton(
              onPressed: () => viewModel.select(sent: true),
              child: Text(
                "My Favorites",
                style: TextStyle(
                  color: viewModel.isSent.value ? Colors.grey : Colors.white,
                  fontWeight: viewModel.isSent.value
                      ? FontWeight.normal
                      : FontWeight.bold,
                  fontSize: 14,
                ),
              ),
            ),
            const Text(
              "  |  ",
              style: TextStyle(
                color: Colors.grey,
              ),
            ),
            TextButton(
              onPressed: () => viewModel.select(sent: false),
              child: Text(
                "I'm there Favorite!",
                style: TextStyle(
                  color: viewModel.isSent.value ? Colors.white : Colors.grey,
                  fontWeight: viewModel.isSent.value
                      ? FontWeight.bold
                      : FontWeight.normal,
                ),
              ),
            ),
          ],
        ),
        centerTitle: true,
      ),
      body: viewModel.loading.value
          ? const Center(child: CircularProgressIndicator())
          : viewModel.error.value != null
              ? Center(child: Text(viewModel.error.value!))
              : viewModel.profiles.isEmpty
                  ? _buildEmptyScreen()
                  : GridView.count(
                      crossAxisCount: 2,
                      padding: const EdgeInsets.all(8),
                      children: List.generate(
                        viewModel.profiles.length,
                        (index) {
                          return GridTile(
                            child: Card(
                              color: Colors.blue.shade200,
                              child: GestureDetector(
                                onTap: () {},
                                child: DecoratedBox(
                                  decoration: BoxDecoration(
                                    borderRadius: const BorderRadius.all(
                                      Radius.circular(10),
                                    ),
                                    image: DecorationImage(
                                      image: NetworkImage(
                                        viewModel.profiles[index]
                                            ["imageProfile"],
                                      ),
                                      fit: BoxFit.cover,
                                    ),
                                  ),
                                  child: Padding(
                                    padding: const EdgeInsets.all(8),
                                    child: Center(
                                      child: Column(
                                        crossAxisAlignment:
                                            CrossAxisAlignment.start,
                                        children: [
                                          const Spacer(),

                                          //name - age
                                          Text(
                                            "${viewModel.profiles[index]["name"]} • ${viewModel.profiles[index]["age"]}",
                                            maxLines: 2,
                                            style: const TextStyle(
                                              overflow: TextOverflow.ellipsis,
                                              color: Colors.white,
                                              fontSize: 16,
                                              fontWeight: FontWeight.bold,
                                            ),
                                          ),
                                          const SizedBox(
                                            height: 4,
                                          ),

                                          //city-country
                                          Row(
                                            children: [
                                              const Icon(
                                                Icons.location_on_outlined,
                                                color: Colors.white,
                                                size: 16,
                                              ),
                                              Expanded(
                                                child: Text(
                                                  "${viewModel.profiles[index]["city"]}, ${viewModel.profiles[index]["country"]}",
                                                  maxLines: 2,
                                                  style: const TextStyle(
                                                    overflow:
                                                        TextOverflow.ellipsis,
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
                                  ),
                                ),
                              ),
                            ),
                          );
                        },
                      ),
                    ),
    );
  }

  Center _buildEmptyScreen() {
    return const Center(
      child: Icon(
        Icons.person_off_sharp,
        color: Colors.white,
        size: 60,
      ),
    );
  }
}
