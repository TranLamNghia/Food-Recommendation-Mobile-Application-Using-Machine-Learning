// The frame the administration front end lives in: sign in, a rail down the
// left, and one view at a time on the right.
//
// Three states, and they are genuinely different answers:
//
//   not signed in   → a sign-in card
//   signed in, user → refused, with the reason said plainly
//   signed in, admin→ the console
//
// The middle one matters. An ordinary account reaching this address is not
// an error to hide: it is someone who typed the wrong URL or whose role was
// taken away, and both deserve a sentence rather than a blank page. The
// refusal costs nothing either way — every §7.11 endpoint checks the token's
// own claim, so this screen is a courtesy, not a gate.

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';
import 'admin_foods_screen.dart';
import 'admin_models_screen.dart';
import 'admin_rules_screen.dart';
import 'admin_stats_screen.dart';
import 'admin_users_screen.dart';

/// Below this the rail folds into a drawer. A console is a desktop thing,
/// but a narrow window should still work rather than overflow.
const _wideBreakpoint = 900.0;

class AdminShell extends StatefulWidget {
  const AdminShell({super.key});

  @override
  State<AdminShell> createState() => _AdminShellState();
}

class _AdminShellState extends State<AdminShell> {
  int _index = 0;

  static const _destinations = <({IconData icon, String label})>[
    (icon: Icons.insights_outlined, label: 'Số liệu'),
    (icon: Icons.restaurant_menu_outlined, label: 'Danh mục món'),
    (icon: Icons.group_outlined, label: 'Tài khoản'),
    (icon: Icons.medical_information_outlined, label: 'Bệnh lý'),
    (icon: Icons.model_training_outlined, label: 'Mô hình'),
  ];

  Widget _view(int index) => switch (index) {
    0 => const AdminStatsView(),
    1 => const AdminFoodsView(),
    2 => const AdminUsersView(),
    3 => const AdminRulesView(),
    _ => const AdminModelsView(),
  };

  @override
  Widget build(BuildContext context) {
    final session = SessionScope.of(context);

    if (!session.isSignedIn) return const _SignIn();
    if (!session.isAdmin) return const _Refused();

    final wide = MediaQuery.of(context).size.width >= _wideBreakpoint;
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: wide
          ? null
          : AppBar(
              backgroundColor: AppColors.surface,
              title: Text(_destinations[_index].label),
            ),
      drawer: wide
          ? null
          : _Drawer(
              index: _index,
              destinations: _destinations,
              onSelected: (i) {
                setState(() => _index = i);
                Navigator.of(context).pop();
              },
            ),
      body: SafeArea(
        child: Row(
          children: [
            if (wide)
              _Rail(
                index: _index,
                destinations: _destinations,
                onSelected: (i) => setState(() => _index = i),
              ),
            Expanded(
              child: Column(
                children: [
                  if (wide) _TopBar(title: _destinations[_index].label),
                  Expanded(
                    // A console on a 2560 px monitor should not stretch a
                    // table of seven columns across the whole glass. The
                    // content keeps a readable width and centres.
                    child: Center(
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 1180),
                        child: _view(_index),
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _Rail extends StatelessWidget {
  const _Rail({
    required this.index,
    required this.destinations,
    required this.onSelected,
  });

  final int index;
  final List<({IconData icon, String label})> destinations;
  final ValueChanged<int> onSelected;

  @override
  Widget build(BuildContext context) {
    final session = SessionScope.of(context);
    return Container(
      width: 232,
      decoration: const BoxDecoration(
        color: AppColors.surface,
        border: Border(right: BorderSide(color: AppColors.border)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Padding(
            padding: EdgeInsets.fromLTRB(20, 24, 20, 6),
            child: Text(
              'Quản trị',
              style: TextStyle(
                fontSize: 19,
                color: AppColors.textPrimary,
                fontVariations: [FontVariation('wght', 800)],
              ),
            ),
          ),
          Padding(
            padding: const EdgeInsets.fromLTRB(20, 0, 20, 18),
            child: Text(
              session.accountEmail ?? '',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(
                fontSize: 12.5,
                color: AppColors.textTertiary,
              ),
            ),
          ),
          for (var i = 0; i < destinations.length; i++)
            _RailItem(
              icon: destinations[i].icon,
              label: destinations[i].label,
              selected: i == index,
              onTap: () => onSelected(i),
            ),
          const Spacer(),
          Padding(
            padding: const EdgeInsets.fromLTRB(12, 0, 12, 16),
            child: _RailItem(
              icon: Icons.logout_rounded,
              label: 'Đăng xuất',
              selected: false,
              onTap: session.signOut,
            ),
          ),
        ],
      ),
    );
  }
}

class _RailItem extends StatelessWidget {
  const _RailItem({
    required this.icon,
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final IconData icon;
  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 2),
    child: Material(
      color: selected ? AppColors.surfaceMuted : Colors.transparent,
      borderRadius: BorderRadius.circular(12),
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(12),
        child: Padding(
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 12),
          child: Row(
            children: [
              Icon(
                icon,
                size: 20,
                color: selected
                    ? AppColors.textPrimary
                    : AppColors.textSecondary,
              ),
              const SizedBox(width: 12),
              Expanded(
                child: Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 14,
                    color: selected
                        ? AppColors.textPrimary
                        : AppColors.textSecondary,
                    fontVariations: [
                      FontVariation('wght', selected ? 700 : 500),
                    ],
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

class _Drawer extends StatelessWidget {
  const _Drawer({
    required this.index,
    required this.destinations,
    required this.onSelected,
  });

  final int index;
  final List<({IconData icon, String label})> destinations;
  final ValueChanged<int> onSelected;

  @override
  Widget build(BuildContext context) => Drawer(
    backgroundColor: AppColors.surface,
    child: SafeArea(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Padding(
            padding: EdgeInsets.fromLTRB(20, 24, 20, 18),
            child: Text(
              'Quản trị',
              style: TextStyle(
                fontSize: 19,
                fontVariations: [FontVariation('wght', 800)],
              ),
            ),
          ),
          for (var i = 0; i < destinations.length; i++)
            _RailItem(
              icon: destinations[i].icon,
              label: destinations[i].label,
              selected: i == index,
              onTap: () => onSelected(i),
            ),
        ],
      ),
    ),
  );
}

class _TopBar extends StatelessWidget {
  const _TopBar({required this.title});

  final String title;

  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.fromLTRB(28, 22, 28, 18),
    child: Align(
      alignment: Alignment.centerLeft,
      child: Text(
        title,
        style: const TextStyle(
          fontSize: 24,
          color: AppColors.textPrimary,
          fontVariations: [FontVariation('wght', 800)],
        ),
      ),
    ),
  );
}

/// Signing in to the console.
///
/// Its own card rather than the app's welcome flow: there is no registering
/// here, no survey, nowhere else to go. An administrator either has an
/// account already or has no business on this page.
class _SignIn extends StatefulWidget {
  const _SignIn();

  @override
  State<_SignIn> createState() => _SignInState();
}

class _SignInState extends State<_SignIn> {
  final _email = TextEditingController();
  final _password = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final session = SessionScope.of(context);
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await session.logIn(email: _email.text.trim(), password: _password.text);
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _error = failure.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: AppColors.background,
      body: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(24),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 400),
            child: Container(
              padding: const EdgeInsets.all(28),
              decoration: BoxDecoration(
                color: AppColors.surface,
                borderRadius: BorderRadius.circular(20),
                border: Border.all(color: AppColors.border),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: [
                  const Text(
                    'Trang quản trị',
                    style: TextStyle(
                      fontSize: 22,
                      color: AppColors.textPrimary,
                      fontVariations: [FontVariation('wght', 800)],
                    ),
                  ),
                  const SizedBox(height: 6),
                  const Text(
                    'Chỉ dành cho tài khoản có vai trò quản trị.',
                    style: TextStyle(
                      fontSize: 13.5,
                      color: AppColors.textSecondary,
                    ),
                  ),
                  const SizedBox(height: 22),
                  TextField(
                    controller: _email,
                    autofillHints: const [AutofillHints.username],
                    keyboardType: TextInputType.emailAddress,
                    decoration: const InputDecoration(
                      labelText: 'Email',
                      border: OutlineInputBorder(),
                    ),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: _password,
                    obscureText: true,
                    autofillHints: const [AutofillHints.password],
                    onSubmitted: (_) => _submit(),
                    decoration: const InputDecoration(
                      labelText: 'Mật khẩu',
                      border: OutlineInputBorder(),
                    ),
                  ),
                  if (_error != null) ...[
                    const SizedBox(height: 14),
                    Text(
                      _error!,
                      style: const TextStyle(
                        fontSize: 13,
                        height: 1.4,
                        color: AppColors.dislike,
                      ),
                    ),
                  ],
                  const SizedBox(height: 20),
                  FilledButton(
                    onPressed: _busy ? null : _submit,
                    child: Text(_busy ? 'Đang vào…' : 'Đăng nhập'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// Signed in, but not an administrator.
class _Refused extends StatelessWidget {
  const _Refused();

  @override
  Widget build(BuildContext context) {
    final session = SessionScope.of(context);
    return Scaffold(
      backgroundColor: AppColors.background,
      body: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 440),
          child: Padding(
            padding: const EdgeInsets.all(32),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                const Icon(
                  Icons.lock_outline_rounded,
                  size: 44,
                  color: AppColors.textSecondary,
                ),
                const SizedBox(height: 16),
                const Text(
                  'Tài khoản này không có quyền quản trị',
                  textAlign: TextAlign.center,
                  style: TextStyle(
                    fontSize: 18,
                    color: AppColors.textPrimary,
                    fontVariations: [FontVariation('wght', 700)],
                  ),
                ),
                const SizedBox(height: 10),
                Text(
                  '${session.accountEmail} đang đăng nhập với vai trò người '
                  'dùng thường. Trang này chỉ mở cho tài khoản được cấp vai '
                  'trò quản trị.',
                  textAlign: TextAlign.center,
                  style: const TextStyle(
                    fontSize: 14,
                    height: 1.5,
                    color: AppColors.textSecondary,
                  ),
                ),
                const SizedBox(height: 22),
                OutlinedButton(
                  onPressed: session.signOut,
                  child: const Text('Đăng nhập tài khoản khác'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
