import 'package:flutter/material.dart';
import 'package:get/get.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/design.dart';
import 'auth_view_model.dart';
import 'ui.dart';

class AuthScreen extends StatefulWidget {
  const AuthScreen(this.viewModel, {this.register = false, super.key});
  final bool register;
  final SessionViewModel viewModel;

  @override
  State<AuthScreen> createState() => _AuthScreenState();
}

class _AuthScreenState extends State<AuthScreen> {
  final _form = GlobalKey<FormState>();
  final _scroll = ScrollController();
  final _login = TextEditingController();
  final _email = TextEditingController();
  final _username = TextEditingController();
  final _firstName = TextEditingController();
  final _password = TextEditingController();
  final _mfa = TextEditingController();
  late bool _register = widget.register;
  bool _terms = false;
  bool _sensitive = false;
  bool _showMfa = false;
  bool _passwordVisible = false;
  String _gender = 'Unspecified';
  DateTime? _birthday;

  bool get _showAuthenticator => _showMfa || _model.authenticatorRequired.value;

  SessionViewModel get _model => widget.viewModel;

  @override
  void dispose() {
    for (final controller in [
      _login,
      _email,
      _username,
      _firstName,
      _password,
      _mfa,
    ]) {
      controller.dispose();
    }
    _scroll.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_form.currentState!.validate()) return;
    try {
      if (!_register) {
        await _model.signIn(
          _login.text,
          _password.text,
          _showAuthenticator ? _mfa.text : null,
        );
        return;
      }
      final verify = await _model.register(
        email: _email.text,
        username: _username.text,
        firstName: _firstName.text,
        password: _password.text,
        birthday: _birthday,
        gender: _gender,
        termsAccepted: _terms,
        sensitiveConsent: _sensitive,
      );
      if (mounted && verify) {
        setState(() {
          _register = false;
          _passwordVisible = false;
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
      await _model.requestEmail(action, result);
      if (mounted) {
        showNotice(context, 'If the account exists, check your inbox.');
      }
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
    required IconData icon,
    required String autofill,
    bool secret = false,
    bool required = true,
    TextInputType? input,
    bool last = false,
  }) => TextFormField(
    controller: controller,
    obscureText: secret && !_passwordVisible,
    autofillHints: [autofill],
    enabled: !_model.busy.value,
    textInputAction: last ? TextInputAction.done : TextInputAction.next,
    onFieldSubmitted: last ? (_) => _submit() : null,
    keyboardType: input,
    autocorrect: false,
    decoration: InputDecoration(
      labelText: label,
      prefixIcon: Icon(icon),
      suffixIcon: secret
          ? IconButton(
              tooltip: _passwordVisible ? 'Hide password' : 'Show password',
              icon: Icon(
                _passwordVisible
                    ? Icons.visibility_off_outlined
                    : Icons.visibility_outlined,
              ),
              onPressed: () =>
                  setState(() => _passwordVisible = !_passwordVisible),
            )
          : null,
    ),
    validator: required
        ? (value) =>
              value == null || value.trim().isEmpty ? 'Enter $label' : null
        : null,
  );

  void _switchMode() {
    FocusScope.of(context).unfocus();
    if (_scroll.hasClients) _scroll.jumpTo(0);
    setState(() {
      _form.currentState?.reset();
      _password.clear();
      _passwordVisible = false;
      _register = !_register;
    });
  }

  List<Widget> _registrationDetails(BuildContext context, bool busy) => [
    OutlinedButton.icon(
      onPressed: busy ? null : _birthdayPicker,
      icon: const Icon(Icons.cake_outlined),
      label: Text(
        _birthday == null
            ? 'Date of birth'
            : MaterialLocalizations.of(context).formatMediumDate(_birthday!),
      ),
    ),
    DropdownButtonFormField<String>(
      initialValue: _gender,
      isExpanded: true,
      decoration: const InputDecoration(
        labelText: 'Gender',
        prefixIcon: Icon(Icons.badge_outlined),
      ),
      items:
          const [
                ('Unspecified', 'Prefer not to say'),
                ('Woman', 'Woman'),
                ('Man', 'Man'),
                ('NonBinary', 'Non-binary'),
                ('Other', 'Other'),
              ]
              .map(
                (entry) =>
                    DropdownMenuItem(value: entry.$1, child: Text(entry.$2)),
              )
              .toList(),
      onChanged: busy ? null : (value) => _gender = value!,
    ),
    CheckboxListTile(
      contentPadding: EdgeInsets.zero,
      value: _terms,
      onChanged: busy
          ? null
          : (value) => setState(() => _terms = value ?? false),
      title: const Text('I accept the terms and privacy policy'),
    ),
    Wrap(
      spacing: 8,
      children: [
        for (final link in const [
          ('Terms', String.fromEnvironment('TERMS_URL')),
          ('Privacy policy', String.fromEnvironment('PRIVACY_URL')),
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
      onChanged: busy
          ? null
          : (value) => setState(() => _sensitive = value ?? false),
      title: const Text('Allow processing of sensitive profile preferences'),
    ),
  ];

  Widget _formContent(BuildContext context) {
    final busy = _model.busy.value;
    final text = Theme.of(context).textTheme;
    return Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 14,
      children: [
        Center(
          child: ClipRRect(
            borderRadius: BorderRadius.circular(16),
            child: Image.asset(
              'icons/app_logo.png',
              width: 64,
              excludeFromSemantics: true,
            ),
          ),
        ),
        Text(
          _register ? 'Create your account' : 'Welcome back',
          textAlign: TextAlign.center,
          style: text.headlineSmall?.copyWith(fontWeight: FontWeight.w700),
        ),
        Text(
          _register
              ? 'Enter your details to join ratispar.'
              : 'Sign in to your ratispar account.',
          textAlign: TextAlign.center,
          style: text.bodyMedium,
        ),
        if (widget.viewModel.startupError.value case final error?)
          TextButton(
            onPressed: widget.viewModel.restore,
            child: Text('$error Retry saved session'),
          ),
        if (_register) ...[
          _field(
            _firstName,
            'First name',
            icon: Icons.person_outline,
            autofill: AutofillHints.givenName,
          ),
          _field(
            _email,
            'Email',
            icon: Icons.mail_outline,
            autofill: AutofillHints.email,
            input: TextInputType.emailAddress,
          ),
        ],
        _field(
          _register ? _username : _login,
          _register ? 'Username' : 'Email or username',
          icon: Icons.alternate_email,
          autofill: _register
              ? AutofillHints.newUsername
              : AutofillHints.username,
        ),
        _field(
          _password,
          'Password',
          icon: Icons.lock_outline,
          autofill: _register
              ? AutofillHints.newPassword
              : AutofillHints.password,
          secret: true,
          last: !_register && !_showAuthenticator,
        ),
        if (!_register && _showAuthenticator)
          _field(
            _mfa,
            'Authenticator code',
            icon: Icons.security_outlined,
            autofill: AutofillHints.oneTimeCode,
            required: false,
            input: TextInputType.number,
            last: true,
          ),
        if (_register) ..._registrationDetails(context, busy),
        FilledButton(
          onPressed: busy ? null : _submit,
          child: Text(
            busy
                ? 'Please wait…'
                : _register
                ? 'Create account'
                : 'Sign in',
          ),
        ),
        if (!_register)
          Wrap(
            spacing: 8,
            children: [
              TextButton(
                onPressed: busy
                    ? null
                    : () => _emailAction('forgot-password', 'Reset password'),
                child: const Text('Forgot password?'),
              ),
              TextButton(
                onPressed: busy
                    ? null
                    : () => _emailAction(
                        'resend-verification',
                        'Resend verification',
                      ),
                child: const Text('Resend verification'),
              ),
              TextButton(
                onPressed: busy || _model.authenticatorRequired.value
                    ? null
                    : () => setState(() => _showMfa = !_showMfa),
                child: Text(
                  _showMfa
                      ? 'Hide authenticator code'
                      : 'Use authenticator code',
                ),
              ),
            ],
          ),
        const Divider(),
        TextButton(
          onPressed: busy ? null : _switchMode,
          child: Text(_register ? 'Back to sign in' : 'Create an account'),
        ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      backgroundColor: Colors.transparent,
      extendBodyBehindAppBar: true,
      appBar: AppBar(backgroundColor: Colors.transparent, elevation: 0),
      body: CosmicBackground(
        child: SafeArea(
          child: LayoutBuilder(
            builder: (context, viewport) => SingleChildScrollView(
              controller: _scroll,
              padding: const EdgeInsets.fromLTRB(16, 12, 16, 28),
              child: ConstrainedBox(
                constraints: BoxConstraints(
                  minHeight: (viewport.maxHeight - 40).clamp(
                    0.0,
                    double.infinity,
                  ),
                ),
                child: Center(
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 500),
                    child: Card(
                      margin: EdgeInsets.zero,
                      elevation: 0,
                      color: scheme.surface.withValues(alpha: 0.88),
                      shape: RoundedRectangleBorder(
                        borderRadius: BorderRadius.circular(RRadius.xl),
                        side: BorderSide(color: scheme.outline),
                      ),
                      child: Padding(
                        padding: EdgeInsets.all(
                          viewport.maxWidth < 400 ? 18 : 28,
                        ),
                        child: AutofillGroup(
                          child: Form(
                            key: _form,
                            child: Builder(
                              builder: (context) =>
                                  Obx(() => _formContent(context)),
                            ),
                          ),
                        ),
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
          if (_email.text.trim().isNotEmpty) {
            Navigator.pop(context, _email.text.trim());
          }
        },
        child: const Text('Send'),
      ),
    ],
  );
}
