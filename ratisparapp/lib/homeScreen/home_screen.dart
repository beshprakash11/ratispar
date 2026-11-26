import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:ratispar/repositories/notification_repository.dart';
import 'package:ratispar/repositories/profile_repository.dart';
import 'package:ratispar/view_models/home_view_model.dart';
import 'package:ratispar/pushNotificationSystem/push_notification_system.dart';
import 'package:ratispar/tabScreens/favorite_sent_favorite_recieved_screen.dart';
import 'package:ratispar/tabScreens/like_sent_like_recived_screen.dart';
import 'package:ratispar/tabScreens/swipping_screen.dart';
import 'package:ratispar/tabScreens/user_details_screen.dart';
import 'package:ratispar/tabScreens/view_sent_view_received_screen.dart';

class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key, required this.userId});

  final String userId;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  late final _viewModel = HomeViewModel(
    widget.userId,
    Get.find<ProfileRepository>(),
    Get.find<NotificationRepository>(),
  );

  late final _tabs = <Widget>[
    SwippingScreen(viewModel: _viewModel.discovery),
    const ViewSentViewReceivedScreen(),
    const FavoriteSentFavoriteRecievedScreen(),
    const LikeSentLikeRecivedScreen(),
    UserDetailsScreen(userID: widget.userId),
  ];

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      _viewModel.start((senderId, profile) {
        if (mounted) showProfileNotification(context, senderId, profile);
      });
    });
  }

  @override
  void dispose() {
    _viewModel.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Obx(_buildHome);

  Widget _buildHome() {
    final screenIndex = _viewModel.selectedTab.value;
    return Scaffold(
      bottomNavigationBar: BottomNavigationBar(
        onTap: (index) => _viewModel.selectedTab.value = index,
        type: BottomNavigationBarType.fixed,
        backgroundColor: Colors.black,
        selectedItemColor: Colors.white,
        unselectedItemColor: Colors.white38,
        currentIndex: screenIndex,
        items: const [
          BottomNavigationBarItem(
            //swipe screen
            icon: Icon(
              Icons.home,
              size: 30,
            ),
            label: "",
          ),

          //View sent and received
          BottomNavigationBarItem(
            icon: Icon(
              Icons.remove_red_eye,
              size: 30,
            ),
            label: "",
          ),

          //favorite sent and recived
          BottomNavigationBarItem(
            icon: Icon(
              Icons.star,
              size: 30,
            ),
            label: "",
          ),

          //like sent and recived
          BottomNavigationBarItem(
            icon: Icon(
              Icons.favorite,
              size: 30,
            ),
            label: "",
          ),

          //User details
          BottomNavigationBarItem(
            icon: Icon(
              Icons.person,
              size: 30,
            ),
            label: "",
          ),
        ],
      ),
      body: _tabs[screenIndex],
    );
  }
}
