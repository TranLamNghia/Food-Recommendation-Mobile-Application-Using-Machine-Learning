import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/data/token_store.dart';

/// Staying signed in across a restart — §7.1.3.
///
/// The app used to keep both tokens in memory only, so closing it meant
/// signing in again. What makes this more than a convenience is the
/// rotation rule: §7.1.3 revokes the old refresh token on every use and
/// reads a REUSED one as theft, cutting the whole chain. So a stored copy
/// that falls behind the one in memory does not merely fail to restore —
/// the next launch signs the user out of every device they own.
///
/// These checks pin the two halves of that: the stored value follows every
/// rotation, and a rejected token is thrown away rather than retried at
/// each launch.
void main() {
  const tokens = {
    'accessToken': 'access-1',
    'refreshToken': 'refresh-1',
    'tokenType': 'Bearer',
    'expiresIn': 3600,
  };

  const account = {
    'id': 'u1',
    'email': 'a@b.vn',
    'displayName': 'Nghĩa',
    'role': 'user',
    'onboardingCompletedAt': null,
    'hasHealthProfile': false,
  };

  http.Response json(Object body, [int code = 200]) =>
      http.Response(jsonEncode(body), code,
          headers: {'content-type': 'application/json; charset=utf-8'});

  group('the refresh token on disk', () {
    test('follows every rotation, because a stale one cuts the chain', () async {
      final store = MemoryTokenStore();
      var issued = 0;
      final client = ApiClient(
        baseUrl: 'https://x.test/api/v1',
        tokenStore: store,
        httpClient: MockClient((request) async {
          if (request.url.path.endsWith('/auth/refresh')) {
            issued++;
            return json({...tokens, 'refreshToken': 'refresh-${issued + 1}'});
          }
          return json(const {});
        }),
      );

      client.setTokens(accessToken: 'access-1', refreshToken: 'refresh-1');
      await Future<void>.delayed(Duration.zero); // the write is not awaited
      expect(await store.read(), 'refresh-1');

      await client.restore('refresh-1');
      await Future<void>.delayed(Duration.zero);
      expect(
        await store.read(),
        'refresh-2',
        reason: 'the rotated token replaced the spent one',
      );
    });

    test('is thrown away once the server rejects it', () async {
      final store = MemoryTokenStore();
      await store.write('expired');
      final client = ApiClient(
        baseUrl: 'https://x.test/api/v1',
        tokenStore: store,
        httpClient: MockClient((_) async => json(const {}, 401)),
      );

      expect(await client.restore('expired'), isFalse);
      await Future<void>.delayed(Duration.zero);
      expect(
        await store.read(),
        isNull,
        reason: 'keeping it would retry the same dead value at every launch',
      );
      expect(client.hasSession, isFalse);
    });
  });

  group('restoreSession', () {
    AppSession sessionWith(
      TokenStore store,
      Future<http.Response> Function(http.Request) handler,
    ) => AppSession(
      api: ApiClient(
        baseUrl: 'https://x.test/api/v1',
        tokenStore: store,
        httpClient: MockClient(handler),
      ),
    );

    test('picks up a stored session and reads the account back', () async {
      final store = MemoryTokenStore();
      await store.write('refresh-1');
      final seen = <String>[];

      final session = sessionWith(store, (request) async {
        final path = request.url.path;
        seen.add(path);
        if (path.endsWith('/auth/refresh')) return json(tokens);
        if (path.endsWith('/auth/me')) return json(account);
        if (path.endsWith('/foods')) {
          return json(const {'items': [], 'page': 1, 'totalPages': 0});
        }
        return json(const {});
      });

      expect(await session.restoreSession(), isTrue);
      expect(session.accountEmail, 'a@b.vn');
      expect(
        seen.any((p) => p.endsWith('/auth/refresh')),
        isTrue,
        reason: 'the stored token is exchanged, never used as an access one',
      );
    });

    test('reports no session when nothing was stored', () async {
      final session = sessionWith(
        MemoryTokenStore(),
        (_) async => json(const {}),
      );

      expect(await session.restoreSession(), isFalse);
    });

    test('reports no session when the stored token is refused', () async {
      final store = MemoryTokenStore();
      await store.write('revoked');
      final session = sessionWith(
        store,
        (_) async => json(const {}, 401),
      );

      expect(await session.restoreSession(), isFalse);
      expect(session.accountEmail, isNull);
    });
  });
}
