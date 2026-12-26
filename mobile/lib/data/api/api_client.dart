// ONLINE: the one place the app talks to the backend over HTTP.

import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../token_store.dart';
import 'api_config.dart';
import 'failure.dart';

/// The transport. Everything above it deals in Dart objects and
/// [ApiFailure]; nothing above it mentions a status code or a header.
///
/// It owns the pair of tokens, because the pair is a transport concern: the
/// access token goes on every request and the refresh token exists purely to
/// replace it. Screens never see either.
///
/// **The access token lives in memory; the refresh token outlives the app.**
/// It is kept by [TokenStore] — Keystore on Android, Keychain on iOS — and
/// never in plain storage: it is a 30-day key to somebody's health record.
/// The short-lived one is not stored at all, because a launch trades the
/// long one for a fresh pair anyway.
///
/// The decision this replaced was to keep both in memory and make the user
/// sign in at every launch. That was the honest placeholder while there was
/// no storage package; it is no longer the behaviour anyone wants.
class ApiClient {
  ApiClient({
    String? baseUrl,
    http.Client? httpClient,
    Duration? timeout,
    this.onSignedOut,
    TokenStore? tokenStore,
  }) : _store = tokenStore ?? MemoryTokenStore(),
       baseUrl = _normalise(baseUrl ?? ApiConfig.baseUrl),
       _http = httpClient ?? http.Client(),
       timeout = timeout ?? ApiConfig.timeout;

  static String _normalise(String url) =>
      url.endsWith('/') ? url.substring(0, url.length - 1) : url;

  final String baseUrl;
  final Duration timeout;
  final http.Client _http;

  /// Called when the session has ended for good: the refresh token was
  /// rejected too, so there is nothing left to retry with and the user has
  /// to sign in again.
  final void Function()? onSignedOut;

  /// Where the refresh token survives the app closing. The access token is
  /// not stored: it lasts an hour, and a launch exchanges the long-lived
  /// one for a fresh pair anyway.
  final TokenStore _store;

  String? _accessToken;
  String? _refreshToken;

  bool get hasSession => _accessToken != null;

  /// The one place a token is written, so it is the one place the stored
  /// copy can go stale. §7.1.3 rotates the refresh token on every use and
  /// reads a reused one as theft — cutting the whole chain — so the disk
  /// has to follow memory here rather than at some later checkpoint.
  ///
  /// Not awaited: the caller is in the middle of a sign-in or a retry, and
  /// the write is a convenience that must not hold either of them up. A
  /// failed write loses the convenience, not the session.
  void setTokens({required String accessToken, required String refreshToken}) {
    _accessToken = accessToken;
    _refreshToken = refreshToken;
    unawaited(_store.write(refreshToken));
  }

  void clearTokens() {
    _accessToken = null;
    _refreshToken = null;
    unawaited(_store.clear());
  }

  /// The refresh token left over from a previous run, or `null`.
  Future<String?> storedRefreshToken() => _store.read();

  /// Trades a stored refresh token for a fresh pair — §7.1.3.
  ///
  /// Returns whether it worked. A `false` has already cleared the stored
  /// token: it was rejected, so it is worth nothing and keeping it would
  /// mean trying the same dead value at every launch.
  Future<bool> restore(String refreshToken) async {
    _refreshToken = refreshToken;
    final ok = await _refresh();
    if (!ok) _accessToken = null;
    return ok;
  }

  Future<Map<String, dynamic>> get(
    String path, {
    Map<String, String?>? query,
    bool authenticated = true,
  }) => _send('GET', path, query: query, authenticated: authenticated);

  Future<Map<String, dynamic>> post(
    String path, {
    Object? body,
    bool authenticated = true,
  }) => _send('POST', path, body: body, authenticated: authenticated);

  /// One file with a few text fields beside it, as `multipart/form-data`.
  Future<Map<String, dynamic>> postFile(
    String path, {
    required String field,
    required String filename,
    required Uint8List bytes,
    Map<String, String> fields = const {},
    Duration? timeout,
  }) => _send(
    'POST',
    path,
    body: _Upload(field, filename, bytes, fields),
    timeout: timeout,
  );

  Future<Map<String, dynamic>> put(String path, {Object? body}) =>
      _send('PUT', path, body: body);

  Future<Map<String, dynamic>> patch(String path, {Object? body}) =>
      _send('PATCH', path, body: body);

  Future<Map<String, dynamic>> delete(String path) => _send('DELETE', path);

  /// A request whose body is a JSON **array** rather than an object.
  ///
  /// Several endpoints answer that way and it is easy to assume otherwise:
  /// the three lookup dictionaries of §7.3, and both halves of §7.2.4 and
  /// §7.2.5, which send the list of declared conditions bare — the request
  /// body of §7.2.5 is wrapped in `{"conditions": [...]}` but its answer is
  /// not.
  Future<List<dynamic>> sendList(
    String method,
    String path, {
    Object? body,
    Map<String, String?>? query,
    bool authenticated = true,
  }) async {
    final decoded = await _sendRaw(
      method,
      path,
      body: body,
      query: query,
      authenticated: authenticated,
    );
    if (decoded is List) return decoded;
    throw ApiFailure(
      code: ApiFailure.unexpectedShape,
      message: 'Máy chủ trả về dữ liệu không đọc được',
    );
  }

  Future<List<dynamic>> getList(
    String path, {
    Map<String, String?>? query,
    bool authenticated = true,
  }) => sendList('GET', path, query: query, authenticated: authenticated);

  Future<Map<String, dynamic>> _send(
    String method,
    String path, {
    Object? body,
    Map<String, String?>? query,
    bool authenticated = true,
    Duration? timeout,
  }) async {
    final decoded = await _sendRaw(
      method,
      path,
      body: body,
      query: query,
      authenticated: authenticated,
      timeout: timeout,
    );
    if (decoded is Map<String, dynamic>) return decoded;
    // `204 No Content` is a success with nothing in it — §7.7.4 answers that
    // way. An empty map rather than a failure: the caller asked for the
    // action, not for a body.
    if (decoded == null) return const {};
    throw ApiFailure(
      code: ApiFailure.unexpectedShape,
      message: 'Máy chủ trả về dữ liệu không đọc được',
    );
  }

  Future<dynamic> _sendRaw(
    String method,
    String path, {
    Object? body,
    Map<String, String?>? query,
    bool authenticated = true,
    Duration? timeout,
    bool isRetry = false,
  }) async {
    final response = await _dispatch(
      method,
      path,
      body: body,
      query: query,
      authenticated: authenticated,
      timeout: timeout,
    );

    if (response.statusCode >= 200 && response.statusCode < 300) {
      if (response.bodyBytes.isEmpty) return null;
      try {
        return jsonDecode(utf8.decode(response.bodyBytes));
      } on FormatException {
        throw ApiFailure(
          code: ApiFailure.unexpectedShape,
          message: 'Máy chủ trả về dữ liệu không đọc được',
          status: response.statusCode,
        );
      }
    }

    final failure = _failureFrom(response);

    // An expired access token is the one failure worth handling instead of
    // reporting: refresh once, then replay the original request once. Both
    // "once"es matter — `isRetry` is what stops a server that answers 401 to
    // everything, refresh included, from turning into an endless loop.
    if (!isRetry &&
        authenticated &&
        failure.code == ApiFailure.tokenExpired &&
        _refreshToken != null) {
      if (await _refresh()) {
        return _sendRaw(
          method,
          path,
          body: body,
          query: query,
          authenticated: authenticated,
          timeout: timeout,
          isRetry: true,
        );
      }
    }

    throw failure;
  }

  Future<http.Response> _dispatch(
    String method,
    String path, {
    Object? body,
    Map<String, String?>? query,
    bool authenticated = true,
    Duration? timeout,
  }) async {
    final uri = _uri(path, query);
    final headers = <String, String>{
      'Accept': 'application/json',
      if (body != null && body is! _Upload)
        'Content-Type': 'application/json; charset=utf-8',
      if (authenticated && _accessToken != null)
        'Authorization': 'Bearer $_accessToken',
    };
    final payload = body == null || body is _Upload ? null : jsonEncode(body);

    try {
      final request = switch (method) {
        // Built here, so that a replay after a refresh gets a new one: a
        // multipart request can only be sent once.
        _ when body is _Upload => _http
            .send(body.request(method, uri, headers))
            .then(http.Response.fromStream),
        'GET' => _http.get(uri, headers: headers),
        'POST' => _http.post(uri, headers: headers, body: payload),
        'PUT' => _http.put(uri, headers: headers, body: payload),
        'PATCH' => _http.patch(uri, headers: headers, body: payload),
        'DELETE' => _http.delete(uri, headers: headers, body: payload),
        _ => throw ArgumentError('unsupported method $method'),
      };
      return await request.timeout(timeout ?? this.timeout);
    } on TimeoutException {
      throw ApiFailure.timedOut();
    } on ApiFailure {
      rethrow;
    } catch (e) {
      // `SocketException`, `ClientException`, a handshake error: from the
      // user's side these are one thing — the server did not answer.
      throw ApiFailure.unreachable(e);
    }
  }

  Uri _uri(String path, Map<String, String?>? query) {
    final cleaned = path.startsWith('/') ? path : '/$path';
    final uri = Uri.parse('$baseUrl$cleaned');
    if (query == null || query.isEmpty) return uri;
    return uri.replace(
      queryParameters: {
        ...uri.queryParameters,
        for (final e in query.entries)
          if (e.value != null) e.key: e.value!,
      },
    );
  }

  ApiFailure _failureFrom(http.Response response) {
    if (response.bodyBytes.isEmpty) {
      return ApiFailure(
        code: ApiFailure.unexpectedShape,
        message: 'Máy chủ trả về lỗi ${response.statusCode}',
        status: response.statusCode,
      );
    }
    try {
      final decoded = jsonDecode(utf8.decode(response.bodyBytes));
      if (decoded is Map<String, dynamic>) {
        return ApiFailure.fromEnvelope(response.statusCode, decoded);
      }
    } on FormatException {
      // Falls through: an HTML error page from a proxy, for instance.
    }
    return ApiFailure(
      code: ApiFailure.unexpectedShape,
      message: 'Máy chủ trả về lỗi ${response.statusCode}',
      status: response.statusCode,
    );
  }

  /// §7.1.3. Returns whether a new pair arrived.
  ///
  /// The refresh call goes out **unauthenticated** on purpose: the access
  /// token it is replacing is the expired one, and sending it would be asking
  /// the server to validate the very thing that just failed.
  Future<bool> _refresh() async {
    final token = _refreshToken;
    if (token == null) return false;
    try {
      final response = await _dispatch(
        'POST',
        '/auth/refresh',
        body: {'refreshToken': token},
        authenticated: false,
      );
      if (response.statusCode < 200 || response.statusCode >= 300) {
        clearTokens();
        onSignedOut?.call();
        return false;
      }
      final decoded = jsonDecode(utf8.decode(response.bodyBytes));
      if (decoded is! Map<String, dynamic>) {
        clearTokens();
        onSignedOut?.call();
        return false;
      }
      final access = decoded['accessToken'] as String?;
      final refresh = decoded['refreshToken'] as String?;
      if (access == null || refresh == null) {
        clearTokens();
        onSignedOut?.call();
        return false;
      }
      // §7.1.3 rotates the refresh token and treats a reused one as theft,
      // so the new one has to replace the old one here or the next refresh
      // invalidates the whole chain.
      setTokens(accessToken: access, refreshToken: refresh);
      return true;
    } on ApiFailure {
      // Unreachable or timed out. The session is not necessarily over, so
      // the tokens are kept and the original failure is reported instead.
      return false;
    }
  }

  void close() => _http.close();
}

class _Upload {
  const _Upload(this.field, this.filename, this.bytes, this.fields);

  final String field;
  final String filename;
  final Uint8List bytes;
  final Map<String, String> fields;

  http.MultipartRequest request(
    String method,
    Uri uri,
    Map<String, String> headers,
  ) => http.MultipartRequest(method, uri)
    ..headers.addAll(headers)
    ..fields.addAll(fields)
    ..files.add(http.MultipartFile.fromBytes(field, bytes, filename: filename));
}
