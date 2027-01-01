import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/core/theme/app_theme.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/api/assistant_api.dart';
import 'package:nutrition_app/data/models/assistant_destination.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/data/voice_recorder.dart';
import 'package:nutrition_app/features/assistant/assistant_sheet.dart';
import 'package:nutrition_app/features/assistant/voice_button.dart';

/// A microphone that does what it is told.
class _FakeRecorder extends VoiceRecorder {
  bool granted = true;
  bool asked = false;
  int started = 0, stopped = 0, cancelled = 0;

  /// Set to hold [start] open, as a slow phone does.
  Completer<void>? opening;

  @override
  Future<bool> allowed({required bool ask}) async {
    if (ask) return asked = granted = true;
    return granted;
  }

  @override
  Future<void> start() async {
    started++;
    await opening?.future;
  }

  @override
  Future<Uint8List> stop() async {
    stopped++;
    return VoiceRecorder.wavOf(Uint8List(320));
  }

  @override
  Future<void> cancel() async => cancelled++;

  @override
  void dispose() {}
}

http.Response _json(Object body, [int status = 200]) => http.Response.bytes(
  utf8.encode(jsonEncode(body)),
  status,
  headers: {'content-type': 'application/json; charset=utf-8'},
);

const _rated = {
  'status': 'completed',
  'message': 'Đã đánh giá Phở bò 4/5 sao.',
  'transcript': 'Chấm phở bò bốn sao',
  'rating': {'id': 'r'},
};

const _asks = {
  'status': 'confirmation_required',
  'message': 'Bạn đã ăn món này chưa?',
  'transcript': 'Chấm cháo gà năm sao',
  'confirmation': {'token': 'signed', 'date': '2026-12-23', 'rating': 5},
};

/// A stored rating that says which dish it was and which day it was eaten
/// — the pair mục E.2 needs to point at the right line of the diary.
const _ratedPho = {
  'status': 'completed',
  'message': 'Đã đánh giá Phở bò 4/5 sao.',
  'intent': 'rate_food',
  'rating': {
    'id': 'r',
    'foodId': 'f-pho',
    'rating': 4,
    'date': '2026-12-23',
  },
};

/// The same, with no day: what a **replayed** answer looks like. The server
/// reads that one off the stored rating row, which knows the dish and not
/// the sitting.
const _ratedPhoNoDay = {
  'status': 'completed',
  'message': 'Đã đánh giá Phở bò 4/5 sao.',
  'intent': 'rate_food',
  'rating': {'id': 'r', 'foodId': 'f-pho', 'rating': 4},
};

/// A dish that was **already in the diary**, so it is rated in one step with
/// no confirmation anywhere. The commonest sentence there is, and the one
/// mục E.2 used to miss entirely.
const _ratedInDiary = {
  'status': 'completed',
  'message': 'Đã đánh giá Cơm tấm sườn 5/5 sao.',
  'transcript': 'Tối kia ăn cơm tấm ngon, năm sao',
  'intent': 'rate_food',
  'rating': {
    'id': 'r2',
    'foodId': 'f-com-tam',
    'rating': 5,
    'date': '2026-12-21',
  },
};

/// One dish marked eaten, finished. Points at that line in the plan.
const _markedOne = {
  'status': 'completed',
  'message': 'Đã đánh dấu đã ăn 1 món: Phở bò.',
  'transcript': 'Sáng nay ăn xong rồi',
  'intent': 'mark_meal_eaten',
  'marked': {
    'date': '2026-12-31',
    'unmarked': false,
    'mealTypes': ['breakfast'],
    'foodIds': ['f-pho'],
    'foodNames': ['Phở bò'],
  },
};

/// Reading back several days at once. Points nowhere: the diary opens one
/// day and this answer is about a range.
const _recent = {
  'status': 'completed',
  'message': 'Hôm qua bạn ăn phở bò.',
  'transcript': 'Mấy hôm nay tôi ăn gì',
  'intent': 'get_recent_meals',
  'recentMeals': {'entries': []},
};

const _plan = {
  'status': 'completed',
  'message': 'Thực đơn hôm nay có phở bò, cơm tấm.',
  'transcript': 'Hôm nay ăn gì',
  'intent': 'get_recommendations',
  'recommendations': {'planId': 'p', 'date': '2026-12-28', 'meals': []},
};

/// The assistant asking a question back, with what it is asking about.
const _clarifies = {
  'status': 'clarification_required',
  'message': 'Bạn muốn đánh giá món nào: Phở bò, Cơm tấm?',
  'transcript': 'Đánh giá món ăn',
  'contextToken': 'ctx-1',
};

void main() {
  late List<http.Request> sent;
  late _FakeRecorder mic;

  setUp(() {
    sent = [];
    mic = _FakeRecorder();
  });

  /// The assistant's requests only; the diary is read back after a write.
  List<http.Request> commands() =>
      [for (final r in sent) if (r.url.path.contains('/ai/')) r];

  Future<void> pump(
    WidgetTester tester,
    http.Response Function(http.Request) answer,
  ) async {
    final session = AppSession(
      api: ApiClient(
        baseUrl: 'http://localhost/api/v1',
        httpClient: MockClient((r) async {
          sent.add(r);
          return r.url.path.contains('/ai/') ? answer(r) : _json({}, 404);
        }),
      ),
    );
    addTearDown(session.dispose);
    await tester.pumpWidget(
      SessionScope(
        session: session,
        child: MaterialApp(
          theme: AppTheme.light,
          home: Scaffold(
            bottomNavigationBar: SizedBox(
              height: 64,
              child: VoiceButton(recorder: mic),
            ),
          ),
        ),
      ),
    );
  }

  /// `Stopwatch` runs on the real clock, which `pump` does not move.
  Future<TestGesture> hold(WidgetTester tester, {int ms = 700}) async {
    final finger = await tester.startGesture(
      tester.getCenter(find.byIcon(Icons.mic_rounded)),
    );
    await tester.pump();
    await tester.runAsync(
      () => Future<void>.delayed(Duration(milliseconds: ms)),
    );
    await tester.pump();
    return finger;
  }

  testWidgets('hold, let go, and the answer is shown', (tester) async {
    await pump(tester, (_) => _json(_rated));
    final finger = await hold(tester);
    expect(find.textContaining('Đang nghe'), findsOneWidget);

    await finger.up();
    await tester.pumpAndSettle();

    expect(find.text('“Chấm phở bò bốn sao”'), findsOneWidget);
    expect(find.text('Đã đánh giá Phở bò 4/5 sao.'), findsOneWidget);
    expect(find.textContaining('Đang nghe'), findsNothing);

    final request = commands().single;
    expect(request.url.path, '/api/v1/ai/voice-command');
    expect(
      request.headers['content-type'],
      startsWith('multipart/form-data; boundary='),
    );
    final body = latin1.decode(request.bodyBytes);
    expect(body, contains('name="requestId"'));
    expect(body, contains('name="audio"'));
    expect(body, contains('RIFF'));
  });

  /// Measured on a live run: the assistant asked "bạn muốn đánh giá món
  /// nào?", the user said one dish name, and the server — seeing a bare
  /// name with no context — read it as "what did I eat" and answered that
  /// the dish had been eaten. The question has to travel with the answer.
  ///
  /// The sheet cannot hold it: it opens for one recording and closes, so
  /// answering means a NEW sheet. [AppSession] remembers it instead.
  testWidgets('the question asked is sent back with the answer', (
    tester,
  ) async {
    var turn = 0;
    await pump(tester, (_) => _json(turn++ == 0 ? _clarifies : _rated));

    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    expect(find.textContaining('Bạn muốn đánh giá món nào'), findsOneWidget);

    // Close the sheet, as a user does before speaking again.
    await tester.tapAt(const Offset(10, 10));
    await tester.pumpAndSettle();

    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    final second = latin1.decode(commands().last.bodyBytes);
    expect(second, contains('name="contextToken"'));
    expect(second, contains('ctx-1'));
  });

  testWidgets('a question already dealt with is not sent again', (
    tester,
  ) async {
    var turn = 0;
    await pump(tester, (_) => _json(turn++ == 0 ? _clarifies : _rated));

    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    await tester.tapAt(const Offset(10, 10));
    await tester.pumpAndSettle();

    // Second turn answers it, and the reply carries no new question.
    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    await tester.tapAt(const Offset(10, 10));
    await tester.pumpAndSettle();

    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    expect(
      latin1.decode(commands().last.bodyBytes),
      isNot(contains('ctx-1')),
      reason: 'an answered question must not colour the next sentence',
    );
  });

  testWidgets('sliding up throws the recording away', (tester) async {
    await pump(tester, (_) => _json(_rated));
    final finger = await hold(tester);
    await finger.moveBy(const Offset(0, -120));
    await tester.pump();
    expect(find.text('Thả ra để hủy'), findsOneWidget);
    await finger.up();
    await tester.pumpAndSettle();

    expect(mic.cancelled, 1);
    expect(sent, isEmpty);
  });

  testWidgets('a tap explains itself and sends nothing', (tester) async {
    await pump(tester, (_) => _json(_rated));
    final finger = await hold(tester, ms: 0);
    await finger.up();
    await tester.pumpAndSettle();

    expect(find.textContaining('Giữ nút trong lúc nói'), findsOneWidget);
    expect(sent, isEmpty);
  });

  testWidgets('letting go before the microphone opens leaves it closed',
      (tester) async {
    await pump(tester, (_) => _json(_rated));
    mic.opening = Completer();
    final finger = await hold(tester);
    await finger.up();
    await tester.pump();
    mic.opening!.complete();
    await tester.pumpAndSettle();

    expect(mic.cancelled, 1);
    expect(find.textContaining('Đang nghe'), findsNothing);
    expect(sent, isEmpty);

    // And the button is not stuck.
    mic.opening = null;
    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    expect(commands(), hasLength(1));
  });

  testWidgets('it stops by itself at thirty seconds', (tester) async {
    await pump(tester, (_) => _json(_rated));
    final finger = await hold(tester);
    await tester.pump(VoiceButton.longest);
    await tester.pumpAndSettle();
    expect(commands(), hasLength(1));

    await finger.up();
    await tester.pumpAndSettle();
    expect(commands(), hasLength(1));
  });

  testWidgets('the first press asks for the microphone and does not record',
      (tester) async {
    mic.granted = false;
    await pump(tester, (_) => _json(_rated));
    final finger = await hold(tester);
    await finger.up();
    await tester.pumpAndSettle();

    expect(mic.asked, isTrue);
    expect(mic.started, 0);
    expect(find.textContaining('Đã bật micro'), findsOneWidget);
  });

  testWidgets('trying again sends the same request id', (tester) async {
    var calls = 0;
    await pump(
      tester,
      (_) => calls++ == 0
          ? _json({
              'error': {'code': 'AI_UNAVAILABLE', 'message': 'Chưa trả lời'},
            }, 503)
          : _json(_rated),
    );
    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    await tester.tap(find.text('Thử lại'));
    await tester.pumpAndSettle();

    expect(find.text('Đã đánh giá Phở bò 4/5 sao.'), findsOneWidget);
    final ids = [
      for (final r in commands())
        RegExp(r'[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}')
            .firstMatch(latin1.decode(r.bodyBytes))![0],
    ];
    expect(ids, hasLength(2));
    expect(ids.toSet(), hasLength(1));
  });

  testWidgets('nothing is confirmed until the button is pressed',
      (tester) async {
    await pump(
      tester,
      (r) => _json(r.url.path.endsWith('voice-command') ? _asks : _rated),
    );
    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    expect(commands(), hasLength(1));

    await tester.tap(find.text('Đã ăn, chấm 5 sao'));
    await tester.pumpAndSettle();
    expect(jsonDecode(commands().last.body), {'confirmationToken': 'signed'});
    expect(find.text('Đã đánh giá Phở bò 4/5 sao.'), findsOneWidget);
    // The plan and the diary are read back.
    expect(sent.map((r) => r.url.path), contains('/api/v1/meal-plans'));
    expect(sent.map((r) => r.url.path), contains('/api/v1/food-diary'));
  });

  testWidgets('"Chưa ăn" closes and sends nothing', (tester) async {
    await pump(tester, (_) => _json(_asks));
    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    await tester.tap(find.text('Chưa ăn'));
    await tester.pumpAndSettle();

    expect(commands(), hasLength(1));
    expect(find.text('Chưa ăn'), findsNothing);
  });

  // ── Mục E.2: where an answer points ───────────────────────────────────

  testWidgets('a finished rating offers the diary, on the day it was eaten',
      (tester) async {
    await pump(
      tester,
      (r) => _json(r.url.path.endsWith('voice-command') ? _asks : _ratedPho),
    );
    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    // Nothing to open yet: nothing has been written.
    expect(find.text('Mở nhật ký'), findsNothing);

    await tester.tap(find.text('Đã ăn, chấm 5 sao'));
    await tester.pumpAndSettle();
    expect(find.text('Mở nhật ký'), findsOneWidget);

    await tester.tap(find.text('Mở nhật ký'));
    await tester.pumpAndSettle();

    final session = SessionScope.of(
      tester.element(find.byType(VoiceButton)),
    );
    expect(session.assistantScreen, AssistantScreen.diary);
    final go = session.takeAssistantDestination(AssistantScreen.diary)!;
    // The day comes from the answer itself, which carries the sitting the
    // confirmation asked about.
    expect(go.date, DateTime(2026, 12, 23));
    expect(go.foodId, 'f-pho');
    // Asking spent it.
    expect(session.assistantScreen, isNull);
  });

  testWidgets('a dish already in the diary offers the diary straight away',
      (tester) async {
    // No confirmation step anywhere: the dish is in the diary, so the stars
    // are written by the first answer. Before the answer carried its own
    // day, this — the commonest sentence of the three — offered no button
    // at all, because the day had only ever arrived with a confirmation.
    await pump(tester, (_) => _json(_ratedInDiary));
    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    expect(find.text('Đã ăn, chấm 5 sao'), findsNothing);
    await tester.tap(find.text('Mở nhật ký'));
    await tester.pumpAndSettle();

    final session = SessionScope.of(
      tester.element(find.byType(VoiceButton)),
    );
    final go = session.takeAssistantDestination(AssistantScreen.diary)!;
    expect(go.date, DateTime(2026, 12, 21));
    expect(go.foodId, 'f-com-tam');
  });

  testWidgets('a replayed rating still opens the day it was confirmed for',
      (tester) async {
    // A retry after a lost reply is answered from the stored rating row,
    // which knows the dish and not the sitting. The day the user was asked
    // about is still on screen, so the button keeps working.
    await pump(
      tester,
      (r) => _json(
        r.url.path.endsWith('voice-command') ? _asks : _ratedPhoNoDay,
      ),
    );
    await (await hold(tester)).up();
    await tester.pumpAndSettle();
    await tester.tap(find.text('Đã ăn, chấm 5 sao'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Mở nhật ký'));
    await tester.pumpAndSettle();

    final session = SessionScope.of(
      tester.element(find.byType(VoiceButton)),
    );
    final go = session.takeAssistantDestination(AssistantScreen.diary)!;
    expect(go.date, DateTime(2026, 12, 23));
    expect(go.foodId, 'f-pho');
  });

  testWidgets('a finished mark offers the plan, on the dish it changed',
      (tester) async {
    await pump(tester, (_) => _json(_markedOne));
    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    await tester.tap(find.text('Mở thực đơn'));
    await tester.pumpAndSettle();

    final session = SessionScope.of(
      tester.element(find.byType(VoiceButton)),
    );
    expect(session.assistantScreen, AssistantScreen.plan);
    final go = session.takeAssistantDestination(AssistantScreen.plan)!;
    expect(go.date, DateTime(2026, 12, 31));
    expect(go.foodId, 'f-pho');
  });

  testWidgets('an answer that points nowhere has no button', (tester) async {
    await pump(tester, (_) => _json(_recent));
    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    expect(find.text('Hôm qua bạn ăn phở bò.'), findsOneWidget);
    expect(find.textContaining('Mở '), findsNothing);
  });

  testWidgets('a plan answer offers the plan, for its own day',
      (tester) async {
    await pump(tester, (_) => _json(_plan));
    await (await hold(tester)).up();
    await tester.pumpAndSettle();

    await tester.tap(find.text('Mở thực đơn'));
    await tester.pumpAndSettle();

    final session = SessionScope.of(
      tester.element(find.byType(VoiceButton)),
    );
    final go = session.takeAssistantDestination(AssistantScreen.plan)!;
    expect(go.date, DateTime(2026, 12, 28));
    expect(go.foodId, isNull);
  });

  test('a destination is only given to the screen it is for', () {
    final session = AppSession();
    addTearDown(session.dispose);
    session.goFromAssistant(
      AssistantDestination(
        screen: AssistantScreen.diary,
        date: DateTime(2026, 12, 23),
        label: 'Mở nhật ký',
      ),
    );

    expect(session.takeAssistantDestination(AssistantScreen.plan), isNull);
    // Refused, not consumed.
    expect(session.assistantScreen, AssistantScreen.diary);
    expect(
      session.takeAssistantDestination(AssistantScreen.diary),
      isNotNull,
    );
    expect(
      session.takeAssistantDestination(AssistantScreen.diary),
      isNull,
    );
  });

  group('which screen an intent points at', () {
    test('a rating points at the diary line it is about', () {
      final go = AssistantDestination.of(
        intent: 'rate_food',
        ratedOn: DateTime(2026, 12, 23, 18, 30),
        ratedFoodId: 'f-1',
      )!;
      expect(go.screen, AssistantScreen.diary);
      // The time of day is dropped: the diary opens a day, not a moment.
      expect(go.date, DateTime(2026, 12, 23));
      expect(go.foodId, 'f-1');
    });

    test('a rating with no day points nowhere', () {
      expect(
        AssistantDestination.of(intent: 'rate_food', ratedFoodId: 'f-1'),
        isNull,
      );
    });

    test('marking one dish points at it in the plan', () {
      final go = AssistantDestination.of(
        intent: 'mark_meal_eaten',
        markedOn: DateTime(2026, 12, 31, 8, 5),
        markedFoodIds: ['f-pho'],
      )!;
      expect(go.screen, AssistantScreen.plan);
      expect(go.date, DateTime(2026, 12, 31));
      expect(go.foodId, 'f-pho');
      expect(go.label, 'Mở thực đơn');
    });

    test('marking a whole meal points at the day, not at a dish', () {
      // Several lines changed at once; picking one to scroll to would be
      // guessing which one the user meant.
      final go = AssistantDestination.of(
        intent: 'mark_meal_eaten',
        markedOn: DateTime(2026, 12, 31),
        markedFoodIds: ['f-pho', 'f-trung'],
      )!;
      expect(go.screen, AssistantScreen.plan);
      expect(go.foodId, isNull);
    });

    test('unmarking points at the plan too', () {
      final go = AssistantDestination.of(
        intent: 'unmark_meal',
        markedOn: DateTime(2026, 12, 31),
        markedFoodIds: ['f-pho'],
      )!;
      expect(go.screen, AssistantScreen.plan);
      expect(go.foodId, 'f-pho');
    });

    test('a mark that changed nothing points nowhere', () {
      // Saying it twice writes once, and the second answer has nothing to
      // go and look at.
      expect(
        AssistantDestination.of(
          intent: 'mark_meal_eaten',
          markedOn: DateTime(2026, 12, 31),
          markedFoodIds: const [],
        ),
        isNull,
      );
    });

    test('recommendations point at that day of the plan', () {
      final go = AssistantDestination.of(
        intent: 'get_recommendations',
        planDate: DateTime(2026, 12, 28),
      )!;
      expect(go.screen, AssistantScreen.plan);
      expect(go.date, DateTime(2026, 12, 28));
      expect(go.foodId, isNull);
    });

    test('recent meals point nowhere, because they span days', () {
      expect(
        AssistantDestination.of(
          intent: 'get_recent_meals',
          planDate: DateTime(2026, 12, 28),
        ),
        isNull,
      );
    });

    test('an intent this app has never heard of points nowhere', () {
      expect(AssistantDestination.of(intent: 'launch_rocket'), isNull);
      expect(AssistantDestination.of(intent: null), isNull);
    });
  });

  test('the answer is read for the intent and what it carries', () {
    final reply = AssistantReply.fromJson({
      'status': 'completed',
      'message': 'Đã đánh giá Phở bò 4/5 sao.',
      'intent': 'rate_food',
      'rating': {
        'id': 'r',
        'foodId': 'f-pho',
        'rating': 4,
        'date': '2026-12-22',
      },
      'recommendations': {'planId': 'p', 'date': '2026-12-28', 'meals': []},
    });
    expect(reply.intent, 'rate_food');
    expect(reply.ratedFoodId, 'f-pho');
    // The sitting, read off the rating; the plan's own day is a different
    // field, and the two must not be read from each other.
    expect(reply.ratedOn, DateTime(2026, 12, 22));
    expect(reply.planDate, DateTime(2026, 12, 28));
    expect(reply.wroteRating, isTrue);
  });

  test('a finished mark is read for its day and its dishes', () {
    final reply = AssistantReply.fromJson({
      'status': 'completed',
      'message': 'Đã đánh dấu đã ăn 2 món: Phở bò, Trứng ốp la.',
      'intent': 'mark_meal_eaten',
      'marked': {
        'date': '2026-12-31',
        'unmarked': false,
        'mealTypes': ['breakfast'],
        'foodIds': ['f-pho', 'f-trung'],
        'foodNames': ['Phở bò', 'Trứng ốp la'],
      },
    });
    expect(reply.intent, 'mark_meal_eaten');
    expect(reply.markedOn, DateTime(2026, 12, 31));
    expect(reply.markedFoodIds, ['f-pho', 'f-trung']);
    // Not a rating, so the rating fields stay empty.
    expect(reply.ratedOn, isNull);
    expect(reply.wroteRating, isFalse);
  });

  test('an answer with no mark block carries no dishes', () {
    final reply = AssistantReply.fromJson({
      'status': 'completed',
      'message': 'Hôm qua bạn ăn phở bò.',
      'intent': 'get_recent_meals',
    });
    expect(reply.markedOn, isNull);
    expect(reply.markedFoodIds, isEmpty);
  });

  test('a rating with no day of its own is read as having none', () {
    final reply = AssistantReply.fromJson({
      'status': 'completed',
      'message': 'Đã đánh giá Phở bò 4/5 sao.',
      'intent': 'rate_food',
      'rating': {'id': 'r', 'foodId': 'f-pho', 'rating': 4},
    });
    expect(reply.ratedOn, isNull);
    expect(reply.ratedFoodId, 'f-pho');
  });

  test('a confirmation carries the dish it is about', () {
    final reply = AssistantReply.fromJson({
      'status': 'confirmation_required',
      'message': 'Bạn đã ăn món này chưa?',
      'confirmation': {
        'token': 't',
        'date': '2026-12-23',
        'rating': 5,
        'foodId': 'f-chao',
      },
    });
    expect(reply.confirmation!.foodId, 'f-chao');
    expect(reply.confirmation!.date, DateTime(2026, 12, 23));
  });

  test('the WAV header says what the samples are', () {
    final wav = VoiceRecorder.wavOf(Uint8List(100));
    final data = ByteData.sublistView(wav);
    expect(wav, hasLength(144));
    expect(ascii.decode(wav.sublist(0, 4)), 'RIFF');
    expect(ascii.decode(wav.sublist(8, 16)), 'WAVEfmt ');
    expect(data.getUint32(4, Endian.little), 136);
    expect(data.getUint32(24, Endian.little), 16000);
    expect(ascii.decode(wav.sublist(36, 40)), 'data');
    expect(data.getUint32(40, Endian.little), 100);
  });

  test('a request id is a version 4 UUID', () {
    expect(
      newRequestId(),
      matches(RegExp(
        r'^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$',
      )),
    );
  });
}
