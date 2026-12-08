// ONLINE ONLY: §7.11.3 and §7.11.4 — the accounts, and locking one.
//
// What this screen deliberately does NOT show: body measurements,
// conditions, diary lines. Whoever manages accounts needs to know who is
// active, not who weighs what — §7.11.3's own note. The server does not send
// those fields, and this screen could not display them if it wanted to.
//
// Locking is a SOFT delete and there is no hard one anywhere in the API.
// Eleven tables reference `users` with `ON DELETE CASCADE`, among them
// `ml_training_samples`: one `DELETE` would pull training rows out of a
// frozen `dataset_version`, leaving `ml_models.n_train` disagreeing with the
// data every figure in chapter 3 rests on.

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../core/widgets/app_card.dart';
import '../../data/api/admin_api.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';

const _stageLabels = <String, String>{
  'cold': 'Giai đoạn 0',
  'content': 'Giai đoạn 1',
  'hybrid': 'Chuyển tiếp',
  'ml': 'Giai đoạn 2',
};

class AdminUsersScreen extends StatefulWidget {
  const AdminUsersScreen({super.key});

  static Future<void> open(BuildContext context) => Navigator.of(context).push(
    MaterialPageRoute<void>(builder: (_) => const AdminUsersScreen()),
  );

  @override
  State<AdminUsersScreen> createState() => _AdminUsersScreenState();
}

class _AdminUsersScreenState extends State<AdminUsersScreen> {
  final _search = TextEditingController();
  AdminPage<AdminUser>? _page;
  ApiFailure? _error;
  bool _loading = true;
  bool _started = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    _load();
  }

  @override
  void dispose() {
    _search.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final q = _search.text.trim();
      final page = await api.users(
        query: q.isEmpty ? null : q,
        pageSize: 50,
      );
      if (mounted) setState(() => _page = page);
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _error = failure);
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final page = _page;
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: AppBar(
        backgroundColor: AppColors.background,
        title: const Text('Tài khoản'),
      ),
      body: SafeArea(
        child: Column(
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 4, 20, 10),
              child: TextField(
                controller: _search,
                onSubmitted: (_) => _load(),
                decoration: InputDecoration(
                  hintText: 'Tìm theo email',
                  prefixIcon: const Icon(Icons.search_rounded),
                  border: const OutlineInputBorder(),
                  suffixIcon: IconButton(
                    icon: const Icon(Icons.arrow_forward_rounded),
                    onPressed: _load,
                  ),
                ),
              ),
            ),
            if (page != null && !_loading)
              Padding(
                padding: const EdgeInsets.fromLTRB(20, 0, 20, 8),
                child: Align(
                  alignment: Alignment.centerLeft,
                  child: Text(
                    '${page.totalItems} tài khoản',
                    style: const TextStyle(
                      fontSize: 13,
                      color: AppColors.textSecondary,
                    ),
                  ),
                ),
              ),
            Expanded(
              child: switch ((_loading, _error, page)) {
                (true, _, _) => const Center(
                  child: CircularProgressIndicator(),
                ),
                (_, final ApiFailure f, _) => _Failed(
                  failure: f,
                  onRetry: _load,
                ),
                (_, _, final AdminPage<AdminUser> p) when p.items.isEmpty =>
                  const Center(
                    child: Padding(
                      padding: EdgeInsets.all(32),
                      child: Text(
                        'Không tài khoản nào khớp.',
                        style: TextStyle(
                          fontSize: 14.5,
                          color: AppColors.textSecondary,
                        ),
                      ),
                    ),
                  ),
                (_, _, final AdminPage<AdminUser> p) => ListView.separated(
                  padding: const EdgeInsets.fromLTRB(20, 0, 20, 28),
                  itemCount: p.items.length,
                  separatorBuilder: (_, _) => const SizedBox(height: 10),
                  itemBuilder: (_, i) => _UserTile(
                    user: p.items[i],
                    onChanged: _load,
                  ),
                ),
                _ => const SizedBox.shrink(),
              },
            ),
          ],
        ),
      ),
    );
  }
}

class _UserTile extends StatelessWidget {
  const _UserTile({required this.user, required this.onChanged});

  final AdminUser user;
  final VoidCallback onChanged;

  @override
  Widget build(BuildContext context) {
    return AppCard(
      padding: const EdgeInsets.fromLTRB(16, 14, 16, 14),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  user.displayName.isEmpty ? user.email : user.displayName,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(
                    fontSize: 15.5,
                    color: AppColors.textPrimary,
                    fontVariations: [FontVariation('wght', 700)],
                  ),
                ),
              ),
              if (user.isAdmin) const _Chip(text: 'Quản trị viên'),
              if (!user.isActive) ...[
                const SizedBox(width: 6),
                const _Chip(text: 'Đã khóa', alert: true),
              ],
            ],
          ),
          const SizedBox(height: 4),
          Text(
            user.email,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(
              fontSize: 13,
              color: AppColors.textSecondary,
            ),
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: Text(
                  // `stage == null` is NOT `cold`. No profile row means
                  // nothing has been measured; `cold` means measured and
                  // carrying no signal, and the two deserve different words.
                  switch (user.stage) {
                    null => 'Chưa có hồ sơ sở thích',
                    final s =>
                      '${_stageLabels[s] ?? s} · ${user.nSignals ?? 0} tín hiệu',
                  },
                  style: const TextStyle(
                    fontSize: 12.5,
                    color: AppColors.textTertiary,
                  ),
                ),
              ),
              TextButton(
                onPressed: () => _toggle(context),
                child: Text(user.isActive ? 'Khóa' : 'Mở khóa'),
              ),
            ],
          ),
        ],
      ),
    );
  }

  Future<void> _toggle(BuildContext context) async {
    final session = SessionScope.of(context);
    final api = session.admin;
    if (api == null) return;

    final messenger = ScaffoldMessenger.of(context);

    String? reason;
    if (user.isActive) {
      reason = await _ReasonDialog.ask(context, email: user.email);
      // Cancelled, or an empty reason: §7.11.4 requires one when locking,
      // and it goes to the log — there is no column for it.
      if (reason == null || reason.trim().isEmpty) return;
    }

    try {
      final result = await api.setActive(
        user.id,
        isActive: !user.isActive,
        reason: reason,
      );
      onChanged();
      messenger.showSnackBar(
        SnackBar(
          content: Text(
            result.user.isActive
                ? 'Đã mở khóa ${result.user.email}.'
                : 'Đã khóa ${result.user.email}. '
                      '${result.sessionsRevoked} phiên đang mở bị thu hồi ngay.',
          ),
        ),
      );
    } on ApiFailure catch (failure) {
      // The one worth its own sentence: an administrator locking the
      // account they are signed in with. The switch stays as it was and
      // the way out is named, rather than a generic refusal.
      messenger.showSnackBar(
        SnackBar(
          content: Text(
            failure.code == 'SELF_LOCK_FORBIDDEN'
                ? 'Không tự khóa tài khoản đang đăng nhập được. Nhờ một '
                      'quản trị viên khác làm việc đó.'
                : failure.message,
          ),
        ),
      );
    }
  }
}

/// §7.11.4 asks for a reason when locking, and it is not decoration: it is
/// the only record of why, since no column holds it.
class _ReasonDialog extends StatefulWidget {
  const _ReasonDialog({required this.email});

  final String email;

  static Future<String?> ask(BuildContext context, {required String email}) =>
      showDialog<String>(
        context: context,
        builder: (_) => _ReasonDialog(email: email),
      );

  @override
  State<_ReasonDialog> createState() => _ReasonDialogState();
}

class _ReasonDialogState extends State<_ReasonDialog> {
  final _controller = TextEditingController();

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('Khóa tài khoản'),
    content: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          'Khóa ${widget.email}. Tài khoản không đăng nhập được nữa và mọi '
          'phiên đang mở bị thu hồi ngay. Dữ liệu giữ nguyên — đây là khóa, '
          'không phải xóa.',
          style: const TextStyle(fontSize: 13.5, height: 1.45),
        ),
        const SizedBox(height: 14),
        TextField(
          controller: _controller,
          autofocus: true,
          decoration: const InputDecoration(
            labelText: 'Lý do',
            helperText: 'Ghi vào nhật ký hệ thống',
            border: OutlineInputBorder(),
          ),
        ),
      ],
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.of(context).pop(),
        child: const Text('Hủy'),
      ),
      FilledButton(
        onPressed: () => Navigator.of(context).pop(_controller.text),
        child: const Text('Khóa'),
      ),
    ],
  );
}

class _Chip extends StatelessWidget {
  const _Chip({required this.text, this.alert = false});

  final String text;
  final bool alert;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
    decoration: BoxDecoration(
      color: alert
          ? AppColors.dislike.withValues(alpha: 0.10)
          : AppColors.surfaceMuted,
      borderRadius: BorderRadius.circular(999),
    ),
    child: Text(
      text,
      style: TextStyle(
        fontSize: 11.5,
        color: alert ? AppColors.dislike : AppColors.textSecondary,
        fontVariations: const [FontVariation('wght', 600)],
      ),
    ),
  );
}

class _Failed extends StatelessWidget {
  const _Failed({required this.failure, required this.onRetry});

  final ApiFailure failure;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(32),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            failure.message,
            textAlign: TextAlign.center,
            style: const TextStyle(
              fontSize: 14.5,
              height: 1.5,
              color: AppColors.textSecondary,
            ),
          ),
          if (failure.isRetryable) ...[
            const SizedBox(height: 18),
            FilledButton(onPressed: onRetry, child: const Text('Thử lại')),
          ],
        ],
      ),
    ),
  );
}
