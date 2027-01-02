import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../data/api/failure.dart';
import '../../data/google_account.dart';
import '../../data/session.dart';
import 'auth_screen.dart';
import 'forgot_password_screen.dart';

/// Asks for the password of the account that already has this Google address,
/// then links the two — §7.1.9.
///
/// The password is not a formality: registering never checked the address, so
/// without it whoever registered somebody else's Gmail first would end up
/// sharing the account with its owner.
class LinkGoogleSheet extends StatefulWidget {
  const LinkGoogleSheet({super.key, required this.picked});

  final GooglePick picked;

  /// `true` once linked and signed in.
  static Future<bool> open(BuildContext context, GooglePick picked) async =>
      await showModalBottomSheet<bool>(
        context: context,
        backgroundColor: Colors.transparent,
        isScrollControlled: true,
        // A drag would close it mid-request and leave the login form up over
        // a session that has already started. [PopScope] covers the rest.
        enableDrag: false,
        builder: (_) => LinkGoogleSheet(picked: picked),
      ) ??
      false;

  @override
  State<LinkGoogleSheet> createState() => _LinkGoogleSheetState();
}

class _LinkGoogleSheetState extends State<LinkGoogleSheet> {
  final _form = GlobalKey<FormState>();
  final _password = TextEditingController();

  bool _busy = false;
  String? _problem;

  @override
  void dispose() {
    _password.dispose();
    super.dispose();
  }

  Future<void> _link() async {
    if (_busy || !_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _problem = null;
    });

    try {
      await SessionScope.of(context).linkGoogle(
        idToken: widget.picked.idToken,
        password: _password.text,
      );
    } on ApiFailure catch (failure) {
      if (!mounted) return;
      setState(() {
        _busy = false;
        _problem = failure.message;
      });
      return;
    }
    if (mounted) Navigator.of(context).pop(true);
  }

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;

    return PopScope(
      canPop: !_busy,
      child: Padding(
        // Keeps the field above the keyboard.
        padding: EdgeInsets.only(
          bottom: MediaQuery.viewInsetsOf(context).bottom,
        ),
        child: Material(
          color: AppColors.surface,
          borderRadius: const BorderRadius.vertical(top: Radius.circular(26)),
          child: SafeArea(
            top: false,
            child: SingleChildScrollView(
              padding: const EdgeInsets.fromLTRB(24, 24, 24, 12),
              child: Form(
                key: _form,
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Liên kết với Google', style: text.headlineSmall),
                    const SizedBox(height: 8),
                    Text(
                      '${widget.picked.email} đã có tài khoản. Nhập mật khẩu '
                      'của tài khoản đó một lần, những lần sau bạn đăng nhập '
                      'bằng cách nào cũng được.',
                      style: text.bodyLarge,
                    ),
                    const SizedBox(height: 20),
                    AuthField(
                      controller: _password,
                      label: 'Mật khẩu',
                      icon: Icons.lock_outline_rounded,
                      obscure: true,
                      validator: (v) =>
                          (v ?? '').isEmpty ? 'Nhập mật khẩu' : null,
                      onSubmitted: (_) => _link(),
                    ),
                    if (_problem case final problem?)
                      Padding(
                        padding: const EdgeInsets.only(top: 10),
                        child: Text(
                          problem,
                          style: text.bodySmall?.copyWith(
                            color: AppColors.danger,
                          ),
                        ),
                      ),
                    Align(
                      alignment: Alignment.centerRight,
                      child: TextButton(
                        // Comes back to this sheet, ready for the new one.
                        onPressed: _busy
                            ? null
                            : () => Navigator.of(context).push(
                                MaterialPageRoute<void>(
                                  builder: (_) => ForgotPasswordScreen(
                                    initialEmail: widget.picked.email,
                                  ),
                                ),
                              ),
                        child: const Text('Quên mật khẩu?'),
                      ),
                    ),
                    const SizedBox(height: 4),
                    FilledButton(
                      onPressed: _busy ? null : _link,
                      child: Text(
                        _busy ? 'Đang liên kết…' : 'Liên kết và đăng nhập',
                      ),
                    ),
                    const SizedBox(height: 4),
                    TextButton(
                      onPressed: _busy
                          ? null
                          : () => Navigator.of(context).pop(false),
                      child: const Text('Để sau'),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
