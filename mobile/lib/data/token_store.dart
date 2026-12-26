import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Where the refresh token survives the app being closed.
///
/// · Why only the refresh token
///
/// The access token lasts 60 minutes and the refresh token 30 days
/// (`TokenService`). Keeping the short one would save a single round trip
/// on the morning it is still valid, and cost a second secret on disk every
/// other day. So the app starts by exchanging the long one for a fresh
/// pair: one call, and the stored secret is replaced on every launch.
///
/// · Why encrypted and not `shared_preferences`
///
/// A refresh token is a 30-day key to somebody's health record — their
/// weight, what they eat, the illnesses they declared. `shared_preferences`
/// writes plain XML into the app's data directory, which is readable on a
/// rooted phone and through `adb backup` on some builds. Keystore-backed
/// storage costs one dependency and removes that whole class of problem.
///
/// · Rotation
///
/// §7.1.3 revokes the old refresh token on every use and treats a reused
/// one as theft — it cuts the entire chain. So the stored value has to be
/// replaced the moment [ApiClient] rotates it, not at some later checkpoint;
/// a stale value on disk means the next launch gets the user signed out of
/// every device. That is why this is wired into `setTokens` rather than
/// called from the screens.
abstract class TokenStore {
  Future<String?> read();
  Future<void> write(String refreshToken);
  Future<void> clear();
}

/// The real one: Android Keystore, iOS Keychain.
class SecureTokenStore implements TokenStore {
  const SecureTokenStore([this._storage = const FlutterSecureStorage()]);

  static const _key = 'refresh_token';

  final FlutterSecureStorage _storage;

  /// Keystore is hardware-backed and can fail for reasons that have nothing
  /// to do with this app: a restored backup holding entries the new device
  /// cannot decrypt, or a user who changed their lock screen. A throw here
  /// would crash the launch, so a failure reads as "no session" — the user
  /// signs in again, which is the same outcome as before any of this
  /// existed.
  @override
  Future<String?> read() async {
    try {
      return await _storage.read(key: _key);
    } catch (_) {
      await clear();
      return null;
    }
  }

  @override
  Future<void> write(String refreshToken) async {
    try {
      await _storage.write(key: _key, value: refreshToken);
    } catch (_) {
      // Staying signed in is a convenience; failing to store the token must
      // not fail the sign-in that just succeeded.
    }
  }

  @override
  Future<void> clear() async {
    try {
      await _storage.delete(key: _key);
    } catch (_) {
      // Nothing to do: the next read fails the same way and reports no
      // session, which is the safe direction.
    }
  }
}

/// Keeps the token in memory for the length of one run.
///
/// The offline mode and the tests use this: there is no server to refresh
/// against, so nothing is gained by touching the device's keystore.
class MemoryTokenStore implements TokenStore {
  String? _token;

  @override
  Future<String?> read() async => _token;

  @override
  Future<void> write(String refreshToken) async => _token = refreshToken;

  @override
  Future<void> clear() async => _token = null;
}
