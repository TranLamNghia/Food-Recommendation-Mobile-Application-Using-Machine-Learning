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
import '../../data/api/admin_api.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';
import 'admin_list_controls.dart';

const _stageLabels = <String, String>{
  'cold': 'Giai đoạn 0',
  'content': 'Giai đoạn 1',
  'hybrid': 'Chuyển tiếp',
  'ml': 'Giai đoạn 2',
};

class AdminUsersView extends StatefulWidget {
  const AdminUsersView({super.key});

  @override
  State<AdminUsersView> createState() => _AdminUsersViewState();
}

class _AdminUsersViewState extends State<AdminUsersView> {
  final _search = TextEditingController();
  String? _role;
  bool? _isActive;

  /// Counts the requests, so a slow answer to an earlier filter cannot
  /// overwrite the answer to the one on screen.
  int _asked = 0;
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

  Future<void> _load({int page = 1}) async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    final asked = ++_asked;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final q = _search.text.trim();
      final result = await api.users(
        query: q.isEmpty ? null : q,
        role: _role,
        isActive: _isActive,
        page: page,
        pageSize: adminPageSize,
      );
      if (!mounted || asked != _asked) return;
      if (result.items.isEmpty && result.totalPages > 0) {
        return await _load(page: result.totalPages);
      }
      setState(() {
        _page = result;
        _loading = false;
      });
    } on ApiFailure catch (failure) {
      if (!mounted || asked != _asked) return;
      setState(() {
        _error = failure;
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final page = _page;
    return Padding(
      padding: const EdgeInsets.fromLTRB(28, 0, 28, 24),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 12,
            runSpacing: 10,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              AdminSearchBox(
                controller: _search,
                hint: 'Tìm theo email hoặc tên',
                onSearch: _load,
              ),
              AdminFilter<String>(
                value: _role,
                allLabel: 'Mọi vai trò',
                options: const {'user': 'Người dùng', 'admin': 'Quản trị viên'},
                onChanged: (v) {
                  _role = v;
                  _load();
                },
              ),
              AdminFilter<bool>(
                value: _isActive,
                allLabel: 'Mọi trạng thái',
                options: const {true: 'Đang hoạt động', false: 'Đã khóa'},
                onChanged: (v) {
                  _isActive = v;
                  _load();
                },
              ),
              if (page != null && !_loading)
                Text(
                  '${page.totalItems} tài khoản',
                  style: const TextStyle(
                    fontSize: 13.5,
                    color: AppColors.textSecondary,
                  ),
                ),
            ],
          ),
          const SizedBox(height: 16),
          Expanded(
            child: switch ((_loading, _error, page)) {
              (true, _, _) => const Center(child: CircularProgressIndicator()),
              (_, final ApiFailure f, _) => _Failed(failure: f, onRetry: _load),
              (_, _, final AdminPage<AdminUser> p) when p.items.isEmpty =>
                const Center(
                  child: Text(
                    'Không tài khoản nào khớp.',
                    style: TextStyle(
                      fontSize: 14.5,
                      color: AppColors.textSecondary,
                    ),
                  ),
                ),
              (_, _, final AdminPage<AdminUser> p) => _UserTable(
                users: p.items,
                onChanged: () => _load(page: p.page),
              ),
              _ => const SizedBox.shrink(),
            },
          ),
          if (page != null && page.items.isNotEmpty && !_loading)
            AdminPager(page: page, onGo: (n) => _load(page: n)),
        ],
      ),
    );
  }
}

/// The accounts as a table.
///
/// A table and not a list of cards because every column here is the same
/// question asked of every row — who, what role, active, how far along —
/// and that is what a column is for: the eye runs down it and finds the
/// odd one out. A card list makes the reader compare paragraphs.
///
/// Horizontally scrollable rather than squeezed: seven columns at a narrow
/// window would either clip the email or wrap every cell to three lines.
class _UserTable extends StatelessWidget {
  const _UserTable({required this.users, required this.onChanged});

  final List<AdminUser> users;
  final VoidCallback onChanged;

  @override
  Widget build(BuildContext context) {
    return SingleChildScrollView(
      child: Container(
        decoration: BoxDecoration(
          color: AppColors.surface,
          borderRadius: BorderRadius.circular(16),
          border: Border.all(color: AppColors.border),
        ),
        clipBehavior: Clip.antiAlias,
        child: SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: DataTable(
            headingTextStyle: const TextStyle(
              fontSize: 12.5,
              color: AppColors.textSecondary,
              fontVariations: [FontVariation('wght', 700)],
            ),
            dataTextStyle: const TextStyle(
              fontSize: 13.5,
              color: AppColors.textPrimary,
            ),
            columnSpacing: 28,
            columns: const [
              DataColumn(label: Text('EMAIL')),
              DataColumn(label: Text('TÊN')),
              DataColumn(label: Text('VAI TRÒ')),
              DataColumn(label: Text('TRẠNG THÁI')),
              DataColumn(label: Text('GIAI ĐOẠN')),
              DataColumn(label: Text('TÍN HIỆU'), numeric: true),
              DataColumn(label: Text('')),
            ],
            rows: [
              for (final user in users)
                DataRow(
                  cells: [
                    DataCell(Text(user.email)),
                    DataCell(Text(user.displayName)),
                    DataCell(
                      user.isAdmin
                          ? const _Chip(text: 'Quản trị viên')
                          : const Text('Người dùng'),
                    ),
                    DataCell(
                      user.isActive
                          ? const Text('Đang hoạt động')
                          : const _Chip(text: 'Đã khóa', alert: true),
                    ),
                    // `null` is not `cold`: nothing has been measured.
                    // Collapsing the two would read as "stage 0" for an
                    // account that has never been near the model.
                    DataCell(
                      Text(
                        switch (user.stage) {
                          null => 'Chưa có hồ sơ sở thích',
                          final s => _stageLabels[s] ?? s,
                        },
                        style: TextStyle(
                          fontSize: 13.5,
                          color: user.stage == null
                              ? AppColors.textTertiary
                              : AppColors.textPrimary,
                        ),
                      ),
                    ),
                    DataCell(Text(user.nSignals?.toString() ?? '—')),
                    DataCell(_LockButton(user: user, onChanged: onChanged)),
                  ],
                ),
            ],
          ),
        ),
      ),
    );
  }
}

class _LockButton extends StatelessWidget {
  const _LockButton({required this.user, required this.onChanged});

  final AdminUser user;
  final VoidCallback onChanged;

  @override
  Widget build(BuildContext context) => TextButton(
    onPressed: () => _toggle(context, user, onChanged),
    child: Text(user.isActive ? 'Khóa' : 'Mở khóa'),
  );
}

Future<void> _toggle(
  BuildContext context,
  AdminUser user,
  VoidCallback onChanged,
) async {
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
    // The one worth its own sentence: an administrator locking the account
    // they are signed in with. The row stays as it was and the way out is
    // named, rather than a generic refusal.
    messenger.showSnackBar(
      SnackBar(
        content: Text(
          failure.code == 'SELF_LOCK_FORBIDDEN'
              ? 'Không tự khóa tài khoản đang đăng nhập được. Nhờ một quản '
                    'trị viên khác làm việc đó.'
              : failure.message,
        ),
      ),
    );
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
