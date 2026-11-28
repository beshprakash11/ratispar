import 'package:get/get.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';

class PagedViewModel {
  PagedViewModel(this.repository, this.path);
  final ApiRepository repository;
  final String path;
  final items = <Json>[].obs;
  final busy = false.obs;
  final error = RxnString();
  final errorCode = RxnString();
  final hasMore = false.obs;
  String? _cursor;
  Json _filters = {};
  int _request = 0;

  Future<void> refresh({Json? filters}) async {
    if (filters != null) _filters = Map.of(filters);
    await _load(append: false);
  }

  Future<void> more() async {
    if (busy.value || _cursor == null) return;
    await _load(append: true);
  }

  Future<void> _load({required bool append}) async {
    final request = ++_request;
    busy.value = true;
    error.value = null;
    errorCode.value = null;
    try {
      final page = await repository.page(
        path,
        cursor: append ? _cursor : null,
        filters: _filters,
      );
      if (request != _request) return;
      _cursor = page.next;
      hasMore.value = _cursor != null;
      if (append) {
        items.addAll(page.items);
      } else {
        items.assignAll(page.items);
      }
    } catch (failure) {
      if (request == _request) {
        errorCode.value = failure is ApiFailure ? failure.code : null;
        error.value = failure is ApiFailure
            ? failure.message
            : 'Could not load this list.';
      }
    } finally {
      if (request == _request) busy.value = false;
    }
  }

  void dispose() => _request++;
}
