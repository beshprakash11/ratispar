import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:in_app_purchase/in_app_purchase.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';

class SubscriptionsScreen extends StatefulWidget {
  const SubscriptionsScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  State<SubscriptionsScreen> createState() => _SubscriptionsScreenState();
}

class _SubscriptionsScreenState extends State<SubscriptionsScreen> {
  late Future<(List<Json>, Json, Map<String, ProductDetails>)> _plans = _load();
  StreamSubscription<List<PurchaseDetails>>? _purchases;
  final _verifying = <String>{};
  bool _busy = false;

  bool get _apple => defaultTargetPlatform == TargetPlatform.iOS;
  bool get _nativeStore =>
      !kIsWeb && (_apple || defaultTargetPlatform == TargetPlatform.android);
  String get _productKey => _apple ? 'appleProductId' : 'googleProductId';

  @override
  void initState() {
    super.initState();
    if (_nativeStore) {
      _purchases = InAppPurchase.instance.purchaseStream.listen(
        _onPurchases,
        onError: (Object error) {
          if (mounted) showFailure(context, error);
        },
      );
    }
  }

  @override
  void dispose() {
    _purchases?.cancel();
    super.dispose();
  }

  Future<(List<Json>, Json, Map<String, ProductDetails>)> _load() async {
    final results = await Future.wait([
      widget.repository.client.request(
        'GET',
        '/subscriptions/plans',
        authenticated: false,
      ),
      widget.repository.object('/subscriptions/me'),
    ]);
    final plans = jsonList(results[0]);
    final products = <String, ProductDetails>{};
    if (_nativeStore && await InAppPurchase.instance.isAvailable()) {
      final ids = plans
          .map((plan) => plan[_productKey])
          .whereType<String>()
          .where((id) => id.isNotEmpty)
          .toSet();
      if (ids.isNotEmpty) {
        final response = await InAppPurchase.instance.queryProductDetails(ids);
        for (final product in response.productDetails) {
          products[product.id] = product;
        }
      }
    }
    return (plans, jsonObject(results[1]), products);
  }

  Future<void> _onPurchases(List<PurchaseDetails> purchases) async {
    for (final purchase in purchases) {
      if (!mounted || widget.repository.client.session.value == null) return;
      if (purchase.status == PurchaseStatus.pending) {
        showNotice(context, 'Waiting for the store to confirm payment.');
        continue;
      }
      if (purchase.status == PurchaseStatus.canceled) continue;
      if (purchase.status == PurchaseStatus.error) {
        showFailure(
          context,
          const ApiFailure('The store could not complete the purchase.'),
        );
        continue;
      }

      final proof = _apple
          ? purchase.purchaseID
          : purchase.verificationData.serverVerificationData;
      if (proof == null || proof.isEmpty || !_verifying.add(proof)) continue;
      try {
        await widget.repository.client.request(
          'POST',
          purchase.status == PurchaseStatus.restored
              ? '/subscriptions/restore'
              : '/subscriptions/verify-purchase',
          data: {
            'provider': _apple ? 'AppleAppStore' : 'GooglePlay',
            if (_apple) 'transactionId': proof else 'purchaseToken': proof,
          },
        );
        if (purchase.pendingCompletePurchase) {
          await InAppPurchase.instance.completePurchase(purchase);
        }
        if (mounted) {
          showNotice(context, 'Subscription verified.');
          setState(() => _plans = _load());
        }
      } catch (error) {
        if (mounted) showFailure(context, error);
      } finally {
        _verifying.remove(proof);
      }
    }
  }

  Future<void> _checkout(Json plan, ProductDetails? product) async {
    setState(() => _busy = true);
    try {
      if (kIsWeb) {
        final result = jsonObject(
          await widget.repository.client.request(
            'POST',
            '/subscriptions/checkout',
            data: {'planCode': plan['code']},
          ),
        );
        final uri = Uri.tryParse(result['checkoutUrl'] as String? ?? '');
        if (uri == null || uri.scheme != 'https' || !await launchUrl(uri)) {
          throw const ApiFailure('Checkout could not be opened.');
        }
      } else if (product != null) {
        final started = await InAppPurchase.instance.buyNonConsumable(
          purchaseParam: PurchaseParam(productDetails: product),
        );
        if (!started)
          throw const ApiFailure('The store could not start checkout.');
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _restore() async {
    try {
      await InAppPurchase.instance.restorePurchases();
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Subscriptions')),
    body: FutureBuilder(
      future: _plans,
      builder: (context, snapshot) {
        if (snapshot.hasError)
          return EmptyState(
            Icons.error_outline,
            'Plans could not be loaded.',
            retry: () => setState(() => _plans = _load()),
          );
        final data = snapshot.data;
        if (data == null)
          return const Center(child: CircularProgressIndicator());
        final active = data.$2['subscription'];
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
            for (final plan in data.$1)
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
                      if (data.$3[plan[_productKey]] case final product?)
                        Text(product.price)
                      else if (kIsWeb && plan['webCheckoutAvailable'] == true)
                        Text('${plan['priceAmount']} ${plan['currency']}'),
                      for (final feature in jsonList(plan['features']))
                        if (feature['isEnabled'] == true)
                          if (feature['featureKey'] case final String key)
                            Text(key.replaceAll('_', ' ')),
                      if ((kIsWeb && plan['webCheckoutAvailable'] == true) ||
                          data.$3.containsKey(plan[_productKey]))
                        FilledButton(
                          onPressed: _busy
                              ? null
                              : () =>
                                    _checkout(plan, data.$3[plan[_productKey]]),
                          child: const Text('Subscribe'),
                        ),
                    ],
                  ),
                ),
              ),
            if (_nativeStore)
              TextButton(
                onPressed: _restore,
                child: const Text('Restore purchases'),
              ),
          ],
        );
      },
    ),
  );
}
