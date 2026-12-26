import 'dart:async';
import 'dart:typed_data';

import 'package:record/record.dart';

/// Records one sentence from the microphone.
///
/// The sound stays in memory and is never written to a file, so there is
/// nothing to clean up and nothing left on the phone. That is also why it is
/// WAV: raw samples can be streamed, and the header is 44 bytes.
class VoiceRecorder {
  static const int sampleRate = 16000;

  AudioRecorder? _recorder;
  StreamSubscription<Uint8List>? _chunks;
  Completer<void>? _ended;
  final _pcm = BytesBuilder(copy: false);

  AudioRecorder get _mic => _recorder ??= AudioRecorder();

  /// Whether recording is allowed; [ask] shows the system dialog if it has
  /// not been answered.
  Future<bool> allowed({required bool ask}) => _mic.hasPermission(request: ask);

  Future<void> start() async {
    _pcm.clear();
    final ended = _ended = Completer<void>();
    final stream = await _mic.startStream(
      const RecordConfig(
        encoder: AudioEncoder.pcm16bits,
        sampleRate: sampleRate,
        numChannels: 1,
        noiseSuppress: true,
      ),
    );
    void end() {
      if (!ended.isCompleted) ended.complete();
    }

    _chunks = stream.listen(_pcm.add, onError: (_) => end(), onDone: end);
  }

  /// Ends the recording and returns it as WAV.
  Future<Uint8List> stop() async {
    await _mic.stop();
    // The last samples arrive after `stop` returns.
    await _ended?.future.timeout(
      const Duration(seconds: 1),
      onTimeout: () {},
    );
    await _chunks?.cancel();
    return wavOf(_pcm.takeBytes());
  }

  Future<void> cancel() async {
    await _mic.cancel();
    await _chunks?.cancel();
    _pcm.clear();
  }

  void dispose() {
    _chunks?.cancel();
    _recorder?.dispose();
  }

  /// 16-bit mono samples behind a WAV header.
  static Uint8List wavOf(Uint8List pcm) {
    final header = ByteData(44);
    void text(int at, String s) {
      for (var i = 0; i < s.length; i++) {
        header.setUint8(at + i, s.codeUnitAt(i));
      }
    }

    text(0, 'RIFF');
    header.setUint32(4, 36 + pcm.length, Endian.little);
    text(8, 'WAVEfmt ');
    header
      ..setUint32(16, 16, Endian.little)
      ..setUint16(20, 1, Endian.little) // PCM
      ..setUint16(22, 1, Endian.little) // mono
      ..setUint32(24, sampleRate, Endian.little)
      ..setUint32(28, sampleRate * 2, Endian.little)
      ..setUint16(32, 2, Endian.little)
      ..setUint16(34, 16, Endian.little);
    text(36, 'data');
    header.setUint32(40, pcm.length, Endian.little);
    return (BytesBuilder(copy: false)
          ..add(header.buffer.asUint8List())
          ..add(pcm))
        .takeBytes();
  }
}
