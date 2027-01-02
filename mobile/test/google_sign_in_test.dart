// ONLINE: signing in with Google — §7.1.8 and §7.1.9.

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
import 'package:nutrition_app/features/auth/forgot_password_screen.dart';

class _Picker extends GoogleAccountPicker {
  const _Picker(this.token, {this.available = true});

  final String? token;
  final bool available;

  @override
  bool get isAvailable => available;

  @override
  Future<GooglePick?> pick() async => switch (token) {
    final token? => (idToken: token, email: 'nghia@example.com'),
    null => null,
  };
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

final _tokens = {
  'accessToken': 'ACCESS',
  'refreshToken': 'REFRESH',
  'tokenType': 'Bearer',
  'expiresIn': 3600,
  'user': _user,
};

http.Response _refused(int status, String code, String message) => _json({
  'error': {'code': code, 'message': message},
}, status);

/// [link] answers `/auth/google/link`, given the password that was sent.
AppSession _online(
  List<http.Request> seen, {
  http.Response? answer,
  http.Response Function(String password)? link,
}) => AppSession(
      api: ApiClient(
        baseUrl: 'http://localhost:5055/api/v1',
        httpClient: MockClient((request) async {
          seen.add(request);
          final path = request.url.path;
          if (path.endsWith('/auth/google')) {
            return answer ?? _json(_tokens);
          }
          if (path.endsWith('/auth/register')) {
            return _refused(409, 'EMAIL_ALREADY_EXISTS', 'Email đã đăng ký');
          }
          if (path.endsWith('/auth/google/link')) {
            final body = jsonDecode(request.body) as Map<String, dynamic>;
            return link!(body['password'] as String);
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

  group('an address with a password account', () {
    final taken = _refused(409, 'EMAIL_ALREADY_EXISTS', 'Email đã đăng ký');
    final password = find.descendant(
      of: find.byType(BottomSheet),
      matching: find.byType(TextFormField),
    );
    const confirm = 'Liên kết và đăng nhập';

    testWidgets('asks for the password, then links and signs in', (
      tester,
    ) async {
      final seen = <http.Request>[];
      final session = _online(
        seen,
        answer: taken,
        link: (p) => p == 'dung1234'
            ? _json(_tokens)
            : _refused(401, 'INVALID_CREDENTIALS', 'Mật khẩu không đúng'),
      );
      final popped = await _open(tester, session, const _Picker('ID-TOKEN'));
      await _tapGoogle(tester);
      expect(find.textContaining('nghia@example.com đã có'), findsOneWidget);

      // Nothing typed: nothing sent.
      await tester.tap(find.text(confirm));
      await tester.pumpAndSettle();
      expect(seen.where((r) => r.url.path.endsWith('/link')), isEmpty);

      // Wrong: says so, and stays open for another try.
      await tester.enterText(password, 'sai12345');
      await tester.tap(find.text(confirm));
      await tester.pumpAndSettle();
      expect(find.text('Mật khẩu không đúng'), findsOneWidget);
      expect(popped, isEmpty);

      await tester.enterText(password, 'dung1234');
      await tester.tap(find.text(confirm));
      await tester.pumpAndSettle();
      expect(popped, [true]);
      expect(session.accountEmail, 'nghia@example.com');
      final sent = seen.lastWhere((r) => r.url.path.endsWith('/link'));
      expect(jsonDecode(sent.body), {
        'idToken': 'ID-TOKEN',
        'password': 'dung1234',
      });
    });

    testWidgets('can be put off, leaving the form usable', (tester) async {
      final popped = await _open(
        tester,
        _online([], answer: taken),
        const _Picker('ID-TOKEN'),
      );
      await _tapGoogle(tester);
      await tester.tap(find.text('Để sau'));
      await tester.pumpAndSettle();

      expect(popped, isEmpty);
      final button = tester.widget<OutlinedButton>(
        find.widgetWithText(OutlinedButton, _button),
      );
      expect(button.onPressed, isNotNull);
    });

    testWidgets('a forgotten password leads to the reset and back', (
      tester,
    ) async {
      await _open(
        tester,
        _online([], answer: taken),
        const _Picker('ID-TOKEN'),
      );
      await _tapGoogle(tester);
      await tester.tap(
        find.descendant(
          of: find.byType(BottomSheet),
          matching: find.text('Quên mật khẩu?'),
        ),
      );
      await tester.pumpAndSettle();
      expect(find.byType(ForgotPasswordScreen), findsOneWidget);
      expect(find.text('nghia@example.com'), findsOneWidget);

      await tester.pageBack();
      await tester.pumpAndSettle();
      expect(find.text(confirm), findsOneWidget);
    });
  });

  for (final available in [true, false]) {
    testWidgets('registering a taken address points at Google only when the '
        'button is there: $available', (tester) async {
      await _open(
        tester,
        _online([]),
        _Picker('ID-TOKEN', available: available),
        mode: AuthMode.register,
      );
      final fields = find.byType(TextFormField);
      await tester.enterText(fields.at(0), 'Nghĩa');
      await tester.enterText(fields.at(1), 'nghia@example.com');
      await tester.enterText(fields.at(2), 'matkhau123');
      await tester.ensureVisible(find.byType(FilledButton));
      await tester.tap(find.byType(FilledButton));
      await tester.pumpAndSettle();

      expect(find.textContaining('Email này đã có tài khoản'), findsOneWidget);
      expect(
        find.textContaining('nếu trước đây bạn dùng Google'),
        available ? findsOneWidget : findsNothing,
      );
    });
  }

  testWidgets('any other refusal is shown on the form', (tester) async {
    const message = 'Tài khoản đã bị khóa, vui lòng liên hệ quản trị';
    final popped = await _open(
      tester,
      _online([], answer: _refused(403, 'ACCOUNT_DISABLED', message)),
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
