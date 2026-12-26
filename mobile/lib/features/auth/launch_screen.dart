import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';
import 'welcome_screen.dart';

/// The first frame: picks up a session left behind, or shows the welcome.
///
/// · Why there is a screen for this at all
///
/// Deciding where to start needs the network — §7.1.3 to trade the stored
/// refresh token for a fresh pair, then `GET /auth/me` and §7.2.1 to learn
/// how far the user got. That is a second or two on a phone connection, and
/// the app cannot draw either destination until it knows.
///
/// Showing the welcome screen meanwhile would be worse than a wait: a user
/// who is signed in would see "Đăng nhập" appear and then vanish under
/// their thumb, and some would tap it.
///
/// · What a failure means here
///
/// Nothing is reported. Every way of not having a session ends on the
/// welcome screen, and they are all the same to someone opening the app:
/// never signed in, token past its 30 days, revoked because the password
/// changed, no connection. An error about a token the user has never heard
/// of would explain nothing and block the one thing they can do, which is
/// sign in.
class LaunchScreen extends StatefulWidget {
  const LaunchScreen({super.key});

  @override
  State<LaunchScreen> createState() => _LaunchScreenState();
}

class _LaunchScreenState extends State<LaunchScreen> {
  @override
  void initState() {
    super.initState();
    // After the first frame: `SessionScope.of` needs the tree, and the
    // navigation below needs a Navigator that exists.
    WidgetsBinding.instance.addPostFrameCallback((_) => _decide());
  }

  Future<void> _decide() async {
    final session = SessionScope.of(context);

    var restored = false;
    try {
      restored = await session.restoreSession();
    } on ApiFailure {
      // A server that is down or unreachable. Same outcome as no session.
    } catch (_) {
      // Keystore refusing to open, a malformed stored value — anything at
      // all. The launch must not be the one screen that can crash.
    }

    if (!mounted) return;
    Navigator.of(context).pushReplacement(
      PageRouteBuilder<void>(
        transitionDuration: const Duration(milliseconds: 220),
        pageBuilder: (_, _, _) => restored
            ? WelcomeScreen.nextFor(session)
            : const WelcomeScreen(),
        transitionsBuilder: (_, animation, _, child) =>
            FadeTransition(opacity: animation, child: child),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    return const Scaffold(
      backgroundColor: AppColors.background,
      body: Center(
        child: SizedBox(
          width: 34,
          height: 34,
          child: CircularProgressIndicator(strokeWidth: 3),
        ),
      ),
    );
  }
}
