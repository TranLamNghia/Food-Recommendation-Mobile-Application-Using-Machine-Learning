// The ADMINISTRATION FRONT END — a separate web application, built from the
// same codebase as the app.
//
// `API_SPECIFICATION.md` calls it "trang quản trị" throughout, and §7.11's
// own note is the reason it is a page and not a tab: the administration
// group is the one exception to "every endpoint touches only the signed-in
// user's own data", so it belongs behind its own front door rather than two
// taps inside the thing a user carries around.
//
// Flutter builds this to JavaScript from the same `lib/` as the mobile app.
// Two entry points, one codebase: `admin_api.dart`, the four views and
// everything under `core/` are shared, and nothing is written twice.
//
//     flutter run -d chrome -t lib/main_admin.dart \
//       --dart-define=API_BASE_URL=http://127.0.0.1:5115/api/v1
//
//     flutter build web -t lib/main_admin.dart \
//       --dart-define=API_BASE_URL=https://.../api/v1
//
// What is deliberately NOT here: the plan, the diary, the survey, the taste
// profile. An administrator looking at the catalogue has no business being
// one tap from somebody's meals.

import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';

import 'core/app_scroll_behavior.dart';
import 'core/theme/app_theme.dart';
import 'data/session.dart';
import 'features/admin/admin_shell.dart';

void main() {
  runApp(const AdminConsole());
}

class AdminConsole extends StatefulWidget {
  const AdminConsole({super.key});

  @override
  State<AdminConsole> createState() => _AdminConsoleState();
}

class _AdminConsoleState extends State<AdminConsole> {
  /// The same `AppSession` the app uses. It carries far more than this
  /// front end needs — the plan cache, the diary, the preference vector —
  /// and that is the price of one session class. What matters is that the
  /// token handling, the refresh-on-expiry rule and the failure envelope
  /// are the ones already proven against the real server.
  final _session = AppSession();

  @override
  void dispose() {
    _session.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return SessionScope(
      session: _session,
      child: MaterialApp(
        title: 'Quản trị — Thực đơn dinh dưỡng',
        debugShowCheckedModeBanner: false,
        theme: AppTheme.light,
        // Vietnamese for the parts Flutter draws itself: the date picker's
        // wording, and its day/month/year order.
        locale: const Locale('vi'),
        supportedLocales: const [Locale('vi')],
        localizationsDelegates: GlobalMaterialLocalizations.delegates,
        scrollBehavior: const AppScrollBehavior(),
        // No `DeviceFrame`: that draws a phone around the app, which is
        // exactly what this is not.
        home: const AdminShell(),
      ),
    );
  }
}
