import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/api_client.dart';
import '../core/api_repository.dart';
import 'ui.dart';

class SessionViewModel {
  SessionViewModel(this.repository);
  final ApiRepository repository;
  final loading = true.obs;
  final busy = false.obs;
  final startupError = RxnString();

  Future<void> restore() async {
    loading.value = true;
    startupError.value = null;
    try {
      await repository.client.restore();
    } on ApiFailure catch (error) {
      if (error.status != 401 && error.status != 403)
        startupError.value = error.message;
    } catch (_) {
      startupError.value = 'The saved session is unavailable.';
    } finally {
      loading.value = false;
    }
  }

  Future<T> run<T>(Future<T> Function() action) async {
    busy.value = true;
    try {
      return await action();
    } finally {
      busy.value = false;
    }
  }
}

class AuthScreen extends StatefulWidget {
  const AuthScreen(this.viewModel, {super.key});
  final SessionViewModel viewModel;

  @override
  State<AuthScreen> createState() => _AuthScreenState();
}

class _AuthScreenState extends State<AuthScreen> {
  final _form = GlobalKey<FormState>();
  final _login = TextEditingController();
  final _email = TextEditingController();
  final _firstName = TextEditingController();
  final _password = TextEditingController();
  final _mfa = TextEditingController();
  bool _register = false;
  bool _terms = false;
  bool _sensitive = false;
  bool _showMfa = false;
  String _gender = 'Unspecified';
  DateTime? _birthday;

  ApiRepository get _api => widget.viewModel.repository;

  @override
  void dispose() {
    for (final controller in [_login, _email, _firstName, _password, _mfa]) {
      controller.dispose();
    }
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_form.currentState!.validate()) return;
    try {
      if (!_register) {
        await widget.viewModel.run(
          () =>
              _api.login(_login.text.trim(), _password.text, _mfa.text.trim()),
        );
        return;
      }
      final birthday = _birthday;
      if (birthday == null || !_terms) {
        throw const ApiFailure(
          'Enter your date of birth and accept the terms and privacy policy.',
        );
      }
      final verify = await widget.viewModel.run(
        () => _api.register({
          'email': _email.text.trim(),
          'userName': _login.text.trim(),
          'firstName': _firstName.text.trim(),
          'password': _password.text,
          'dateOfBirth': birthday.toIso8601String().split('T').first,
          'gender': _gender,
          'acceptedTermsVersion': const String.fromEnvironment(
            'TERMS_VERSION',
            defaultValue: '1.0',
          ),
          'acceptedPrivacyVersion': const String.fromEnvironment(
            'PRIVACY_VERSION',
            defaultValue: '1.0',
          ),
          'consentToSensitiveDataProcessing': _sensitive,
          'consentToMarketing': false,
        }),
      );
      if (mounted && verify) {
        setState(() {
          _register = false;
          _login.text = _email.text.trim();
          _password.clear();
        });
        showNotice(
          context,
          'Check your email to verify your account, then sign in.',
        );
      }
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _emailAction(String action, String title) async {
    final result = await showDialog<String>(
      context: context,
      builder: (context) => _EmailDialog(title: title),
    );
    if (result == null || !mounted) return;
    try {
      await widget.viewModel.run(
        () => _api.authAction(action, {'email': result}),
      );
      if (mounted)
        showNotice(context, 'If the account exists, check your inbox.');
    } catch (error) {
      if (mounted) showFailure(context, error);
    }
  }

  Future<void> _birthdayPicker() async {
    final today = DateTime.now();
    final cutoff = DateTime(today.year - 18, today.month, today.day);
    final picked = await showDatePicker(
      context: context,
      initialDate: _birthday ?? cutoff,
      firstDate: DateTime(today.year - 120),
      lastDate: cutoff,
    );
    if (mounted && picked != null) setState(() => _birthday = picked);
  }

  Widget _field(
    TextEditingController controller,
    String label, {
    bool secret = false,
    bool required = true,
    TextInputType? input,
  }) => TextFormField(
    controller: controller,
    obscureText: secret,
    keyboardType: input,
    autocorrect: false,
    decoration: InputDecoration(labelText: label),
    validator: required
        ? (value) =>
              value == null || value.trim().isEmpty ? 'Enter $label' : null
        : null,
  );

  @override
  Widget build(BuildContext context) => Scaffold(
    body: SafeArea(
      child: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.symmetric(horizontal: 28, vertical: 24),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 440),
            child: Form(
              key: _form,
              child: Obx(
                () => Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  spacing: 14,
                  children: [
                    Align(
                      alignment: Alignment.centerLeft,
                      child: Image.asset(
                        'icons/app_logo.png',
                        width: 84,
                        excludeFromSemantics: true,
                      ),
                    ),
                    Text(
                      'ratispar',
                      style: Theme.of(context).textTheme.displayMedium,
                    ),
                    Text(
                      _register ? 'Create your account' : 'Welcome back',
                      style: Theme.of(context).textTheme.headlineSmall,
                    ),
                    if (widget.viewModel.startupError.value case final error?)
                      TextButton(
                        onPressed: widget.viewModel.restore,
                        child: Text('$error Retry saved session'),
                      ),
                    if (!_api.client.configured)
                      const Text(
                        'This build needs an API_BASE_URL before you can sign in.',
                      ),
                    if (_register) ...[
                      _field(_firstName, 'First name'),
                      _field(
                        _email,
                        'Email',
                        input: TextInputType.emailAddress,
                      ),
                    ],
                    _field(
                      _login,
                      _register ? 'Username' : 'Email or username',
                    ),
                    _field(_password, 'Password', secret: true),
                    if (!_register && _showMfa)
                      _field(
                        _mfa,
                        'Authenticator code',
                        required: false,
                        input: TextInputType.number,
                      ),
                    if (_register) ...[
                      OutlinedButton.icon(
                        onPressed: _birthdayPicker,
                        icon: const Icon(Icons.cake_outlined),
                        label: Text(
                          _birthday == null
                              ? 'Date of birth'
                              : MaterialLocalizations.of(
                                  context,
                                ).formatMediumDate(_birthday!),
                        ),
                      ),
                      DropdownButtonFormField<String>(
                        initialValue: _gender,
                        decoration: const InputDecoration(labelText: 'Gender'),
                        items:
                            const [
                                  ('Unspecified', 'Prefer not to say'),
                                  ('Woman', 'Woman'),
                                  ('Man', 'Man'),
                                  ('NonBinary', 'Non-binary'),
                                  ('Other', 'Other'),
                                ]
                                .map(
                                  (entry) => DropdownMenuItem(
                                    value: entry.$1,
                                    child: Text(entry.$2),
                                  ),
                                )
                                .toList(),
                        onChanged: (value) => _gender = value!,
                      ),
                      CheckboxListTile(
                        contentPadding: EdgeInsets.zero,
                        value: _terms,
                        onChanged: (value) =>
                            setState(() => _terms = value ?? false),
                        title: const Text(
                          'I accept the terms and privacy policy',
                        ),
                      ),
                      Wrap(
                        spacing: 8,
                        children: [
                          for (final link in const [
                            ('Terms', String.fromEnvironment('TERMS_URL')),
                            (
                              'Privacy policy',
                              String.fromEnvironment('PRIVACY_URL'),
                            ),
                          ])
                            if (Uri.tryParse(link.$2)?.scheme == 'https')
                              TextButton(
                                onPressed: () => launchUrl(Uri.parse(link.$2)),
                                child: Text(link.$1),
                              ),
                        ],
                      ),
                      CheckboxListTile(
                        contentPadding: EdgeInsets.zero,
                        value: _sensitive,
                        onChanged: (value) =>
                            setState(() => _sensitive = value ?? false),
                        title: const Text(
                          'Allow processing of sensitive profile preferences',
                        ),
                      ),
                    ],
                    FilledButton(
                      onPressed:
                          widget.viewModel.busy.value || !_api.client.configured
                          ? null
                          : _submit,
                      child: Text(
                        widget.viewModel.busy.value
                            ? 'Please wait…'
                            : _register
                            ? 'Create account'
                            : 'Sign in',
                      ),
                    ),
                    TextButton(
                      onPressed: widget.viewModel.busy.value
                          ? null
                          : () => setState(() => _register = !_register),
                      child: Text(
                        _register ? 'Back to sign in' : 'Create an account',
                      ),
                    ),
                    if (!_register)
                      Wrap(
                        spacing: 8,
                        children: [
                          TextButton(
                            onPressed: () => _emailAction(
                              'forgot-password',
                              'Reset password',
                            ),
                            child: const Text('Forgot password?'),
                          ),
                          TextButton(
                            onPressed: () => _emailAction(
                              'resend-verification',
                              'Resend verification',
                            ),
                            child: const Text('Resend verification'),
                          ),
                          TextButton(
                            onPressed: () =>
                                setState(() => _showMfa = !_showMfa),
                            child: const Text('Use authenticator code'),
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
    ),
  );
}

class _EmailDialog extends StatefulWidget {
  const _EmailDialog({required this.title});
  final String title;

  @override
  State<_EmailDialog> createState() => _EmailDialogState();
}

class _EmailDialogState extends State<_EmailDialog> {
  final _email = TextEditingController();

  @override
  void dispose() {
    _email.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: Text(widget.title),
    content: TextField(
      controller: _email,
      keyboardType: TextInputType.emailAddress,
      decoration: const InputDecoration(labelText: 'Email'),
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Cancel'),
      ),
      FilledButton(
        onPressed: () {
          if (_email.text.trim().isNotEmpty)
            Navigator.pop(context, _email.text.trim());
        },
        child: const Text('Send'),
      ),
    ],
  );
}
