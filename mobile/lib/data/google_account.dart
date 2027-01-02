// ONLINE: Google's own account window, and nothing about our server.

import 'package:flutter/foundation.dart';
import 'package:google_sign_in/google_sign_in.dart';

import 'api/failure.dart';

/// Who was picked: the token for the server, and the address to show.
typedef GooglePick = ({String idToken, String email});

/// Asks Google who is signing in. A class so a test can stand in for it.
class GoogleAccountPicker {
  const GoogleAccountPicker();

  /// The **web** client id, from `--dart-define=GOOGLE_CLIENT_ID=...`. Not
  /// the Android one: this names the server the token is made out to, while
  /// Google recognises the app itself by package name and SHA-1.
  static const String _clientId = String.fromEnvironment('GOOGLE_CLIENT_ID');

  static Future<void>? _ready;

  /// Whether to offer the button at all.
  bool get isAvailable =>
      _clientId.isNotEmpty && GoogleSignIn.instance.supportsAuthenticate();

  /// Opens the account window. `null` when the user closed it.
  Future<GooglePick?> pick() async {
    try {
      await (_ready ??= GoogleSignIn.instance.initialize(
        serverClientId: _clientId,
      ));
      final account = await GoogleSignIn.instance.authenticate();
      final token = account.authentication.idToken;
      if (token == null) throw _failed;
      return (idToken: token, email: account.email);
    } on GoogleSignInException catch (e) {
      // Android also reports a wrong SHA-1 or client id as `canceled`, so
      // the reason goes to the log or it would look like nothing happened.
      debugPrint('Google sign-in: ${e.code.name} ${e.description ?? ''}');
      if (e.code == GoogleSignInExceptionCode.canceled) return null;
      throw _failed;
    }
  }

  static const _failed = ApiFailure(
    code: 'GOOGLE_SIGN_IN_FAILED',
    message: 'Chưa mở được đăng nhập Google, vui lòng thử lại.',
  );
}
