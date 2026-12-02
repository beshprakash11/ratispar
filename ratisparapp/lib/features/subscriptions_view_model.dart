import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:get/get.dart';
import 'package:in_app_purchase/in_app_purchase.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

typedef SubscriptionPlans = ({
  List<Json> plans,
  Json membership,
  Map<String, ProductDetails> products,
});

typedef SubscriptionFeedback = ({Object? error, String? notice});

class SubscriptionsViewModel {
  SubscriptionsViewModel(this._repository);

  final ApiRepository _repository;
  final _feedback = StreamController<SubscriptionFeedback>.broadcast();
  Stream<SubscriptionFeedback> get feedback => _feedback.stream;

  void _emit(SubscriptionFeedback event) {
    if (!_disposed) _feedback.add(event);
  }

  final plans = Rxn<SubscriptionPlans>();
  final loading = false.obs;
  final error = RxnString();
  StreamSubscription<List<PurchaseDetails>>? _purchases;
  final _verifying = <String>{};
  final busy = false.obs;
  bool _disposed = false;

  bool get _apple => defaultTargetPlatform == TargetPlatform.iOS;
  bool get nativeStore =>
      !kIsWeb && (_apple || defaultTargetPlatform == TargetPlatform.android);
  String get productKey => _apple ? 'appleProductId' : 'googleProductId';

  void start() {
    reload();
    if (nativeStore) {
      _purchases = InAppPurchase.instance.purchaseStream.listen(
        _onPurchases,
        onError: (Object error) {
          _emit((error: error, notice: null));
        },
      );
    }
  }

  void dispose() {
    _disposed = true;
    _purchases?.cancel();
    unawaited(_feedback.close());
  }

  Future<SubscriptionPlans> _load() async {
    final (plans, membership) = await (
      _repository.subscriptionPlans(),
      _repository.subscription(),
    ).wait;
    final products = <String, ProductDetails>{};
    if (nativeStore && await InAppPurchase.instance.isAvailable()) {
      final ids = plans
          .map((plan) => plan[productKey])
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
    return (plans: plans, membership: membership, products: products);
  }

  Future<void> reload() async {
    loading.value = true;
    error.value = null;
    try {
      plans.value = await _load();
    } catch (failure) {
      error.value = failure.toString();
    } finally {
      loading.value = false;
    }
  }

  Future<void> _onPurchases(List<PurchaseDetails> purchases) async {
    for (final purchase in purchases) {
      if (_disposed || _repository.currentSession == null) return;
      if (purchase.status == PurchaseStatus.pending) {
        _emit((
          error: null,
          notice: 'Waiting for the store to confirm payment.',
        ));
        continue;
      }
      if (purchase.status == PurchaseStatus.canceled) continue;
      if (purchase.status == PurchaseStatus.error) {
        _emit((
          error: const ApiFailure('The store could not complete the purchase.'),
          notice: null,
        ));
        continue;
      }

      final proof = _apple
          ? purchase.purchaseID
          : purchase.verificationData.serverVerificationData;
      if (proof == null || proof.isEmpty || !_verifying.add(proof)) continue;
      try {
        await _repository.verifyPurchase(
          restored: purchase.status == PurchaseStatus.restored,
          apple: _apple,
          proof: proof,
        );
        if (purchase.pendingCompletePurchase) {
          await InAppPurchase.instance.completePurchase(purchase);
        }
        if (!_disposed) {
          reload();
          _emit((error: null, notice: 'Subscription verified.'));
        }
      } catch (error) {
        _emit((error: error, notice: null));
      } finally {
        _verifying.remove(proof);
      }
    }
  }

  Future<void> checkout(String planCode, ProductDetails? product) async {
    if (busy.value) return;
    busy.value = true;
    try {
      if (kIsWeb) {
        final url = await _repository.checkout(planCode);
        final uri = Uri.tryParse(url ?? '');
        if (uri == null || uri.scheme != 'https' || !await launchUrl(uri)) {
          throw const ApiFailure('Checkout could not be opened.');
        }
      } else if (product != null) {
        final started = await InAppPurchase.instance.buyNonConsumable(
          purchaseParam: PurchaseParam(productDetails: product),
        );
        if (!started) {
          throw const ApiFailure('The store could not start checkout.');
        }
      }
    } catch (error) {
      _emit((error: error, notice: null));
    } finally {
      busy.value = false;
    }
  }

  Future<void> restore() async {
    if (busy.value) return;
    busy.value = true;
    try {
      await InAppPurchase.instance.restorePurchases();
    } catch (error) {
      _emit((error: error, notice: null));
    } finally {
      busy.value = false;
    }
  }
}
