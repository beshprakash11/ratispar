import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';
import 'subscriptions_view_model.dart';

class SubscriptionsScreen extends StatefulWidget {
  const SubscriptionsScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  State<SubscriptionsScreen> createState() => _SubscriptionsScreenState();
}

class _SubscriptionsScreenState extends State<SubscriptionsScreen> {
  late final _model = SubscriptionsViewModel(widget.repository);
  StreamSubscription<SubscriptionFeedback>? _feedback;

  @override
  void initState() {
    super.initState();
    _feedback = _model.feedback.listen((event) {
      if (!mounted) return;
      if (event.error case final error?) showFailure(context, error);
      if (event.notice case final notice?) showNotice(context, notice);
    });
    _model.start();
  }

  @override
  void dispose() {
    _feedback?.cancel();
    _model.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Subscriptions')),
    body: Obx(
      () => FutureBuilder(
        future: _model.plans.value,
        builder: (context, snapshot) {
          if (snapshot.hasError) {
            return EmptyState(
              Icons.error_outline,
              'Plans could not be loaded.',
              retry: _model.reload,
            );
          }
          final data = snapshot.data;
          if (data == null) {
            return const Center(child: CircularProgressIndicator());
          }
          final active = data.membership['subscription'];
          return Obx(() {
            final busy = _model.busy.value;
            return ListView(
              padding: const EdgeInsets.all(20),
              children: [
                if (active is Map)
                  ListTile(
                    title: Text(
                      active['planName']?.toString() ?? 'Current subscription',
                    ),
                    subtitle: Text(active['status']?.toString() ?? ''),
                  ),
                for (final plan in data.plans)
                  Card(
                    child: Padding(
                      padding: const EdgeInsets.all(16),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        spacing: 8,
                        children: [
                          Text(
                            plan['name']?.toString() ?? 'Plan',
                            style: Theme.of(context).textTheme.titleLarge,
                          ),
                          if (plan['description'] case final String description)
                            Text(description),
                          if (data.products[plan[_model.productKey]]
                              case final product?)
                            Text(product.price)
                          else if (kIsWeb &&
                              plan['webCheckoutAvailable'] == true)
                            Text('${plan['priceAmount']} ${plan['currency']}'),
                          for (final feature in jsonList(plan['features']))
                            if (feature['isEnabled'] == true)
                              if (feature['featureKey'] case final String key)
                                Text(key.replaceAll('_', ' ')),
                          if ((kIsWeb &&
                                  plan['webCheckoutAvailable'] == true) ||
                              data.products.containsKey(
                                plan[_model.productKey],
                              ))
                            FilledButton(
                              onPressed: busy
                                  ? null
                                  : () => _model.checkout(
                                      plan['code'] as String,
                                      data.products[plan[_model.productKey]],
                                    ),
                              child: const Text('Subscribe'),
                            ),
                        ],
                      ),
                    ),
                  ),
                if (_model.nativeStore)
                  TextButton(
                    onPressed: busy ? null : _model.restore,
                    child: const Text('Restore purchases'),
                  ),
              ],
            );
          });
        },
      ),
    ),
  );
}
