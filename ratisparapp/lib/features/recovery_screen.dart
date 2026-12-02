import 'package:flutter/material.dart';

import 'package:get/get.dart';
import '../core/api_repository.dart';
import '../core/design.dart';
import 'ui.dart';
import 'recovery_view_model.dart';

class RecoveryScreen extends StatefulWidget {
  const RecoveryScreen(this.repository, this.link, this.signIn, {super.key});
  final ApiRepository repository;
  final Uri link;
  final Widget signIn;

  @override
  State<RecoveryScreen> createState() => _RecoveryScreenState();
}

class _RecoveryScreenState extends State<RecoveryScreen> {
  late final _model = RecoveryViewModel(widget.repository, widget.link);
  final _password = TextEditingController();
  @override
  void dispose() {
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    try {
      await _model.submit(_password.text);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    }
  }

  @override
  Widget build(BuildContext context) => Obx(
    () => Scaffold(
      backgroundColor: Colors.transparent,
      extendBodyBehindAppBar: true,
      appBar: AppBar(
        backgroundColor: Colors.transparent,
        elevation: 0,
        title: Text(_model.verify ? 'Verify your email' : 'Reset password'),
      ),
      body: CosmicBackground(
        child: SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(24),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 420),
                child: Card(
                  color: Theme.of(
                    context,
                  ).colorScheme.surface.withValues(alpha: 0.88),
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(RRadius.xl),
                    side: BorderSide(color: Theme.of(context).colorScheme.outline),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(RSpace.xl),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      mainAxisSize: MainAxisSize.min,
                      spacing: 16,
                      children: [
                if (_model.done.value)
                  Text(
                    _model.verify
                        ? 'Email verified. You can now sign in.'
                        : 'Password reset. Sign in with your new password.',
                  )
                else ...[
                  if (!_model.verify)
                    TextField(
                      controller: _password,
                      obscureText: true,
                      decoration: const InputDecoration(
                        labelText: 'New password',
                      ),
                    ),
                  FilledButton(
                    onPressed: _model.busy.value ? null : _submit,
                    child: Text(
                      _model.busy.value
                          ? 'Please wait…'
                          : _model.verify
                          ? 'Verify email'
                          : 'Reset password',
                    ),
                  ),
                ],
                TextButton(
                  onPressed: _model.busy.value
                      ? null
                      : () => Navigator.of(context).pushReplacement(
                          MaterialPageRoute(builder: (_) => widget.signIn),
                        ),
                  child: const Text('Back to sign in'),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    ),
  );
}
