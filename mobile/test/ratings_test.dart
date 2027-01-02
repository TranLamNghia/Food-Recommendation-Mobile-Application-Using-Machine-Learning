// ONLINE: a comment goes out with the stars, past ratings can be read back,
// and every alternative says what the swap does to the day.

import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/core/theme/app_theme.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/models/food_brief.dart';
import 'package:nutrition_app/data/models/meal_plan.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/features/account/my_ratings_screen.dart';
import 'package:nutrition_app/features/diary/diary_screen.dart';
import 'package:nutrition_app/features/plan/widgets/plan_item_tile.dart';
import 'package:nutrition_app/features/plan/widgets/replace_sheet.dart';

http.Response _json(Object body, [int status = 200]) => http.Response(
  jsonEncode(body),
  status,
  headers: {'content-type': 'application/json; charset=utf-8'},
);

Map<String, Object?> _rating(int i) => {
  'id': 'r$i',
  'food': {'id': 'f$i', 'name': 'Món $i'},
  'rating': 4,
  'comment': i == 1 ? 'Hơi mặn' : null,
  'createdAt': '2026-12-0${i % 9 + 1}T08:00:00+07:00',
};

class _Server {
  Map<String, dynamic>? posted;
  bool refuse = false;
  int total = 1;

  Future<http.Response> answer(http.Request r) async {
    final path = r.url.path.split('/v1').last;
    const user = {
      'id': 'u1',
      'email': 'a@b.vn',
      'displayName': 'An',
      'createdAt': '2026-11-20T07:15:30Z',
      'hasHealthProfile': false,
    };
    if (path == '/auth/login') {
      return _json({
        'accessToken': 'A',
        'refreshToken': 'R',
        'expiresIn': 3600,
        'user': user,
      });
    }
    if (path == '/auth/me') return _json(user);
    if (path == '/feedbacks' && r.method == 'POST') {
      posted = jsonDecode(r.body) as Map<String, dynamic>;
      return _json({
        'id': 'r1',
        'foodId': 'f1',
        'foodName': 'Phở bò',
        'rating': 4,
        'createdAt': '2026-12-01T08:00:00+07:00',
        'profileUpdated': true,
      }, 201);
    }
    if (path == '/feedbacks') {
      if (refuse) {
        return _json({
          'error': {'code': 'INTERNAL_ERROR', 'message': 'Máy chủ bận'},
        }, 500);
      }
      final page = int.parse(r.url.queryParameters['page']!);
      final size = int.parse(r.url.queryParameters['pageSize']!);
      return _json({
        'items': [
          for (var i = (page - 1) * size + 1; i <= total; i++)
            if (i <= page * size) _rating(i),
        ],
      });
    }
    if (path == '/food-diary') {
      final now = DateTime.now();
      final day = now.toIso8601String().substring(0, 10);
      return _json({
        'from': day,
        'to': day,
        'days': [
          {
            'date': day,
            'totalCaloriesKcal': 420,
            'entries': [
              {
                'id': 'd1',
                'food': {
                  'id': 'f1',
                  'name': 'Phở bò',
                  'categoryName': 'Món nước',
                  'dishRole': 'main',
                  'caloriesKcal': 420,
                },
                'mealType': 'breakfast',
                'servingSizeG': 300,
                'actualCaloriesKcal': 420,
                'fromMealPlan': true,
                'hasFeedback': false,
                'editable': true,
                'createdAt': '${day}T00:10:00',
              },
            ],
          },
        ],
      });
    }
    return _json(const {});
  }
}

Future<void> _open(WidgetTester tester, _Server server, Widget home) async {
  tester.view.physicalSize = const Size(1000, 3200);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  final session = AppSession(
    api: ApiClient(
      baseUrl: 'http://localhost:5055/api/v1',
      httpClient: MockClient(server.answer),
    ),
  );
  await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
  await tester.pumpWidget(
    SessionScope(
      session: session,
      child: MaterialApp(
        theme: AppTheme.light,
        home: Scaffold(body: home),
      ),
    ),
  );
  await tester.pumpAndSettle();
}

FoodBrief _food(String id) => FoodBrief(
  id: id,
  name: 'Món $id',
  category: 'Món nước',
  dishRole: 'main',
  spiceLevel: 0,
  kcal: 400,
  servingSizeG: 300,
);

void main() {
  for (final comment in ['Ngon, hơi mặn', '']) {
    testWidgets('a rating is sent with comment "$comment"', (tester) async {
      final server = _Server();
      await _open(tester, server, const DiaryScreen());

      await tester.tap(find.byIcon(Icons.star_outline_rounded).at(3));
      await tester.pumpAndSettle();
      await tester.enterText(find.byType(TextField), comment);
      await tester.tap(find.text('Đánh giá'));
      await tester.pumpAndSettle();

      expect(server.posted, {
        'foodId': 'f1',
        'rating': 4,
        if (comment.isNotEmpty) 'comment': comment,
      });
    });
  }

  testWidgets('backing out of the dialog sends nothing', (tester) async {
    final server = _Server();
    await _open(tester, server, const DiaryScreen());
    await tester.tap(find.byIcon(Icons.star_outline_rounded).first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Để sau'));
    await tester.pumpAndSettle();
    expect(server.posted, isNull);
  });

  testWidgets('past ratings are listed, a page at a time', (tester) async {
    final server = _Server()..total = 23;
    await _open(tester, server, const MyRatingsScreen());

    expect(find.text('Hơi mặn'), findsOneWidget);
    expect(find.text('Món 20'), findsOneWidget);
    expect(find.text('Món 21'), findsNothing);

    await tester.tap(find.text('Xem thêm'));
    await tester.pumpAndSettle();
    expect(find.text('Món 23'), findsOneWidget);
    expect(find.text('Xem thêm'), findsNothing);
  });

  testWidgets('a failed read is not shown as an empty list', (tester) async {
    final server = _Server()..refuse = true;
    await _open(tester, server, const MyRatingsScreen());
    expect(find.textContaining('Chưa có đánh giá nào'), findsNothing);

    server.refuse = false;
    await tester.tap(find.text('Thử lại'));
    await tester.pumpAndSettle();
    expect(find.text('Món 1'), findsOneWidget);
  });

  testWidgets('a serving names its role in Vietnamese', (tester) async {
    await _open(
      tester,
      _Server(),
      PlanItemTile(
        item: MealPlanItem(food: _food('a'), score: 0.5),
        onReplace: () {},
        onEat: null,
      ),
    );
    expect(find.textContaining('Món chính'), findsOneWidget);
    expect(find.textContaining('main'), findsNothing);
  });

  testWidgets('each alternative says whether the day stays within 10 %', (
    tester,
  ) async {
    await _open(
      tester,
      _Server(),
      ReplaceSheet(
        item: MealPlanItem(food: _food('cũ'), score: 0.5),
        alternatives: [
          ReplaceOption(
            food: _food('a'),
            deltaKcal: 10,
            keepsWithinTolerance: true,
          ),
          ReplaceOption(
            food: _food('b'),
            deltaKcal: 600,
            keepsWithinTolerance: false,
          ),
          ReplaceOption(food: _food('c')),
        ],
      ),
    );
    // The role is a code on the wire, and a word on the screen.
    expect(find.textContaining('"món chính"'), findsOneWidget);
    expect(find.textContaining('vẫn trong mức lệch 10 %'), findsOneWidget);
    expect(find.textContaining('lệch quá 10 %'), findsOneWidget);
  });
}
