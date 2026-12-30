import 'dart:async';

import 'package:flutter/material.dart';

import '../theme/app_colors.dart';

/// Lights a row up for a moment, then lets it go back to normal.
///
/// For when the app moves somewhere the user did not scroll to themselves —
/// mục E.2's "mở nhật ký" lands on a day with four or five dishes on it, and
/// arriving is only half the job: the screen still has to say *which* line
/// the assistant was talking about.
///
/// It fades rather than blinks, and it fades **out** on its own. A permanent
/// marker would need taking off again, and there is no moment that obviously
/// means "you have seen it".
class FocusFlash extends StatefulWidget {
  const FocusFlash({
    super.key,
    required this.lit,
    required this.child,
  });

  /// Whether this is the row being pointed at. Turning it on starts the
  /// fade; it does not have to be turned off again.
  final bool lit;

  final Widget child;

  /// How long the tint stays at full strength before fading.
  static const Duration hold = Duration(milliseconds: 900);

  /// How long the fade itself takes.
  static const Duration fade = Duration(milliseconds: 700);

  @override
  State<FocusFlash> createState() => _FocusFlashState();
}

class _FocusFlashState extends State<FocusFlash> {
  bool _showing = false;
  Timer? _timer;

  @override
  void initState() {
    super.initState();
    if (widget.lit) _light();
  }

  @override
  void didUpdateWidget(FocusFlash old) {
    super.didUpdateWidget(old);
    // Only a rising edge starts it. A rebuild while still lit — and the
    // diary rebuilds on every session change — must not restart the timer,
    // or the tint would never get round to fading.
    if (widget.lit && !old.lit) _light();
  }

  void _light() {
    _timer?.cancel();
    setState(() => _showing = true);
    _timer = Timer(FocusFlash.hold, () {
      if (mounted) setState(() => _showing = false);
    });
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AnimatedContainer(
      duration: FocusFlash.fade,
      curve: Curves.easeOut,
      decoration: BoxDecoration(
        color: _showing ? AppColors.accentSoft : Colors.transparent,
        borderRadius: BorderRadius.circular(18),
      ),
      child: widget.child,
    );
  }
}
