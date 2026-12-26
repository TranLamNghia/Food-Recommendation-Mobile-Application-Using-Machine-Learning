import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../core/theme/app_colors.dart';
import '../../data/voice_recorder.dart';
import 'assistant_sheet.dart';

/// Hold to talk, let go to send, slide up to throw it away.
class VoiceButton extends StatefulWidget {
  const VoiceButton({super.key, this.recorder});

  /// For tests, which have no microphone.
  final VoiceRecorder? recorder;

  /// The server refuses recordings over 2 MB; thirty seconds is half that.
  static const Duration longest = Duration(seconds: 30);

  /// Shorter than this is a tap, not a sentence.
  static const Duration shortest = Duration(milliseconds: 600);

  static const double _cancelDistance = 80;

  @override
  State<VoiceButton> createState() => _VoiceButtonState();
}

class _VoiceButtonState extends State<VoiceButton> {
  late final VoiceRecorder _recorder = widget.recorder ?? VoiceRecorder();

  /// The finger that started it. A second one changes nothing.
  int? _pointer;
  double _startY = 0;
  final _heldFor = Stopwatch();
  final _cancelling = ValueNotifier(false);
  Timer? _limit;

  /// An overlay and not a route: pushing a route cancels the finger that is
  /// still down, and with it the recording.
  OverlayEntry? _hint;

  /// Whether the microphone is really on, once known. The finger can lift
  /// before the platform has answered, so letting go waits for this.
  Future<bool>? _recording;

  /// From the first touch until the recording is sent or dropped.
  bool _busy = false;

  @override
  void dispose() {
    _limit?.cancel();
    _hint?.remove();
    _cancelling.dispose();
    _recorder.dispose();
    super.dispose();
  }

  void _down(PointerDownEvent event) {
    if (_busy) return;
    _busy = true;
    _pointer = event.pointer;
    _startY = event.position.dy;
    _cancelling.value = false;
    setState(() {});
    _recording = _begin();
  }

  Future<bool> _begin() async {
    try {
      if (!await _recorder.allowed(ask: false)) {
        // The system dialog takes the finger away, so this press is spent
        // on the question and the next one records.
        final granted = await _recorder.allowed(ask: true);
        _say(granted
            ? 'Đã bật micro. Giữ nút và nói.'
            : 'Cần quyền micro để ra lệnh bằng giọng nói. '
                'Bạn bật trong phần cài đặt ứng dụng nhé.');
        return false;
      }
      await _recorder.start();
    } catch (_) {
      _say('Không mở được micro, vui lòng thử lại');
      return false;
    }
    if (!mounted) return true;
    _heldFor
      ..reset()
      ..start();
    if (_pointer != null) {
      HapticFeedback.mediumImpact();
      _hint = OverlayEntry(builder: (_) => _Listening(cancelling: _cancelling));
      Overlay.of(context).insert(_hint!);
      _limit = Timer(VoiceButton.longest, () => _finish(send: true));
    }
    return true;
  }

  void _move(PointerMoveEvent event) {
    if (event.pointer != _pointer) return;
    _cancelling.value =
        _startY - event.position.dy > VoiceButton._cancelDistance;
  }

  Future<void> _finish({required bool send}) async {
    if (_pointer == null) return;
    _pointer = null;
    _limit?.cancel();
    if (mounted) setState(() {});

    final recording = await _recording!;
    _hint?.remove();
    _hint = null;
    _heldFor.stop();
    try {
      if (!recording) return;
      if (!send) {
        await _recorder.cancel();
        return;
      }
      if (_heldFor.elapsed < VoiceButton.shortest) {
        await _recorder.cancel();
        _say('Giữ nút trong lúc nói, rồi thả ra để gửi');
        return;
      }
      final wav = await _recorder.stop();
      if (mounted) unawaited(showAssistantSheet(context, wav));
    } catch (_) {
      _say('Không ghi âm được, vui lòng thử lại');
    } finally {
      _busy = false;
    }
  }

  void _say(String text) {
    if (!mounted) return;
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(SnackBar(content: Text(text)));
  }

  @override
  Widget build(BuildContext context) {
    return Semantics(
      button: true,
      label: 'Giữ để ra lệnh bằng giọng nói',
      child: Listener(
        behavior: HitTestBehavior.opaque,
        onPointerDown: _down,
        onPointerMove: _move,
        onPointerUp: (e) {
          if (e.pointer == _pointer) _finish(send: !_cancelling.value);
        },
        onPointerCancel: (e) {
          if (e.pointer == _pointer) _finish(send: false);
        },
        child: Center(
          child: Container(
            width: 48,
            height: 48,
            decoration: BoxDecoration(
              color: _pointer == null ? AppColors.ink : AppColors.accentInk,
              shape: BoxShape.circle,
            ),
            child: const Icon(
              Icons.mic_rounded,
              size: 24,
              color: AppColors.textOnDark,
            ),
          ),
        ),
      ),
    );
  }
}

/// What is on screen while the finger is down.
class _Listening extends StatelessWidget {
  const _Listening({required this.cancelling});

  final ValueNotifier<bool> cancelling;

  @override
  Widget build(BuildContext context) {
    return Positioned(
      left: 24,
      right: 24,
      bottom: 96 + MediaQuery.paddingOf(context).bottom,
      child: IgnorePointer(
        child: Material(
          color: Colors.transparent,
          child: ValueListenableBuilder(
            valueListenable: cancelling,
            builder: (_, cancel, _) => Container(
              padding: const EdgeInsets.symmetric(vertical: 16, horizontal: 20),
              decoration: BoxDecoration(
                color: cancel ? AppColors.danger : AppColors.ink,
                borderRadius: BorderRadius.circular(20),
              ),
              child: Text(
                cancel
                    ? 'Thả ra để hủy'
                    : 'Đang nghe… Thả ra để gửi, kéo lên để hủy',
                textAlign: TextAlign.center,
                style: const TextStyle(
                  fontSize: 15.5,
                  color: AppColors.textOnDark,
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
