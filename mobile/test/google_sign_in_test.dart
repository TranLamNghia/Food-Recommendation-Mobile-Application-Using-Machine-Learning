// ONLINE: signing in with Google — §7.1.8.

import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/core/theme/app_theme.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/google_account.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/features/auth/auth_screen.dart';

class _Picker extends GoogleAccountPicker {
  const _Picker(this.token, {this.available = true});

  final String? token;
  final bool available;

  @override
  bool get isAvailable => available;

  @override
  Future<String?> pick() async => token;
}

final _user = {
  'id': '00000001-0000-4000-8000-000000000000',
  'email': 'nghia@example.com',
  'displayName': 'Nghĩa',
  'avatarUrl': null,
  'onboardingCompletedAt': null,
  'createdAt': '2026-11-20T07:15:30Z',
};

http.Response _json(Object body, [int status = 200]) => http.Response(
  jsonEncode(body),
  status,
  headers: {'content-type': 'application/json; charset=utf-8'},
);

AppSession _online(List<http.Request> seen, {http.Response? answer}) =>
    AppSession(
      api: ApiClient(
        baseUrl: 'http://localhost:5055/api/v1',
        httpClient: MockClient((request) async {
          seen.add(request);
          final path = request.url.path;
          if (path.endsWith('/auth/google')) {
            return answer ??
                _json({
                  'accessToken': 'ACCESS',
                  'refreshToken': 'REFRESH',
                  'tokenType': 'Bearer',
                  'expiresIn': 3600,
                  'user': _user,
                });
          }
          if (path.endsWith('/auth/me')) {
            return _json({..._user, 'hasHealthProfile': false});
          }
          return _json({
            'items': <dynamic>[],
            'page': 1,
            'pageSize': 20,
            'totalItems': 0,
            'totalPages': 0,
          });
        }),
      ),
    );

const _button = 'Tiếp tục với Google';

/// Opens the auth screen from a page, and reports what it popped with.
Future<List<bool?>> _open(
  WidgetTester tester,
  AppSession session,
  GoogleAccountPicker picker, {
  AuthMode mode = AuthMode.login,
}) async {
  final popped = <bool?>[];
  await tester.pumpWidget(
    SessionScope(
      session: session,
      child: MaterialApp(
        theme: AppTheme.light,
        home: Builder(
          builder: (context) => TextButton(
            onPressed: () async => popped.add(
              await Navigator.of(context).push<bool>(
                MaterialPageRoute(
                  builder: (_) => AuthScreen(mode: mode, google: picker),
                ),
              ),
            ),
            child: const Text('open'),
          ),
        ),
      ),
    ),
  );
  await tester.tap(find.text('open'));
  await tester.pumpAndSettle();
  return popped;
}

Future<void> _tapGoogle(WidgetTester tester) async {
  await tester.ensureVisible(find.text(_button));
  await tester.tap(find.text(_button));
  await tester.pumpAndSettle();
}

void main() {
  for (final mode in AuthMode.values) {
    testWidgets('signs in from the ${mode.name} form, with no field filled', (
      tester,
    ) async {
      final seen = <http.Request>[];
      final session = _online(seen);
      final popped = await _open(
        tester,
        session,
        const _Picker('ID-TOKEN'),
        mode: mode,
      );
      await _tapGoogle(tester);

      expect(popped, [true]);
      expect(session.accountEmail, 'nghia@example.com');
      final sent = seen.singleWhere((r) => r.url.path.endsWith('/auth/google'));
      expect(jsonDecode(sent.body), {'idToken': 'ID-TOKEN'});
      expect(sent.headers.containsKey('Authorization'), isFalse);
      // The profile is read back with the tokens that came of it.
      final me = seen.firstWhere((r) => r.url.path.endsWith('/auth/me'));
      expect(me.headers['Authorization'], 'Bearer ACCESS');
    });
  }

  testWidgets('closing the Google window asks the server nothing', (
    tester,
  ) async {
    final seen = <http.Request>[];
    final popped = await _open(tester, _online(seen), const _Picker(null));
    await _tapGoogle(tester);

    expect(popped, isEmpty);
    expect(seen.where((r) => r.url.path.endsWith('/auth/google')), isEmpty);
    final button = tester.widget<OutlinedButton>(
      find.widgetWithText(OutlinedButton, _button),
    );
    expect(button.onPressed, isNotNull);
  });

  testWidgets('an address with a password account says so', (tester) async {
    const message =
        'Email này đã đăng ký bằng mật khẩu. Hãy đăng nhập bằng mật khẩu.';
    final popped = await _open(
      tester,
      _online(
        [],
        answer: _json({
          'error': {'code': 'EMAIL_ALREADY_EXISTS', 'message': message},
        }, 409),
      ),
      const _Picker('ID-TOKEN'),
    );
    await _tapGoogle(tester);

    expect(popped, isEmpty);
    expect(find.text(message), findsOneWidget);
  });

  testWidgets('no button without a client id, or without a server', (
    tester,
  ) async {
    await _open(
      tester,
      _online([]),
      const _Picker('ID-TOKEN', available: false),
    );
    expect(find.text(_button), findsNothing);
    await tester.pumpWidget(const SizedBox());

    await _open(tester, AppSession(), const _Picker('ID-TOKEN'));
    expect(find.text(_button), findsNothing);
  });
}
