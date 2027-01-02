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
import 'package:nutrition_app/features/admin/admin_shell.dart';
import 'package:nutrition_app/features/admin/admin_foods_screen.dart';
import 'package:nutrition_app/features/admin/admin_rules_screen.dart';
import 'package:nutrition_app/features/admin/admin_users_screen.dart';
import 'package:nutrition_app/features/admin/admin_models_screen.dart';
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
  'missingNutrition': {'purine_mg': 611, 'sugarG': 209, 'sodiumMg': 27},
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
      // Column names, as the server really sends them.
      'missingNutrients': ['purine_mg', 'sugar_g', 'calcium_mg', 'iron_mg', 'zinc_mg'],
    },
  ],
  'page': 1,
  'pageSize': 50,
  'totalItems': 611,
  'totalPages': 13,
};

/// §7.11.3: one ordinary account that has never been measured, and one
/// administrator. `stage: null` is not `cold` — nothing has been measured.
final _usersPage = {
  'items': [
    {
      'id': 'u1',
      'email': 'nguoidung@example.com',
      'displayName': 'Người dùng',
      'role': 'user',
      'isActive': true,
      'onboardingCompletedAt': null,
      'stage': null,
      'nSignals': null,
      'createdAt': '2026-11-20T07:15:30Z',
    },
    {
      'id': 'u2',
      'email': 'quantri@example.com',
      'displayName': 'Nghia QT',
      'role': 'admin',
      'isActive': true,
      'onboardingCompletedAt': '2026-11-20T08:02:11Z',
      'stage': 'hybrid',
      'nSignals': 37,
      'createdAt': '2026-11-20T07:15:30Z',
    },
  ],
  'page': 1,
  'pageSize': 50,
  'totalItems': 2,
  'totalPages': 1,
};

/// §7.11.7: hypertension with one nutrient limit and one tag rule.
final _conditions = [
  {
    'id': 1,
    'code': 'hypertension',
    'nameVi': 'Tăng huyết áp',
    'conditionType': 'disease',
    'description': null,
    'affectedUsers': 6,
    'rules': [
      {
        'id': 'r1',
        'ruleType': 'nutrient_limit',
        'nutrient': 'sodium_mg',
        'comparator': 'lte',
        'threshold': 2000.0,
        'scope': 'per_day',
        'isHard': true,
        'penalty': null,
        'severityMin': 'mild',
        'evidenceLevel': 'published',
        'note': null,
        'tagId': null,
        'tagName': null,
      },
      {
        'id': 'r2',
        'ruleType': 'exclude_tag',
        'tagId': 3,
        'tagName': 'Nhiều muối',
        'nutrient': null,
        'comparator': null,
        'threshold': null,
        'scope': 'per_serving',
        'isHard': true,
        'penalty': null,
        'severityMin': 'severe',
        'evidenceLevel': 'definitional',
        'note': null,
      },
    ],
  },
];

/// §7.5.2 for the dish the catalogue tests edit.
///
/// Complete except `sugarG` and `purineMg` -- the two `missingNutrients`
/// the list element reports -- and carrying one allergen tag, so a save
/// built from the list element alone would be caught twice over: it would
/// zero `proteinG` and delete tag 7.
const _foodDetail = <String, dynamic>{
  'id': 'f1',
  'ownerId': null,
  'name': 'Cháo trai',
  'description': 'Công thức: trai 60g + gạo 70g',
  'category': {'id': 'c1', 'name': 'Món nước'},
  'dishRole': 'main',
  'spiceLevel': 1,
  'imageUrl': 'https://res.cloudinary.com/demo/image/upload/chao-trai.jpg',
  'nutrition': {
    'servingSizeG': 400,
    'caloriesKcal': 207.0,
    'proteinG': 11.4,
    'carbsG': 30.2,
    'fatG': 4.1,
    'fiberG': 1.2,
    'sugarG': null,
    'sodiumMg': 480.0,
    'purineMg': null,
  },
  'tags': [
    {'id': 7, 'nameVi': 'Hải sản', 'tagType': 'allergen'},
  ],
  'isSafeForUser': true,
  'warnings': <dynamic>[],
};

/// What the ML service answers while the other job still holds the lock.
const _mlBusy = {
  'error': {
    'code': 'ML_BUSY',
    'message': 'Dịch vụ ML đang bận',
  },
};

AppSession _signedIn(
  String role, {
  void Function(Uri url)? onGet,
  void Function(Map<String, dynamic> body)? onPutFood,
  void Function(Map<String, dynamic> body)? onPostFood,
  void Function(Map<String, dynamic> body)? onBuildDataset,
  void Function(Map<String, dynamic> body)? onTrain,
  /// §7.11.10/11 share ONE lock on the ML service, so the second job
  /// started before the first finishes really does answer 409.
  bool mlBusy = false,
  /// §7.5.1 answers `503 ML_UNAVAILABLE` whenever the ML service is
  /// down — and the session reads it at sign-in, for the bookmark lists.
  bool foodsDown = false,
}) => AppSession(
  api: ApiClient(
    baseUrl: 'http://localhost:5055/api/v1',
    httpClient: MockClient((request) async {
      final path = request.url.path;
      if (request.method == 'GET') onGet?.call(request.url);
      if (path.endsWith('/auth/login')) return _json(_tokens);
      if (path.endsWith('/auth/me')) return _json(_me(role));
      if (path.endsWith('/admin/stats/users')) return _json(_userStats);
      if (path.endsWith('/admin/stats/foods')) return _json(_foodStats);
      if (path.endsWith('/admin/foods')) {
        // §7.11.9 — adding a dish. The mock holds the body so a test can
        // see what was actually sent.
        if (request.method == 'POST') {
          onPostFood?.call(
            jsonDecode(request.body) as Map<String, dynamic>,
          );
          return _json(
            (_foodsPage['items'] as List).first as Map<String, dynamic>,
            201,
          );
        }
        return _json(_foodsPage);
      }
      if (path.endsWith('/tags')) {
        return _json([
          {'id': 1, 'nameVi': 'Có hải sản', 'tagType': 'allergen'},
          {'id': 7, 'nameVi': 'Món chay', 'tagType': 'diet'},
        ]);
      }
      if (path.endsWith('/food-categories')) {
        return _json([
          {'id': 'c1', 'name': 'Món nước'},
          {'id': 'c2', 'name': 'Cơm'},
        ]);
      }
      if (path.endsWith('/admin/users')) {
        // The figures screen asks a second time, filtered, to find out how
        // many accounts are simulated. §7.11.3's `q` is the filter; the
        // server does the counting.
        if (request.url.queryParameters['q'] == '@local.invalid') {
          return _json({..._usersPage, 'totalItems': 50});
        }
        return _json(_usersPage);
      }
      if (path.endsWith('/admin/models/dataset')) {
        onBuildDataset?.call(
          jsonDecode(request.body) as Map<String, dynamic>,
        );
        if (mlBusy) return _json(_mlBusy, 409);
        return _json({
          'jobId': 'dataset-20270101-091500',
          'status': 'queued',
          'startedAt': '2027-01-01T09:15:00+07:00',
          'datasetVersion': 'ds-2701010915',
        }, 202);
      }
      if (path.endsWith('/admin/models/train')) {
        onTrain?.call(jsonDecode(request.body) as Map<String, dynamic>);
        if (mlBusy) return _json(_mlBusy, 409);
        return _json({
          'jobId': 'train-20270101-092000',
          'status': 'queued',
          'startedAt': '2027-01-01T09:20:00+07:00',
        }, 202);
      }
      if (path.endsWith('/admin/conditions')) return _json(_conditions);
      if (path.contains('/admin/condition-rules/')) {
        // §7.11.8's own answer for a rule that empties a required role:
        // measured, refused, and NOT stored.
        return http.Response(
          jsonEncode({
            'error': {
              'code': 'RULE_TOO_RESTRICTIVE',
              'message':
                  'Quy tắc này làm cạn vai trò món main, nên Bước 4 '
                  'không dựng nổi thực đơn. Chưa lưu.',
            },
          }),
          422,
          headers: {'content-type': 'application/json; charset=utf-8'},
        );
      }
      if (path.contains('/admin/foods/')) {
        // §7.11.2 REPLACES the dish, so the mock refuses a partial body
        // exactly as the server does -- the same `400 VALIDATION_FAILED`,
        // field for field. A mock that accepted anything is what let the
        // console ship a save button that had never once worked: it sent
        // `{"nutrition": {...}}` and nothing else, and the real endpoint
        // answered 400 every time.
        final body =
            jsonDecode(request.body) as Map<String, dynamic>? ?? const {};
        const required = [
          'name',
          'categoryId',
          'dishRole',
          'servingSizeG',
          'isActive',
          'nutrition',
          // Not required by the endpoint's attributes, but its absence
          // DELETES every tag the dish has. For the purposes of this
          // suite, forgetting it is a failure.
          'tagIds',
        ];
        onPutFood?.call(body);
        final absent = [for (final k in required) if (!body.containsKey(k)) k];
        if (absent.isNotEmpty ||
            (body['nutrition'] as Map?)?['calories'] == null) {
          return http.Response(
            jsonEncode({
              'error': {
                'code': 'VALIDATION_FAILED',
                'message': 'Dữ liệu gửi lên không hợp lệ',
                'details': [
                  for (final k in absent) {'field': k, 'message': 'Thiếu $k'},
                ],
              },
            }),
            400,
            headers: {'content-type': 'application/json; charset=utf-8'},
          );
        }
        return _json({
          'food': (_foodsPage['items'] as List).first,
          // The whole point of §7.11.2's answer: the edit moved a column
          // the feature vector is built from.
          'featureVectorStale': true,
        });
      }
      // §7.5.2, which the edit form reads before it will let anyone type:
      // the list element it was opened from carries no figures at all.
      if (path.contains('/foods/')) return _json(_foodDetail);
      if (path.endsWith('/foods')) {
        if (foodsDown) {
          return _json(const {
            'error': {
              'code': 'ML_UNAVAILABLE',
              'message': 'Hệ thống gợi ý đang tạm thời không khả dụng. Vui '
                  'lòng thử lại sau ít phút.',
            },
          }, 503);
        }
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
  // The views carry no `Scaffold` of their own — `AdminShell` owns
  // the frame — so a test mounting one supplies it here.
  child: MaterialApp(
    theme: AppTheme.light,
    home: Scaffold(body: SafeArea(child: home)),
  ),
);

void main() {
  group('finding something in a long list', () {
    Future<List<Uri>> open(WidgetTester tester, Widget view) async {
      tester.view.physicalSize = const Size(2800, 1800);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);
      final asked = <Uri>[];
      final session = _signedIn('admin', onGet: asked.add);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, view));
      await tester.pumpAndSettle();
      return asked;
    }

    Future<void> choose(WidgetTester tester, String all, String one) async {
      await tester.tap(find.text(all));
      await tester.pumpAndSettle();
      await tester.tap(find.text(one).last);
      await tester.pumpAndSettle();
    }

    Map<String, String> last(List<Uri> asked, String path) =>
        asked.lastWhere((u) => u.path.endsWith(path)).queryParameters;

    testWidgets('dishes: name, group, status and the next page', (
      tester,
    ) async {
      final asked = await open(tester, const AdminFoodsView());

      await tester.tap(find.byTooltip('Trang sau'));
      await tester.pumpAndSettle();
      expect(last(asked, '/admin/foods')['page'], '2');

      await tester.enterText(find.byType(TextField).first, ' cháo ');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pumpAndSettle();
      await choose(tester, 'Mọi nhóm món', 'Cơm');
      await choose(tester, 'Mọi trạng thái', 'Đã tắt');

      final query = last(asked, '/admin/foods');
      expect(query['q'], 'cháo');
      expect(query['categoryId'], 'c2');
      expect(query['isActive'], 'false');
      // A new filter starts from the first page again.
      expect(query['page'], '1');
      expect(find.textContaining('món khớp bộ lọc'), findsOneWidget);
    });

    testWidgets('accounts: role and status', (tester) async {
      final asked = await open(tester, const AdminUsersView());

      await choose(tester, 'Mọi vai trò', 'Quản trị viên');
      await choose(tester, 'Mọi trạng thái', 'Đã khóa');

      final query = last(asked, '/admin/users');
      expect(query['role'], 'admin');
      expect(query['isActive'], 'false');
    });

    testWidgets('figures: the signals follow the chosen window', (
      tester,
    ) async {
      final asked = await open(tester, const AdminStatsView());

      await tester.tap(find.text('7 ngày qua'));
      await tester.pumpAndSettle();
      final week = last(asked, '/admin/stats/users');
      expect(
        DateTime.parse(week['to']!).difference(DateTime.parse(week['from']!)),
        const Duration(days: 6),
      );

      await tester.tap(find.text('Từ trước tới nay'));
      await tester.pumpAndSettle();
      expect(last(asked, '/admin/stats/users'), isEmpty);
    });
  });

  group('who sees the console', () {
    /// The role comes from §7.1.4 and decides one thing: whether the
    /// console opens. It grants nothing — `AdminOnlyAttribute` reads the
    /// token's own claim on every §7.11 call.
    testWidgets('an ordinary account is refused, and told why', (tester) async {
      final session = _signedIn('user');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      expect(session.isAdmin, isFalse);
      expect(
        session.admin,
        isNull,
        reason: 'an ordinary account was handed the admin endpoints',
      );

      await tester.pumpWidget(
        SessionScope(
          session: session,
          child: const MaterialApp(home: AdminShell()),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.text('Tài khoản này không có quyền quản trị'),
        findsOneWidget,
      );
      expect(find.text('Số liệu'), findsNothing);
    });

    testWidgets('an administrator gets the rail and the first view', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(
        SessionScope(
          session: session,
          child: const MaterialApp(home: AdminShell()),
        ),
      );
      await tester.pumpAndSettle();

      // Four destinations down the rail, and the signed-in address under
      // the title so nobody edits the catalogue as the wrong person.
      for (final label in const [
        'Số liệu',
        'Danh mục món',
        'Tài khoản',
        'Bệnh lý',
      ]) {
        expect(find.text(label), findsWidgets, reason: label);
      }
      expect(find.text('quantri@example.com'), findsOneWidget);
    });

    /// Not signed in at all is a third state, and it is a sign-in card —
    /// there is no registering here and nowhere else to go.
    testWidgets('a visitor gets a sign-in card, not a blank page', (
      tester,
    ) async {
      final session = AppSession();
      await tester.pumpWidget(
        SessionScope(
          session: session,
          child: const MaterialApp(home: AdminShell()),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Trang quản trị'), findsOneWidget);
      expect(
        find.text('Chỉ dành cho tài khoản có vai trò quản trị.'),
        findsOneWidget,
      );
    });
  });

  group('adding a dish to the catalogue', () {
    /// §7.11.9. The screen offers no DELETE beside it, and that is the
    /// point worth pinning: seven tables point at `foods` with
    /// `ON DELETE CASCADE`, so removing a dish would erase it from the
    /// eating history of everyone who ever ate it.
    testWidgets('the catalogue screen offers Thêm món, and no delete', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();

      expect(find.text('Thêm món'), findsOneWidget);
      for (final word in const ['Xóa', 'Xoá', 'Gỡ món']) {
        expect(
          find.text(word),
          findsNothing,
          reason: 'màn danh mục không được có nút xóa món: $word',
        );
      }
    });

    testWidgets('a new dish is sent with owner left to the server', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 4000);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onPostFood: (b) => sent = b);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Thêm món'));
      await tester.pumpAndSettle();

      expect(
        find.text('Thêm món vào danh mục chung'),
        findsOneWidget,
        reason: 'form phải nói rõ đây là món CHUNG, không phải món riêng',
      );

      // Tên, rồi nhóm món lấy từ §7.3.3.
      await tester.enterText(
        find.widgetWithText(TextField, 'Tên món'),
        'Canh rong biển',
      );
      await tester.tap(find.text('Nhóm món'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Món nước').last);
      await tester.pumpAndSettle();

      // Năng lượng là ô bắt buộc duy nhất; nó là ô đầu của `_editable`.
      final energy = find.widgetWithText(TextField, 'Năng lượng');
      await tester.ensureVisible(energy);
      await tester.enterText(energy, '90');

      // Hai nút cùng chữ: một mở hộp thoại, một nằm trong hộp thoại.
      // Chỉ đích danh cái trong hộp thoại, không dùng `.last` — thứ tự
      // trong cây widget không phải điều đáng dựa vào.
      final save = find.descendant(
        of: find.byType(Dialog),
        matching: find.widgetWithText(FilledButton, 'Thêm món'),
      );
      await tester.ensureVisible(save);
      await tester.pumpAndSettle();
      await tester.tap(save);
      await tester.pumpAndSettle();

      final body = sent;
      expect(body, isNotNull, reason: 'không gửi gì cả');
      expect(body!['name'], 'Canh rong biển');
      expect(body['categoryId'], 'c1');
      expect(body['dishRole'], 'main');

      // `owner_id` KHÔNG nằm trong thân: máy chủ đặt nó bằng NULL. Nếu
      // giao diện gửi lên thì nó đã tự quyết một thứ không phải việc của
      // nó, và món có thể thành món riêng của ai đó.
      expect(body.containsKey('ownerId'), isFalse);

      final nutrition = body['nutrition'] as Map<String, dynamic>;
      expect(nutrition['calories'], 90);
      // Ô để trống đi lên là `null`, không phải 0 — một số 0 gõ cho đủ sẽ
      // được bộ lọc an toàn tin là số thật.
      expect(nutrition.containsKey('purineMg'), isTrue);
      expect(nutrition['purineMg'], isNull);
    });
  });

  group('where the training data came from', () {
    /// Fifty of the accounts are not people: `ObesityDataSet` bodies with
    /// tastes from `gen_taste_vectors.py`, per `ML_PIPELINE.md` §11.4.
    /// That is a documented method, and documented methods survive being
    /// looked at — so the screen says it rather than reporting a total
    /// that reads as fifty-one people.
    testWidgets('the figures screen says how many accounts are simulated', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminStatsView()));
      await tester.pumpAndSettle();

      // §7.11.5 reports 128 in the fixture; 50 of them are simulated.
      expect(find.text('50'), findsWidgets);
      expect(find.text('mô phỏng'), findsOneWidget);
      expect(find.text('người thật'), findsOneWidget);

      // And it NAMES the source. "50 mô phỏng" without saying where they
      // came from only moves the question along.
      expect(
        find.textContaining('ObesityDataSet'),
        findsOneWidget,
        reason: 'không nói dữ liệu mô phỏng lấy từ đâu',
      );
      expect(find.textContaining('ML_PIPELINE'), findsOneWidget);
    });
  });

  group('the catalogue screen', () {
    /// It opens on the dishes with a gap, and says what the gap costs.
    /// A dish with no purine figure is not a dish that passes the gout
    /// threshold — it is one nothing can be said about.
    testWidgets('opens on the dishes the safety filter has to skip', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();

      expect(
        find.textContaining('611 món trong danh mục thiếu số liệu'),
        findsOneWidget,
      );
      expect(find.text('Cháo trai'), findsOneWidget);
      // Each missing column is named, not just counted.
      expect(find.text('THIẾU'), findsOneWidget);
      expect(find.text('purin'), findsOneWidget);
      expect(find.text('đường'), findsOneWidget);
    });

    /// §7.11.2 answers `featureVectorStale` and the screen must SAY so.
    /// Seven of the twenty dimensions come off these columns, so an edit
    /// that is saved and forgotten leaves the model scoring the dish by
    /// numbers it no longer has — with no error anywhere.
    testWidgets('saving an edit reports that the feature vector is stale', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();

      await tester.ensureVisible(find.text('Sửa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Sửa'));
      await tester.pumpAndSettle();

      // The field for the gap says what the gap means, there in the form.
      expect(
        find.textContaining('Đang trống — bộ lọc an toàn bỏ qua món này'),
        findsWidgets,
      );

      await tester.enterText(
        find.widgetWithText(TextField, 'Năng lượng'),
        '210',
      );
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

    /// The form must READ the dish before it will let anyone type.
    ///
    /// §7.11.1's elements are §7.5.1's list shape: energy and serving size,
    /// nothing else. Opening a replace-the-whole-dish form on that is how
    /// `proteinG` becomes 0 and an allergen tag disappears.
    testWidgets('the form shows the figures the dish already has', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Sửa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Sửa'));
      await tester.pumpAndSettle();

      // Filled from §7.5.2, not from the row that was clicked.
      for (final figure in const ['11.4', '30.2', '4.1', '480']) {
        expect(
          find.text(figure),
          findsOneWidget,
          reason: 'không điền sẵn $figure từ §7.5.2',
        );
      }
      // And the two genuinely empty columns stay empty: that is the gap
      // the screen exists to close, not a figure to invent.
      expect(find.textContaining('Đang trống'), findsWidgets);

      // The photo is filled in too, from §7.5.2. Blank here would read as
      // "this dish has no picture", and saving would then remove the one
      // it has.
      expect(
        find.text('https://res.cloudinary.com/demo/image/upload/chao-trai.jpg'),
        findsOneWidget,
      );
    });

    testWidgets('the gaps are named in Vietnamese', (tester) async {
      tester.view.physicalSize = const Size(2800, 1800);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();

      for (final name in const ['purin', 'đường', 'canxi']) {
        expect(find.text(name), findsOneWidget);
      }
      // The rest are counted, and named on hover.
      expect(find.text('+2'), findsOneWidget);
      expect(find.byTooltip('sắt, kẽm'), findsOneWidget);
    });

    testWidgets('a figure cleared in the form keeps its old value', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 4000);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onPutFood: (body) => sent = body);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Sửa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Sửa'));
      await tester.pumpAndSettle();

      await tester.enterText(find.widgetWithText(TextField, 'Đạm'), '');
      await tester.tap(find.text('Lưu'));
      await tester.pumpAndSettle();

      expect((sent!['nutrition'] as Map)['proteinG'], 11.4);
    });

    testWidgets('an allergen tag can be added to a dish', (tester) async {
      tester.view.physicalSize = const Size(2400, 4000);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onPutFood: (body) => sent = body);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Sửa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Sửa'));
      await tester.pumpAndSettle();

      final chip = find.widgetWithText(FilterChip, 'Có hải sản');
      await tester.ensureVisible(chip);
      await tester.pumpAndSettle();
      await tester.tap(chip);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Lưu'));
      await tester.pumpAndSettle();

      expect(sent!['tagIds'], unorderedEquals([7, 1]));
    });

    /// The save must carry the whole dish, because §7.11.2 replaces it.
    ///
    /// This is the check that was missing when the console shipped a save
    /// button that answered 400 every time: the mock took any body at all.
    testWidgets('name, group, role, serving and heat can be corrected', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 3600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onPutFood: (body) => sent = body);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Sửa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Sửa'));
      await tester.pumpAndSettle();

      final form = find.byType(Dialog);
      Finder field(String label) => find.descendant(
        of: form,
        matching: find.widgetWithText(TextField, label),
      );
      Future<void> pick(String from, String to) async {
        await tester.tap(
          find.descendant(of: form, matching: find.text(from)).last,
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text(to).last);
        await tester.pumpAndSettle();
      }

      await tester.enterText(field('Khối lượng một suất'), '0');
      await tester.tap(find.text('Lưu'));
      await tester.pumpAndSettle();
      expect(sent, isNull);
      expect(find.textContaining('từ 1 đến 5000 g'), findsOneWidget);

      await tester.enterText(field('Tên món'), 'Cháo trai Hà Nội');
      await tester.enterText(field('Khối lượng một suất'), '350');
      await pick('Món nước', 'Cơm');
      await pick('Món chính', 'Món canh');
      await pick('1 — nhẹ', '2 — vừa');
      await tester.tap(find.text('Lưu'));
      await tester.pumpAndSettle();

      expect(sent!['name'], 'Cháo trai Hà Nội');
      expect(sent!['categoryId'], 'c2');
      expect(sent!['dishRole'], 'soup');
      expect(sent!['servingSizeG'], 350);
      expect(sent!['spiceLevel'], 2);
      expect(sent!['tagIds'], [7]);
    });

    testWidgets('saving sends every field, tags included', (tester) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onPutFood: (body) => sent = body);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminFoodsView()));
      await tester.pumpAndSettle();
      await tester.ensureVisible(find.text('Sửa'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Sửa'));
      await tester.pumpAndSettle();

      // Fill in one of the two gaps and save.
      // Tìm theo NHÃN, không theo chỉ số: thêm một ô vào form là mọi
      // chỉ số lệch đi, và phép kiểm hỏng vì lý do không liên quan.
      final sugar = find.widgetWithText(TextField, 'Đường');
      await tester.ensureVisible(sugar);
      await tester.enterText(sugar, '2.5');
      await tester.ensureVisible(find.text('Lưu'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Lưu'));
      await tester.pumpAndSettle();

      final body = sent;
      expect(body, isNotNull, reason: 'không gửi gì cả');
      expect(body!['name'], 'Cháo trai');
      expect(body['categoryId'], 'c1');
      expect(body['dishRole'], 'main');
      expect(body['servingSizeG'], 400);
      expect(body['spiceLevel'], 1);

      // The photo goes back with everything else. §7.11.2 replaces the
      // dish, so a key left out is a photo deleted — and losing a dish's
      // picture because somebody corrected its sodium would be silent.
      expect(
        body['imageUrl'],
        'https://res.cloudinary.com/demo/image/upload/chao-trai.jpg',
        reason: 'sửa một con số không được làm mất ảnh của món',
      );

      // The one that matters most: the dish keeps its allergen tag. A body
      // without `tagIds` clears the tag table for this dish, and nothing
      // anywhere reports it.
      expect(
        body['tagIds'],
        [7],
        reason: 'nhãn dị nguyên bị bỏ khỏi thân — lưu là xóa mất nó',
      );

      final nutrition = body['nutrition'] as Map<String, dynamic>;
      expect(nutrition['calories'], 207);
      // Untouched figures go back as they were, not as 0.
      expect(nutrition['proteinG'], 11.4);
      expect(nutrition['carbsG'], 30.2);
      expect(nutrition['sodiumMg'], 480);
      // The gap just filled in.
      expect(nutrition['sugarG'], 2.5);
      // The gap still open goes back as null, not 0: a 0 typed for "I do
      // not know" is believed by the safety filter.
      expect(nutrition.containsKey('purineMg'), isTrue);
      expect(nutrition['purineMg'], isNull);
    });

  group('the accounts screen', () {
    /// §7.11.3 sends no body measurement, no condition, no diary line, and
    /// the screen could not show them if it wanted to. What it does have to
    /// keep apart is "never measured" from "measured and carrying nothing".
    testWidgets('tells an unmeasured account from a cold one', (tester) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminUsersView()));
      await tester.pumpAndSettle();

      // A column each, so the eye can run down one of them.
      expect(find.text('Chưa có hồ sơ sở thích'), findsOneWidget);
      expect(find.text('Chuyển tiếp'), findsOneWidget);
      expect(find.text('37'), findsOneWidget);
      // The account that has never been measured has no signal count at
      // all — a dash, not a 0, which would read as "measured, found none".
      expect(find.text('—'), findsWidgets);
      expect(find.text('Quản trị viên'), findsOneWidget);
    });

    /// Locking asks for a reason because §7.11.4 requires one, and it is
    /// the only record of why — no column holds it.
    testWidgets('locking asks why, and says it is not a deletion', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminUsersView()));
      await tester.pumpAndSettle();

      // The action is the last column of a table that scrolls sideways
      // when the columns do not fit: bring it into view before tapping,
      // or the tap lands on whatever is at that point.
      await tester.ensureVisible(find.text('Khóa').first);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Khóa').first);
      await tester.pumpAndSettle();

      expect(find.text('Khóa tài khoản'), findsOneWidget);
      expect(
        find.textContaining('đây là khóa, không phải xóa'),
        findsOneWidget,
      );
      expect(find.text('Ghi vào nhật ký hệ thống'), findsOneWidget);
    });
  });

  group('the rules screen', () {
    /// A tag rule states what the condition MEANS and `chk_rule_evidence`
    /// ties it to `definitional`; there is no threshold on it to move. Only
    /// the nutrient limit opens.
    testWidgets('only a nutrient limit is editable', (tester) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminRulesView()));
      await tester.pumpAndSettle();

      expect(find.textContaining('Natri (mg) ≤ 2000, cả ngày'), findsOneWidget);
      expect(find.textContaining('Loại nhãn "Nhiều muối"'), findsOneWidget);
      expect(find.text('6 người khai'), findsOneWidget);
      // One chevron, on the editable rule only.
      expect(find.byIcon(Icons.chevron_right_rounded), findsOneWidget);
    });

    /// The screen exists for this answer. A threshold that empties a
    /// required dish role is measured, refused and NOT stored — and the
    /// refusal is shown in the server's own words rather than paraphrased.
    testWidgets('a rule that empties a dish role is refused, not saved', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminRulesView()));
      await tester.pumpAndSettle();

      await tester.tap(find.textContaining('Natri (mg) ≤ 2000'));
      await tester.pumpAndSettle();

      // The sheet says what the trial is for before anything is typed.
      expect(
        find.textContaining('thử trên toàn bộ danh mục TRƯỚC khi lưu'),
        findsOneWidget,
      );

      await tester.enterText(find.byType(TextField).last, '1');
      await tester.ensureVisible(find.text('Thử rồi lưu'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Thử rồi lưu'));
      await tester.pumpAndSettle();

      expect(find.text('Chưa lưu'), findsOneWidget);
      expect(find.textContaining('làm cạn vai trò món main'), findsOneWidget);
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

      await tester.pumpWidget(_app(session, const AdminStatsView()));
      await tester.pumpAndSettle();

      expect(find.text('50'), findsWidgets);
      expect(find.text('771'), findsWidgets);
      expect(find.text('Theo nhóm món'), findsOneWidget);
      expect(find.text('Cơm'), findsOneWidget);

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
      expect(find.textContaining('Chưa tính từ tín hiệu thật'), findsOneWidget);
    });

    /// The seven keys are the ENUM's own. An earlier draft of the
    /// specification used names that are not in it, and a screen reading
    /// those would show every cell as 0 with nothing to report the mistake.
    testWidgets('every signal source in the ENUM has a label', (tester) async {
      tester.view.physicalSize = const Size(1080, 6000);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

      await tester.pumpWidget(_app(session, const AdminStatsView()));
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

  /// The administration console never uses the recommender — and before
  /// this, a sleeping ML service kept an administrator out of it entirely.
  ///
  /// Signing in reads the bookmark lists (§7.5.1), that endpoint asks the
  /// ML service for a safety verdict on every dish even when nothing is
  /// filtered by it, and the `503` came back out of `logIn` onto the
  /// sign-in card with no way past. The one moment somebody needs to get
  /// in and read the figures is the moment the ML service is down.
  testWidgets('a dead ML service does not keep an administrator out', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(2400, 1600);
    tester.view.devicePixelRatio = 2;
    addTearDown(tester.view.reset);

    final session = _signedIn('admin', foodsDown: true);
    await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

    expect(session.isSignedIn, isTrue);
    expect(session.isAdmin, isTrue);
    // The lists are not empty — they are unknown, and the session says so.
    expect(session.marksUnknown, isTrue);

    await tester.pumpWidget(_app(session, const AdminShell()));
    await tester.pumpAndSettle();

    expect(find.text('Số liệu'), findsWidgets);
    expect(find.textContaining('không khả dụng'), findsNothing);
  });

  /// And when it is up, nothing is marked unknown.
  testWidgets('a healthy ML service leaves the bookmark lists known', (
    tester,
  ) async {
    final session = _signedIn('admin');
    await session.logIn(email: 'a@b.vn', password: 'MatKhau123');

    expect(session.marksUnknown, isFalse);
  });

  /// §7.11.10 and §7.11.11. Both endpoints existed on the backend with
  /// nothing in the console able to call them — the only way to retrain was
  /// `curl` with an admin token.
  group('the models screen', () {
    Future<void> open(WidgetTester tester, AppSession session) async {
      // Tall, and at 1:1 so it stays tall in logical pixels: both cards
      // have to be built for the second to be reachable at all.
      tester.view.physicalSize = const Size(1500, 2400);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.reset);
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminModelsView()));
      await tester.pumpAndSettle();
    }

    testWidgets('the rail reaches it', (tester) async {
      tester.view.physicalSize = const Size(2400, 1600);
      tester.view.devicePixelRatio = 2;
      addTearDown(tester.view.reset);

      final session = _signedIn('admin');
      await session.logIn(email: 'a@b.vn', password: 'MatKhau123');
      await tester.pumpWidget(_app(session, const AdminShell()));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Mô hình').first);
      await tester.pumpAndSettle();

      expect(find.byType(AdminModelsView), findsOneWidget);
    });

    /// The build answers with the version it chose, and that version is
    /// what the next step has to be given. Copying it by hand is how the
    /// wrong dataset gets trained.
    testWidgets('building fills in the version the next step needs', (
      tester,
    ) async {
      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onBuildDataset: (b) => sent = b);
      await open(tester, session);

      await tester.tap(find.text('Dựng lại tập huấn luyện'));
      await tester.pumpAndSettle();

      expect(sent!['negativePool'], 'catalogue');
      expect(sent!['folds'], 5);
      // Left blank, so it is NOT sent: the ML service names it, which is
      // the documented way to run this.
      expect(sent!.containsKey('version'), isFalse);
      expect(find.textContaining('dataset-20270101-091500'), findsOneWidget);
      expect(find.text('dataset_version: ds-2701010915'), findsOneWidget);

      // Step 2 is now filled in from the answer.
      final box = tester.widget<TextField>(
        find.widgetWithText(TextField, 'Phiên bản tập huấn luyện'),
      );
      expect(box.controller!.text, 'ds-2701010915');
    });

    /// `datasetVersion` has no default on purpose, so the button cannot be
    /// pressed without one.
    testWidgets('training is refused until a dataset version is known', (
      tester,
    ) async {
      final session = _signedIn('admin');
      await open(tester, session);

      final before = tester.widget<FilledButton>(
        find.widgetWithText(FilledButton, 'Huấn luyện mô hình'),
      );
      expect(before.onPressed, isNull);

      await tester.tap(find.text('Dựng lại tập huấn luyện'));
      await tester.pumpAndSettle();

      final after = tester.widget<FilledButton>(
        find.widgetWithText(FilledButton, 'Huấn luyện mô hình'),
      );
      expect(after.onPressed, isNotNull);
    });

    testWidgets('training sends the version, algorithm and activate flag', (
      tester,
    ) async {
      Map<String, dynamic>? sent;
      final session = _signedIn('admin', onTrain: (b) => sent = b);
      await open(tester, session);

      await tester.tap(find.text('Dựng lại tập huấn luyện'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Random forest'));
      await tester.pumpAndSettle();
      await tester.tap(find.byType(Switch));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Huấn luyện mô hình'));
      await tester.pumpAndSettle();

      expect(sent!['datasetVersion'], 'ds-2701010915');
      expect(sent!['algorithm'], 'random_forest');
      expect(sent!['activate'], isTrue);
      expect(find.textContaining('train-20270101-092000'), findsOneWidget);
    });

    /// The two jobs share one lock, so a 409 is not a generic failure — it
    /// is the only way this screen can learn that work is still running.
    testWidgets('a busy ML service is explained, not dumped', (tester) async {
      final session = _signedIn('admin', mlBusy: true);
      await open(tester, session);

      await tester.tap(find.text('Dựng lại tập huấn luyện'));
      await tester.pumpAndSettle();

      expect(find.textContaining('Đợi nó xong rồi thử lại'), findsOneWidget);
    });

    /// There is no endpoint to ask how a job is getting on, so the screen
    /// must not imply it is watching one.
    testWidgets('it says the finish is not visible from here', (tester) async {
      final session = _signedIn('admin');
      await open(tester, session);

      expect(
        find.textContaining('không hiện tiến độ được'),
        findsOneWidget,
      );
      await tester.tap(find.text('Dựng lại tập huấn luyện'));
      await tester.pumpAndSettle();
      expect(find.byType(CircularProgressIndicator), findsNothing);
    });
  });

}
