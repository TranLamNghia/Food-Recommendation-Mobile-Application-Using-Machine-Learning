import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:nutrition_app/core/theme/app_theme.dart';
import 'package:nutrition_app/data/api/api_client.dart';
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
