import 'package:flutter/material.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';

class RecoveryScreen extends StatefulWidget {
  const RecoveryScreen(this.repository, this.link, this.signIn, {super.key});
  final ApiRepository repository;
  final Uri link;
  final Widget signIn;

  @override
  State<RecoveryScreen> createState() => _RecoveryScreenState();
}

class _RecoveryScreenState extends State<RecoveryScreen> {
  final _password = TextEditingController();
  bool _busy = false;
  bool _done = false;
  bool get _verify => widget.link.path.endsWith('/verify-email');

  @override
  void dispose() {
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    setState(() => _busy = true);
    try {
      final query = widget.link.queryParameters;
      final token = query['token'];
      final identity = query[_verify ? 'userId' : 'email'];
      if (token == null || identity == null) {
        throw const ApiFailure(
          'This email link is incomplete. Request a new link.',
        );
      }
      if (!_verify && _password.text.isEmpty) {
        throw const ApiFailure('Enter a new password.');
      }
      await widget.repository.authAction(
        _verify ? 'verify-email' : 'reset-password',
        {
          'token': token,
          if (_verify)
            'userId': identity
          else ...{
            'email': identity,
            'newPassword': _password.text,
          },
        },
      );
      if (mounted) setState(() => _done = true);
    } catch (failure) {
      if (mounted) showFailure(context, failure);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(_verify ? 'Verify your email' : 'Reset password'),
    ),
    body: Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(24),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 420),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            spacing: 16,
            children: [
              if (_done)
                Text(
                  _verify
                      ? 'Email verified. You can now sign in.'
                      : 'Password reset. Sign in with your new password.',
                )
              else ...[
                if (!_verify)
                  TextField(
                    controller: _password,
                    obscureText: true,
                    decoration: const InputDecoration(
                      labelText: 'New password',
                    ),
                  ),
                FilledButton(
                  onPressed: _busy ? null : _submit,
                  child: Text(
                    _busy
                        ? 'Please wait…'
                        : _verify
                        ? 'Verify email'
                        : 'Reset password',
                  ),
                ),
              ],
              TextButton(
                onPressed: _busy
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
  );
}
