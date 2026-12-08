// §7.11 on the screen: who may see it, and what it must not leave out.

import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/core/theme/app_theme.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/features/account/account_settings_screen.dart';
import 'package:nutrition_app/features/admin/admin_foods_screen.dart';
import 'package:nutrition_app/features/admin/admin_stats_screen.dart';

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
  'user': {
    'id': '00000001-0000-4000-8000-000000000000',
    'email': 'quantri@example.com',
    'displayName': 'Nghia QT',
    'avatarUrl': null,
    'onboardingCompletedAt': '2026-11-20T08:02:11Z',
    'createdAt': '2026-11-20T07:15:30Z',
  },
};

Map<String, Object?> _me(String role) => {
  'id': '00000001-0000-4000-8000-000000000000',
  'email': 'quantri@example.com',
  'displayName': 'Nghia QT',
  'avatarUrl': null,
  'onboardingCompletedAt': '2026-11-20T08:02:11Z',
  'hasHealthProfile': false,
  'preferenceStage': 'content',
  'role': role,
  'createdAt': '2026-11-20T07:15:30Z',
};

/// §7.11.5 with the shape that matters: no meal has been eaten, so the two
/// heaviest signal sources are 0.
final _userStats = {
  'totalUsers': 50,
  'byStage': {'cold': 0, 'content': 9, 'hybrid': 41, 'ml': 0},
  'noProfile': 0,
  'onboardingCompletionPct': 100.0,
  'signalsByWeek': [
    {'week': '2026-W49', 'count': 1762},
  ],
  'bySignalSource': {
    'feedback': 0,
    'diary': 0,
    'swipe': 1762,
    'plan_kept': 0,
    'plan_replaced': 0,
    'plan_skipped': 0,
    'random_neg': 880,
  },
  'topConditions': [
    {'conditionName': 'Đái tháo đường type 2', 'users': 6},
  ],
  'empty': false,
};

final _foodStats = {
  'totalFoods': 771,
  'activeFoods': 771,
  'byCategory': [
    {'categoryName': 'Cơm', 'count': 24},
  ],
  'byDishRole': {
    'main': 174,
    'side_protein': 236,
    'side_veg': 95,
    'soup': 68,
    'snack': 65,
    'dessert': 79,
    'drink': 54,
  },
  'missingNutrition': {'purineMg': 611, 'sugarG': 209, 'sodiumMg': 27},
  'spiceCoverage': {'nonZero': 187, 'total': 771},
  'popularityUsable': false,
  'popularityCoverage': {'nonZero': 45, 'total': 771},
  'popularityNote': 'Chưa tính từ tín hiệu thật.',
};

/// §7.11.1 with the shape the screen exists for: a dish whose purine figure
/// is missing, so the F1 filter can say nothing about it.
final _foodsPage = {
  'items': [
    {
      'id': 'f1',
      'name': 'Cháo trai',
      'categoryId': 'c1',
      'categoryName': 'Món nước',
      'dishRole': 'main',
      'spiceLevel': 0,
      'isActive': true,
      'ownerId': null,
      'servingSizeG': 300,
      'caloriesKcal': 207.2,
      'missingNutrients': ['purineMg', 'sugarG'],
    },
  ],
  'page': 1,
  'pageSize': 50,
  'totalItems': 611,
  'totalPages': 13,
};

AppSession _signedIn(String role) => AppSession(
  api: ApiClient(
    baseUrl: 'http://localhost:5055/api/v1',
    httpClient: MockClient((request) async {
      final path = request.url.path;
      if (path.endsWith('/auth/login')) return _json(_tokens);
      if (path.endsWith('/auth/me')) return _json(_me(role));
      if (path.endsWith('/admin/stats/users')) return _json(_userStats);
      if (path.endsWith('/admin/stats/foods')) return _json(_foodStats);
      if (path.endsWith('/admin/foods')) return _json(_foodsPage);
      if (path.contains('/admin/foods/')) {
        return _json({
          'food': (_foodsPage['items'] as List).first,
          // The whole point of §7.11.2's answer: the edit moved a column
          // the feature vector is built from.
          'featureVectorStale': true,
        });
      }
      if (path.endsWith('/foods')) {
        return _json({
          'items': <dynamic>[],
          'page': 1,
          'pageSize': 20,
          'totalItems': 0,
          'totalPages': 0,
        });
      }
      return _json(const {});
    }),
  ),
);

Widget _app(AppSession session, Widget home) => SessionScope(
  session: session,
  child: MaterialApp(theme: AppTheme.light, home: home),
);

void main() {
  group('who sees the administration screens', () {
    /// The role comes from §7.1.4 and decides one thing: whether a row is
    /// drawn. It grants nothing — `AdminOnlyAttribute` reads the token's
    /// own claim on every §7.11 call.
    testWidgets('an ordinary account is offered nothing', (tester) async {
      final session = _signedIn('user');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      expect(session.isAdmin, isFalse);
      expect(
        session.admin,
        isNull,
        reason: 'an ordinary account was handed the admin endpoints',
      );

      await tester.pumpWidget(_app(session, const AccountSettingsScreen()));
      await tester.pumpAndSettle();
      expect(find.text('Quản trị'), findsNothing);
    });

    testWidgets('an administrator is', (tester) async {
      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      expect(session.isAdmin, isTrue);
      expect(session.admin, isNotNull);

      await tester.pumpWidget(_app(session, const AccountSettingsScreen()));
      await tester.pumpAndSettle();
      expect(find.text('Quản trị'), findsOneWidget);
      expect(find.text('Số liệu hệ thống'), findsOneWidget);
    });

    /// Signing out must take it away, or the next account inherits an entry
    /// point it has no right to.
    testWidgets('signing out takes it away', (tester) async {
      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      expect(session.isAdmin, isTrue);

      session.signOut();
      expect(session.isAdmin, isFalse);
      expect(session.admin, isNull);
    });
  });

  group('the catalogue screen', () {
    /// It opens on the dishes with a gap, and says what the gap costs.
    /// A dish with no purine figure is not a dish that passes the gout
    /// threshold — it is one nothing can be said about.
    testWidgets('opens on the dishes the safety filter has to skip', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(1080, 2400);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminFoodsScreen()));
      await tester.pumpAndSettle();

      expect(
        find.textContaining('611 món đang bị bộ lọc an toàn bỏ qua'),
        findsOneWidget,
      );
      expect(find.text('Cháo trai'), findsOneWidget);
      // Each missing column is named, not just counted.
      expect(find.text('Thiếu purin'), findsOneWidget);
      expect(find.text('Thiếu đường'), findsOneWidget);
    });

    /// §7.11.2 answers `featureVectorStale` and the screen must SAY so.
    /// Seven of the twenty dimensions come off these columns, so an edit
    /// that is saved and forgotten leaves the model scoring the dish by
    /// numbers it no longer has — with no error anywhere.
    testWidgets('saving an edit reports that the feature vector is stale', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(1080, 2400);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminFoodsScreen()));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Cháo trai'));
      await tester.pumpAndSettle();

      // The field for the gap says what the gap means, there in the form.
      expect(
        find.textContaining('Đang trống — bộ lọc an toàn bỏ qua món này'),
        findsWidgets,
      );

      await tester.enterText(find.byType(TextField).first, '210');
      // The button is the last thing in a long sheet: scroll it into view
      // before tapping, or the tap lands on whatever is at that point.
      await tester.ensureVisible(find.text('Lưu'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Lưu'));
      await tester.pumpAndSettle();
      expect(find.text('Vector đặc trưng của món đã cũ'), findsOneWidget);
      expect(find.textContaining('Bảy trong hai mươi chiều'), findsOneWidget);
    });
  });

  group('the figures screen', () {
    testWidgets('reports the totals AND what is missing', (tester) async {
      tester.view.physicalSize = const Size(1080, 6000);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      session.profile.gender = Gender.male;

      await tester.pumpWidget(_app(session, const AdminStatsScreen()));
      await tester.pumpAndSettle();

      expect(find.text('50'), findsWidgets);
      expect(find.text('771'), findsWidgets);

      // The point of the screen. Nobody has eaten a planned meal, so the
      // two heaviest label weights contribute nothing — and a screen that
      // showed only "2642 signals" would hide exactly that.
      expect(
        find.textContaining('Chưa có tín hiệu nào từ bữa ăn thật'),
        findsOneWidget,
      );
      // A nutrient missing from 611 dishes is a threshold that cannot be
      // checked, not one that is satisfied.
      expect(find.textContaining('611 / 771 món thiếu'), findsOneWidget);
      expect(find.textContaining('BỎ QUA'), findsOneWidget);
      // `popularityUsable: false` is a conclusion, and it has to be said.
      expect(
        find.textContaining('Chưa tính từ tín hiệu thật'),
        findsOneWidget,
      );
    });

    /// The seven keys are the ENUM's own. An earlier draft of the
    /// specification used names that are not in it, and a screen reading
    /// those would show every cell as 0 with nothing to report the mistake.
    testWidgets('every signal source in the ENUM has a label', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(1080, 6000);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminStatsScreen()));
      await tester.pumpAndSettle();

      for (final label in const [
        'Chấm sao',
        'Ghi nhật ký',
        'Vuốt thẻ',
        'Giữ trong thực đơn',
        'Đổi đi',
        'Bỏ qua',
        'Mẫu âm sinh ra',
      ]) {
        expect(find.text(label), findsOneWidget, reason: label);
      }
    });
  });
}
