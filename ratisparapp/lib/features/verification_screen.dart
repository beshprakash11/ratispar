import 'package:dio/dio.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';

class VerificationScreen extends StatefulWidget {
  const VerificationScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  State<VerificationScreen> createState() => _VerificationScreenState();
}

class _VerificationScreenState extends State<VerificationScreen> {
  CancelToken? _cancel;
  double? _progress;
  String? _evidence;
  late Future<List<Json>> _history = _load();

  Future<List<Json>> _load() async => jsonList(
    await widget.repository.client.request('GET', '/verifications/me'),
  );

  Future<void> _submit() async {
    final selected = _evidence == null
        ? await FilePicker.pickFile(type: FileType.image)
        : null;
    if (!mounted || (_evidence == null && selected == null)) return;
    final cancel = _cancel = CancelToken();
    setState(() => _progress = 0);
    try {
      _evidence ??= await widget.repository.upload(
        selected!.xFile,
        'VerificationSelfie',
        cancellation: cancel,
        progress: (value) {
          if (mounted) setState(() => _progress = value);
        },
      );
      await widget.repository.client.request(
        'POST',
        '/verifications',
        data: {'type': 'Selfie', 'evidenceMediaId': _evidence},
        cancelToken: cancel,
      );
      _evidence = null;
      if (mounted) {
        setState(() => _history = _load());
        showNotice(context, 'Selfie submitted for review.');
      }
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    } finally {
      _cancel = null;
      if (mounted) setState(() => _progress = null);
    }
  }

  @override
  void dispose() {
    _cancel?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Profile verification')),
    body: ListView(
      padding: const EdgeInsets.all(20),
      children: [
        Text(
          'Verify with a selfie',
          style: Theme.of(context).textTheme.headlineSmall,
        ),
        const Text(
          'Your selfie is sent privately to the review team. It is separate from your public profile photos.',
        ),
        const SizedBox(height: 12),
        FilledButton(
          onPressed: _progress == null ? _submit : null,
          child: Text(_evidence == null ? 'Choose selfie' : 'Retry submission'),
        ),
        if (_progress case final progress?)
          Row(
            children: [
              Expanded(
                child: LinearProgressIndicator(
                  value: progress == 1 ? null : progress,
                ),
              ),
              TextButton(
                onPressed: () => _cancel?.cancel(),
                child: const Text('Cancel'),
              ),
            ],
          ),
        FutureBuilder(
          future: _history,
          builder: (context, snapshot) {
            if (snapshot.hasError)
              return TextButton(
                onPressed: () => setState(() => _history = _load()),
                child: const Text('Could not load verifications. Retry'),
              );
            if (!snapshot.hasData) return const LinearProgressIndicator();
            return Column(
              children: [
                for (final entry in snapshot.data!)
                  ListTile(
                    title: Text(entry['type']?.toString() ?? 'Verification'),
                    subtitle: Text(entry['status']?.toString() ?? ''),
                  ),
              ],
            );
          },
        ),
      ],
    ),
  );
}
