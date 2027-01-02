// ONLINE: editing one answer from the "Tôi" tab has to reach the server.
//
// It used not to: the screen said "Đã lưu" while nothing was sent, so a
// newly declared allergy lived until the app was closed.

import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/core/theme/app_theme.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/features/account/account_screen.dart';
import 'package:nutrition_app/features/onboarding/steps/birth_year_step.dart';

http.Response _json(Object body, [int status = 200]) => http.Response(
  jsonEncode(body),
  status,
  headers: {'content-type': 'application/json; charset=utf-8'},
);

const _user = {
  'id': 'u1',
  'email': 'a@b.vn',
  'displayName': 'An',
  'createdAt': '2026-11-20T07:15:30Z',
  'hasHealthProfile': false,
};

const _targets = {
  'bmrKcal': 1655,
  'tdeeKcal': 2565,
  'dailyCaloriesTarget': 2565,
  'macroTargets': {
    'proteinPct': 15,
    'proteinG': 96.2,
    'carbsPct': 60,
    'carbsG': 384.8,
    'fatPct': 25,
    'fatG': 71.3,
  },
  'mealDistribution': <Object>[],
};

class _Server {
  final calls = <String>[];
  Map<String, dynamic>? profile;
  Map<String, dynamic>? conditions;
  bool refuse = false;

  /// Statuses of breakfast and lunch in today's stored plan.
  String breakfast = 'suggested';

  Map<String, Object?> _plan(String date) => {
    'id': 'p-$date',
    'planDate': date,
    'targets': {'caloriesKcal': 2565, 'proteinG': 96, 'carbsG': 384, 'fatG': 71},
    'actuals': {'caloriesKcal': 1000, 'proteinG': 40, 'carbsG': 100, 'fatG': 20},
    'calorieDeviationPct': 0,
    'meals': [
      for (final (type, status) in [
        ('breakfast', breakfast),
        ('lunch', 'suggested'),
      ])
        {
          'mealType': type,
          'targetCaloriesKcal': 500,
          'actualCaloriesKcal': 500,
          'items': [
            {
              'id': '$date-$type',
              'food': {
                'id': 'f-$type',
                'name': 'Món $type',
                'categoryName': 'Thử',
                'dishRole': 'main',
                'spiceLevel': 0,
                'caloriesKcal': 500,
                'servingSizeG': 300,
              },
              'portionMultiplier': 1,
              'status': status,
            },
          ],
        },
    ],
  };

  Future<http.Response> answer(http.Request r) async {
    final path = r.url.path.split('/v1').last;
    calls.add('${r.method} $path');
    if (path == '/auth/login') {
      return _json({
        'accessToken': 'A',
        'refreshToken': 'R',
        'expiresIn': 3600,
        'user': _user,
      });
    }
    if (path == '/auth/me') return _json(_user);
    if (path == '/conditions') {
      return _json([
        {
          'id': 6,
          'code': 'allergy_seafood',
          'nameVi': 'Dị ứng hải sản',
          'conditionType': 'allergy',
        },
      ]);
    }
    if (refuse && r.method == 'PUT') {
      return _json({
        'error': {'code': 'INTERNAL_ERROR', 'message': 'Máy chủ bận'},
      }, 500);
    }
    if (path == '/profile' && r.method == 'PUT') {
      profile = jsonDecode(r.body) as Map<String, dynamic>;
      return _json({
        'profile': {
          ...profile!,
          'id': 'h1',
          'bmi': 22.1,
          'age': 25,
          'conditions': <Object>[],
        },
        'nutritionTargets': _targets,
      });
    }
    if (path == '/profile/conditions') {
      conditions = jsonDecode(r.body) as Map<String, dynamic>;
      return _json(<Object>[]);
    }
    if (path == '/meal-plans') {
      final date = r.method == 'POST'
          ? (jsonDecode(r.body) as Map)['planDate'] as String
          : r.url.queryParameters['date']!;
      return _json(_plan(date));
    }
    return _json(const {});
  }
}

Future<AppSession> _open(WidgetTester tester, _Server server) async {
  tester.view.physicalSize = const Size(1000, 2600);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  final session = AppSession(
    api: ApiClient(
      baseUrl: 'http://localhost:5055/api/v1',
      httpClient: MockClient(server.answer),
    ),
  );
  await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
  session.profile
    ..gender = Gender.male
    ..birthday = DateTime(2001)
    ..heightCm = 170
    ..weightKg = 64
    ..activity = ActivityLevel.moderate
    ..goal = HealthGoal.maintain;
  await tester.pumpWidget(
    SessionScope(
      session: session,
      child: MaterialApp(theme: AppTheme.light, home: const AccountScreen()),
    ),
  );
  await tester.pumpAndSettle();
  server.calls.clear();
  return session;
}

Future<void> _declareSeafood(WidgetTester tester) async {
  await tester.tap(find.text('Dị ứng & chế độ ăn'));
  await tester.pumpAndSettle();
  await tester.tap(find.text('Dị ứng hải sản'));
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('a new allergy is sent, and the week is read again', (
    tester,
  ) async {
    final server = _Server();
    final session = await _open(tester, server);

    await _declareSeafood(tester);
    await tester.tap(find.text('Lưu thay đổi'));
    await tester.pumpAndSettle();

    expect(server.conditions!['conditions'], [
      containsPair('conditionId', 6),
    ]);
    expect(
      server.calls.where((c) => c == 'GET /meal-plans'),
      hasLength(7),
    );
    expect(server.calls, isNot(contains('POST /meal-plans')));
    expect(session.todayPlan!.id, startsWith('p-'));
    expect(find.textContaining('Đã lưu.'), findsOneWidget);
  });

  testWidgets('a day already started has its untouched meals rebuilt', (
    tester,
  ) async {
    final server = _Server()..breakfast = 'eaten';
    await _open(tester, server);

    await _declareSeafood(tester);
    await tester.tap(find.text('Lưu thay đổi'));
    await tester.pumpAndSettle();

    expect(server.calls, contains('POST /meal-plans'));
  });

  testWidgets('a changed goal goes to the profile', (tester) async {
    final server = _Server();
    await _open(tester, server);

    await tester.tap(find.text('Mục tiêu'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Ăn uống lành mạnh'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Lưu thay đổi'));
    await tester.pumpAndSettle();

    expect(server.profile!['goal'], 'healthy_eating');
    expect(server.conditions, isNull);
  });

  testWidgets('a refused save puts the old answer back and says so', (
    tester,
  ) async {
    final server = _Server()..refuse = true;
    final session = await _open(tester, server);

    await _declareSeafood(tester);
    await tester.tap(find.text('Lưu thay đổi'));
    await tester.pumpAndSettle();

    expect(session.profile.allergies, isEmpty);
    expect(find.textContaining('Chưa lưu được'), findsOneWidget);
    expect(find.textContaining('Đã lưu.'), findsNothing);
  });

  testWidgets('a birth year too recent to save is pulled into range', (
    tester,
  ) async {
    final profile = HealthProfile()..birthday = DateTime(DateTime.now().year - 10);
    await tester.pumpWidget(
      MaterialApp(
        theme: AppTheme.light,
        home: BirthYearStep(
          profile: profile,
          progress: 0.5,
          onBack: null,
          onNext: () {},
        ),
      ),
    );
    await tester.tap(find.byType(FilledButton));
    await tester.pumpAndSettle();

    expect(profile.birthday!.year, DateTime.now().year - 13);
  });

  testWidgets('backing out keeps the old answer and sends nothing', (
    tester,
  ) async {
    final server = _Server();
    final session = await _open(tester, server);

    await _declareSeafood(tester);
    await tester.binding.handlePopRoute();
    await tester.pumpAndSettle();

    expect(session.profile.allergies, isEmpty);
    expect(server.calls.where((c) => c.startsWith('PUT')), isEmpty);
  });
}
