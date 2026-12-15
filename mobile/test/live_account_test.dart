// LIVE: the rest of the app's API layer against a real backend — §7.1.3 the
// token refresh, §7.1.5 to §7.1.7 the three password flows, §7.2.4 the
// declared conditions, §7.5.3 an own dish, §7.9.1 progress and §7.10.1 a
// weighing. Nothing here runs by default.
//
//   python tools/run/run_ml_service.py --port 8077            # window 1
//   ML_SERVICE_URL=http://127.0.0.1:8077 \
//     python tools/run/run_backend.py --urls http://127.0.0.1:5107   # window 2
//   cd mobile && API_BASE_URL=http://127.0.0.1:5107/api/v1 \
//     flutter test test/live_account_test.dart
//
// Without `API_BASE_URL` every test is skipped. See `live_plan_test.dart`
// for why these live beside the widget tests rather than in
// `tool/smoke_api.dart`.
//
// ## The reset code comes out of a file
//
// With no SMTP host configured the backend writes each mail as a text file
// into `.mail-outbox/`, and the code sits on a line that starts with a
// constant `ResetMail.TokenLabel` — a constant precisely so that rewording
// the mail cannot silently break the suites that read it.
// `tools/smoke/smoke_backend.py` reads it the same way.
//
// The mail is written by a background queue, so the `202` comes back before
// the file exists. That is the point of the queue, and it is why reading the
// code polls rather than reads once.

import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/api/auth_api.dart';
import 'package:nutrition_app/data/api/failure.dart';
import 'package:nutrition_app/data/api/food_api.dart';
import 'package:nutrition_app/data/api/profile_api.dart';
import 'package:nutrition_app/data/api/progress_api.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/data/models/own_dish.dart';

final String? _base = Platform.environment['API_BASE_URL'];

/// Where the backend writes reset mails. `MAIL_OUTBOX_DIR` wins, as it does
/// for the backend itself; otherwise the repository root's `.mail-outbox`,
/// which is two levels up from `mobile/test`.
Directory _outbox() {
  final configured = Platform.environment['MAIL_OUTBOX_DIR'];
  if (configured != null && configured.isNotEmpty) {
    return Directory(configured);
  }
  return Directory('${Directory.current.parent.path}/.mail-outbox');
}

/// The reset codes mailed to [address], oldest first.
Future<List<String>> _codesFor(String address, {int atLeast = 1}) async {
  const label = 'Mã đặt lại: ';
  final deadline = DateTime.now().add(const Duration(seconds: 8));
  while (true) {
    final codes = <String>[];
    final folder = _outbox();
    if (folder.existsSync()) {
      final files = folder
          .listSync()
          .whereType<File>()
          .where((f) => f.path.endsWith('.txt'))
          .toList()
        ..sort((a, b) => a.path.compareTo(b.path));
      for (final file in files) {
        final text = file.readAsStringSync();
        if (!text.startsWith('To: $address\n') &&
            !text.startsWith('﻿To: $address\n')) {
          continue;
        }
        for (final line in text.split('\n')) {
          if (line.startsWith(label)) {
            codes.add(line.substring(label.length).trim());
          }
        }
      }
    }
    if (codes.length >= atLeast || DateTime.now().isAfter(deadline)) {
      return codes;
    }
    await Future<void>.delayed(const Duration(milliseconds: 100));
  }
}

void main() {
  if (_base == null || _base!.isEmpty) {
    test('live account checks', () {}, skip: 'set API_BASE_URL to run these');
    return;
  }

  late ApiClient client;
  late AuthApi auth;
  late ProfileApi profiles;
  late ProgressApi progress;
  late FoodApi foods;
  late String email;
  late DateTime today;

  setUpAll(() async {
    client = ApiClient(baseUrl: _base!);
    auth = AuthApi(client);
    profiles = ProfileApi(client);
    progress = ProgressApi(client);
    foods = FoodApi(client);
    today = DateTime.now();

    final suffix = DateTime.now().microsecondsSinceEpoch.toRadixString(16);
    email = 'live-$suffix@example.test';
    await auth.register(
      email: email,
      password: 'MatKhau123',
      displayName: 'Kiem thu',
    );
    await profiles.save(
      HealthProfile()
        ..gender = Gender.male
        ..birthday = DateTime(2000, 1, 15)
        ..heightCm = 175
        ..weightKg = 72
        ..activity = ActivityLevel.moderate
        ..goal = HealthGoal.loseWeight,
    );
  });

  tearDownAll(() => client.close());

  test('§7.1.3 — the refresh endpoint rotates both tokens', () async {
    // Its own client, so nothing here can leave the shared one holding
    // tokens the rest of the file would then fail on.
    final own = ApiClient(baseUrl: _base!);
    addTearDown(own.close);
    final ownAuth = AuthApi(own);

    final session = await ownAuth.logIn(email: email, password: 'MatKhau123');

    // Unauthenticated on purpose: the access token being replaced is the
    // expired one, and sending it would ask the server to validate the very
    // thing that just failed.
    final refreshed = await own.post(
      '/auth/refresh',
      authenticated: false,
      body: {'refreshToken': session.refreshToken},
    );
    final access = refreshed['accessToken'] as String;
    final rotated = refreshed['refreshToken'] as String;
    expect(access, isNotEmpty);
    expect(
      rotated,
      isNot(session.refreshToken),
      reason: 'the refresh token was not rotated, so a stolen one stays '
          'valid for its full thirty days',
    );
    expect((refreshed['expiresIn'] as num).toInt(), greaterThan(0));

    own.setTokens(accessToken: access, refreshToken: rotated);
    expect((await ownAuth.me()).email, email);

    // §7.1.3 treats a reused refresh token as theft.
    await expectLater(
      own.post(
        '/auth/refresh',
        authenticated: false,
        body: {'refreshToken': session.refreshToken},
      ),
      throwsA(isA<ApiFailure>()),
      reason: 'the old refresh token still works after rotation',
    );
  });

  test('§2.4 — a garbage access token is NOT retried', () async {
    // `ApiClient` refreshes on `TOKEN_EXPIRED` and on nothing else, which
    // is the right line: a token that is malformed or revoked should not be
    // replayed, only an expired one should. Pinned because the opposite
    // reading is tempting — "401 means refresh" would turn a revoked
    // session into a retry loop against the server.
    final own = ApiClient(baseUrl: _base!);
    addTearDown(own.close);
    final session = await AuthApi(own)
        .logIn(email: email, password: 'MatKhau123');
    own.setTokens(
      accessToken: 'khong-phai-token',
      refreshToken: session.refreshToken,
    );

    await expectLater(
      AuthApi(own).me(),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.tokenInvalid)),
    );
  });

  test('§7.2.4 — the conditions this account declared', () async {
    final catalogue = await profiles.conditionCatalogue();
    final allergy = catalogue.firstWhere((c) => c.code == 'allergy_soy');

    final saved = await profiles.saveConditions([
      DeclaredCondition(
        conditionId: allergy.id,
        nameVi: allergy.nameVi,
        conditionType: allergy.conditionType,
        severity: 'severe',
      ),
    ]);
    expect(saved.single.conditionId, allergy.id);

    final read = await profiles.conditions();
    expect(read.single.conditionId, allergy.id);
    // The stable key, which is what the app's own curated question list is
    // keyed by — `conditions.id` is AUTO_INCREMENT.
    expect(read.single.code, 'allergy_soy');
    expect(read.single.severity, 'severe');
    expect(read.single.nameVi, isNotEmpty);
    expect(read.single.conditionType, isNotEmpty);

    // §7.2.5 replaces the whole set, so an empty list clears it.
    final cleared = await profiles.saveConditions(const []);
    expect(cleared, isEmpty);
    expect(await profiles.conditions(), isEmpty);
  });

  test('§7.5.3 — an own dish, and the same name twice', () async {
    final categories = await foods.categories();
    final draft = OwnDishDraft(
      name: 'Canh rau ngot nha lam ${today.microsecondsSinceEpoch}',
      categoryId: categories.first.id,
      dishRole: 'soup',
      servingSizeG: 250,
      kcal: 90,
      proteinG: 4,
      carbsG: 8,
      fatG: 4,
    );

    final made = await foods.create(draft);
    expect(made.name, draft.name);
    expect(made.nutrition.servingSizeG, 250);
    expect(made.nutrition.caloriesKcal, 90);

    // It is in the catalogue for this user, and `mark` works on it like any
    // other dish — the thing that proves it really is a `foods` row.
    final detail = await foods.detail(made.id);
    expect(detail.id, made.id);

    await expectLater(
      foods.create(draft),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.foodAlreadyExists)),
      reason: 'the same person could add the same dish name twice',
    );
  });

  test('§7.10.1 — a weighing, and a second one on the same day', () async {
    final first = await progress.logWeight(71.5, on: today, note: 'Sang');
    expect(first.weightKg, 71.5);
    expect(first.bmi, greaterThan(0));
    expect(first.note, 'Sang');
    // The profile's weight follows the newest weighing: every limit is
    // computed from the weight the user has now.
    expect(first.profileUpdated, isTrue);

    final second = await progress.logWeight(71.2, on: today);
    expect(
      second.weightKg,
      71.2,
      reason: 'a second weighing on one day must replace the first, not add '
          'a second row — `body_logs` is one row per (user, day)',
    );

    final profile = await profiles.read();
    expect(profile.weightKg, 71.2);

    for (final impossible in [19.0, 301.0]) {
      await expectLater(
        progress.logWeight(impossible, on: today),
        throwsA(isA<ApiFailure>()
            .having((f) => f.code, 'code', ApiFailure.validationFailed)),
        reason: '$impossible kg was accepted',
      );
    }
  });

  test('§7.9.1 — progress over a range, by day and by week', () async {
    final from = today.subtract(const Duration(days: 6));

    final byDay = await progress.progress(from: from, to: today);
    expect(byDay.summary.daysInRange, 7);
    // Nothing was logged by this account, so the means have to be absent
    // rather than 0 — a 0 would read as "ate nothing all week".
    expect(byDay.summary.daysLogged, 0);
    expect(byDay.summary.avgConsumedKcal, isNull);
    // The weighing above is in the range, so the trend is not empty.
    expect(byDay.weightTrend, isNotEmpty);
    expect(byDay.weightTrend.last.weightKg, 71.2);

    final byWeek = await progress.progress(
      from: today.subtract(const Duration(days: 29)),
      to: today,
      byWeek: true,
    );
    expect(byWeek.summary.daysInRange, 30);
    expect(
      byWeek.series.length,
      lessThanOrEqualTo(6),
      reason: 'thirty days grouped by week cannot be more than six points',
    );

    await expectLater(
      progress.progress(from: today, to: from),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.validationFailed)),
      reason: 'a range that ends before it starts was accepted',
    );
  });

  test('§7.1.7 — changing the password ends every session', () async {
    await auth.logIn(email: email, password: 'MatKhau123');

    await expectLater(
      auth.changePassword(
        currentPassword: 'SaiMatKhau9',
        newPassword: 'MatKhauMoi456',
      ),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.invalidCredentials)),
      reason: 'the wrong current password was accepted',
    );

    await auth.logIn(email: email, password: 'MatKhau123');
    await auth.changePassword(
      currentPassword: 'MatKhau123',
      newPassword: 'MatKhauMoi456',
    );

    // The tokens were dropped on this side, and the server revoked every
    // refresh token, so there is nothing to replay with.
    await expectLater(auth.me(), throwsA(isA<ApiFailure>()));

    await expectLater(
      auth.logIn(email: email, password: 'MatKhau123'),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.invalidCredentials)),
      reason: 'the old password still works',
    );
    final back = await auth.logIn(email: email, password: 'MatKhauMoi456');
    expect(back.account.email, email);
  });

  test('§7.1.5 · §7.1.6 — a code is mailed, used once, and then dead',
      () async {
    // Always `202`, registered or not: the answer must not tell anyone
    // which addresses have accounts.
    await auth.forgotPassword('khong-ton-tai@example.test');
    expect(
      await _codesFor('khong-ton-tai@example.test', atLeast: 1),
      isEmpty,
      reason: 'a mail went to an address with no account',
    );

    await auth.forgotPassword(email);
    final codes = await _codesFor(email);
    expect(
      codes,
      isNotEmpty,
      reason: 'no reset mail reached ${_outbox().path} — is MAIL_OUTBOX_DIR '
          'pointing somewhere else?',
    );
    final code = codes.last;

    await expectLater(
      auth.resetPassword(token: 'khong-dung', newPassword: 'MatKhauBa789'),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.resetTokenInvalid)),
    );

    await auth.resetPassword(token: code, newPassword: 'MatKhauBa789');
    final after = await auth.logIn(email: email, password: 'MatKhauBa789');
    expect(after.account.email, email);

    // Used once and only once: a code left usable is a password reset
    // anybody with the mail can repeat later.
    await expectLater(
      auth.resetPassword(token: code, newPassword: 'MatKhauBon000'),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.resetTokenInvalid)),
    );
  });
}
