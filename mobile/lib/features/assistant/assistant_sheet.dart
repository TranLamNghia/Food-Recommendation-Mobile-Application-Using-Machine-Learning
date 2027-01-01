import 'dart:math' as math;
import 'dart:typed_data';

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../data/api/assistant_api.dart';
import '../../data/api/failure.dart';
import '../../data/models/assistant_destination.dart';
import '../../data/session.dart';

/// Sends one recording and shows what came of it.
Future<void> showAssistantSheet(BuildContext context, Uint8List wav) =>
    showModalBottomSheet<void>(
      context: context,
      backgroundColor: Colors.transparent,
      isScrollControlled: true,
      builder: (_) => _AssistantSheet(wav: wav),
    );

/// A random (version 4) UUID. The server refuses anything else.
String newRequestId([math.Random? random]) {
  final rng = random ?? math.Random.secure();
  final bytes = List.generate(16, (_) => rng.nextInt(256));
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  final hex = [for (final b in bytes) b.toRadixString(16).padLeft(2, '0')]
      .join();
  return '${hex.substring(0, 8)}-${hex.substring(8, 12)}-'
      '${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}';
}

class _AssistantSheet extends StatefulWidget {
  const _AssistantSheet({required this.wav});

  final Uint8List wav;

  @override
  State<_AssistantSheet> createState() => _AssistantSheetState();
}

class _AssistantSheetState extends State<_AssistantSheet> {
  /// One for the whole life of the sheet: "Thử lại" sends the same sentence
  /// again, and the server must be able to tell.
  final String _requestId = newRequestId();

  late Future<AssistantReply> Function() _step;
  AssistantReply? _reply;
  ApiFailure? _failure;
  bool _started = false;

  /// The confirmation that was on screen before the user pressed the button.
  ///
  /// A finished rating now carries its own day, so this is the fallback and
  /// no longer the only source. It still earns its keep: a **replayed**
  /// answer — the same sentence sent again after a lost reply — comes back
  /// without a day, because the server reads that one off the stored rating
  /// row, which knows the dish and not the sitting. The retry that really
  /// happens is the one right after confirming, and by then this holds the
  /// day the user was asked about.
  AssistantConfirmation? _asked;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    final session = SessionScope.of(context);
    _run(() => session.speakCommand(requestId: _requestId, wav: widget.wav));
  }

  Future<void> _run(Future<AssistantReply> Function() step) async {
    _step = step;
    setState(() {
      _reply = null;
      _failure = null;
    });
    try {
      final reply = await step();
      if (mounted) {
        setState(() {
          _reply = reply;
          _asked = reply.confirmation ?? _asked;
        });
      }
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _failure = failure);
    }
  }

  /// Where this answer points, or `null` when it points nowhere.
  ///
  /// Only for an answer that is **finished**: while a confirmation is still
  /// on screen nothing has been written, so there is nothing to go and look
  /// at yet.
  AssistantDestination? get _destination {
    final reply = _reply;
    if (reply == null || reply.status != AssistantReply.completed) return null;
    if (reply.confirmation != null) return null;
    return AssistantDestination.of(
      intent: reply.intent,
      planDate: reply.planDate,
      ratedOn: reply.ratedOn ?? _asked?.date,
      ratedFoodId: reply.ratedFoodId ?? _asked?.foodId,
      markedOn: reply.markedOn,
      markedFoodIds: reply.markedFoodIds,
    );
  }

  @override
  Widget build(BuildContext context) {
    final reply = _reply;
    final failure = _failure;
    final confirmation = reply?.confirmation;

    return SafeArea(
      child: Container(
        width: double.infinity,
        margin: const EdgeInsets.all(12),
        padding: const EdgeInsets.fromLTRB(20, 22, 20, 16),
        decoration: BoxDecoration(
          color: AppColors.surface,
          borderRadius: BorderRadius.circular(24),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            if (reply?.transcript case final heard?) ...[
              Text(
                '“$heard”',
                style: const TextStyle(
                  fontSize: 14.5,
                  color: AppColors.textSecondary,
                ),
              ),
              const SizedBox(height: 10),
            ],
            if (reply == null && failure == null)
              const Row(
                children: [
                  SizedBox.square(
                    dimension: 20,
                    child: CircularProgressIndicator(strokeWidth: 2.4),
                  ),
                  SizedBox(width: 14),
                  Text('Đang xử lý…', style: TextStyle(fontSize: 16)),
                ],
              )
            else
              Flexible(
                child: SingleChildScrollView(
                  child: Text(
                    reply?.message ?? failure!.message,
                    style: TextStyle(
                      fontSize: 17,
                      height: 1.35,
                      color: failure == null
                          ? AppColors.textPrimary
                          : AppColors.danger,
                    ),
                  ),
                ),
              ),
            const SizedBox(height: 18),
            if (confirmation != null) ...[
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: () {
                    final session = SessionScope.of(context);
                    _run(() => session.confirmCommand(confirmation));
                  },
                  child: Text('Đã ăn, chấm ${confirmation.rating} sao'),
                ),
              ),
              const SizedBox(height: 6),
            ] else if (failure != null && failure.isRetryable) ...[
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: () => _run(_step),
                  child: const Text('Thử lại'),
                ),
              ),
              const SizedBox(height: 6),
            ] else if (_destination case final go?) ...[
              // Mục E.2: the answer says what happened, this goes and shows
              // it. A button and not an automatic jump — the sentence above
              // is what was *heard*, and a mishearing has to be readable
              // before the screen changes under the reader.
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: () {
                    SessionScope.of(context).goFromAssistant(go);
                    Navigator.of(context).pop();
                  },
                  child: Text(go.label),
                ),
              ),
              const SizedBox(height: 6),
            ],
            SizedBox(
              width: double.infinity,
              child: TextButton(
                onPressed: () => Navigator.of(context).pop(),
                child: Text(confirmation == null ? 'Đóng' : 'Chưa ăn'),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
