import 'package:get/get.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';

import '../core/api_repository.dart';
import '../core/design.dart';
import 'ui.dart';
import 'verification_view_model.dart';

class VerificationScreen extends StatefulWidget {
  const VerificationScreen(this.repository, {super.key});
  final ApiRepository repository;

  @override
  State<VerificationScreen> createState() => _VerificationScreenState();
}

class _VerificationScreenState extends State<VerificationScreen> {
  late final _model = VerificationViewModel(widget.repository);

  @override
  void initState() {
    super.initState();
    _model.reload();
  }

  Future<void> _submit() async {
    try {
      final selected = _model.hasEvidence
          ? null
          : await FilePicker.pickFile(type: FileType.image);
      if (!mounted) return;
      if (await _model.submit(selected?.xFile) && mounted) {
        showNotice(context, 'Selfie submitted for review.');
      }
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  @override
  void dispose() {
    _model.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Profile verification')),
    body: Obx(
      () => ListView(
        padding: centeredContentPadding(context),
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
            onPressed: _model.progress.value == null ? _submit : null,
            child: Text(
              !_model.hasEvidence ? 'Choose selfie' : 'Retry submission',
            ),
          ),
          if (_model.progress.value case final progress?)
            Row(
              children: [
                Expanded(
                  child: LinearProgressIndicator(
                    value: progress == 1 ? null : progress,
                  ),
                ),
                TextButton(
                  onPressed: _model.cancel,
                  child: const Text('Cancel'),
                ),
              ],
            ),
          if (_model.error.value != null)
            TextButton(
              onPressed: _model.reload,
              child: const Text('Could not load verifications. Retry'),
            )
          else if (_model.loading.value || _model.history.value == null)
            const LinearProgressIndicator()
          else
            Column(
              children: [
                for (final entry in _model.history.value!)
                  ListTile(
                    title: Text(entry['type']?.toString() ?? 'Verification'),
                    subtitle: Text(entry['status']?.toString() ?? ''),
                  ),
              ],
            ),
        ],
      ),
    ),
  );
}
