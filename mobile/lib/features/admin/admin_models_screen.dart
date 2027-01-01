// ONLINE ONLY: §7.11.10 and §7.11.11 — rebuild the training set, then fit
// a model to it.
//
// Both endpoints existed on the backend with nothing in the console able to
// call them, so the only way to retrain was `curl` with an admin token.
//
// **Two rules decide how this screen is laid out, and neither is cosmetic.**
//
// 1. ORDER. Training fits a model to a `dataset_version` that already
//    exists. Run it alone and it refits the same frozen rows: every rating
//    collected since the last build stays invisible, the run costs the
//    same, and nothing anywhere reports that nothing was learned. So the
//    build card comes first, and the train card is filled in from what the
//    build answered.
//
// 2. THERE IS NO PROGRESS TO SHOW. Both answer `202` and work on a
//    background thread, and the API has no endpoint to ask how a job is
//    getting on. A spinner here would be a lie — it would spin on nothing
//    and stop on nothing. The screen reports what was accepted and says
//    plainly that finishing is not visible from here.
//
// The ML service holds ONE lock across both jobs, so starting the second
// before the first finishes answers `409`. That is not a bug to hide; it
// is the only signal this screen has that work is still running, so the
// message for it says so.

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../core/widgets/app_card.dart';
import '../../data/api/admin_api.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';

const _algorithms = <String, String>{
  'gradient_boosting': 'Gradient boosting',
  'random_forest': 'Random forest',
  'logistic_regression': 'Hồi quy logistic',
};

const _pools = <String, String>{
  'catalogue': 'Cả danh mục',
  'shown': 'Chỉ món đã hiện',
};

class AdminModelsView extends StatefulWidget {
  const AdminModelsView({super.key});

  @override
  State<AdminModelsView> createState() => _AdminModelsViewState();
}

class _AdminModelsViewState extends State<AdminModelsView> {
  final _version = TextEditingController();
  final _ratio = TextEditingController(text: '0.5');
  final _folds = TextEditingController(text: '5');
  final _seed = TextEditingController(text: '42');
  String _pool = 'catalogue';

  final _datasetVersion = TextEditingController();
  String _algorithm = 'gradient_boosting';
  bool _activate = false;

  MlJob? _built;
  MlJob? _trained;
  ApiFailure? _buildError;
  ApiFailure? _trainError;
  bool _building = false;
  bool _training = false;

  @override
  void dispose() {
    for (final c in [_version, _ratio, _folds, _seed, _datasetVersion]) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _build() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    setState(() {
      _building = true;
      _buildError = null;
    });
    try {
      final job = await api.buildDataset(
        version: _version.text.trim().isEmpty ? null : _version.text.trim(),
        negativeRatio: double.tryParse(_ratio.text.trim()),
        negativePool: _pool,
        folds: int.tryParse(_folds.text.trim()),
        seed: int.tryParse(_seed.text.trim()),
      );
      if (!mounted) return;
      setState(() {
        _built = job;
        // The version the next step needs, carried across so nobody has to
        // copy it by hand — and so nobody trains the wrong one.
        _datasetVersion.text = job.datasetVersion ?? '';
      });
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _buildError = failure);
    } finally {
      if (mounted) setState(() => _building = false);
    }
  }

  Future<void> _train() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    final version = _datasetVersion.text.trim();
    if (version.isEmpty) return;
    setState(() {
      _training = true;
      _trainError = null;
    });
    try {
      final job = await api.trainModel(
        datasetVersion: version,
        algorithm: _algorithm,
        activate: _activate,
      );
      if (mounted) setState(() => _trained = job);
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _trainError = failure);
    } finally {
      if (mounted) setState(() => _training = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListView(
      padding: const EdgeInsets.fromLTRB(20, 20, 20, 40),
      children: [
        const _OrderNote(),
        const SizedBox(height: 16),
        AppCard(
          title: 'Bước 1 · Dựng lại tập huấn luyện',
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text(
                'Đọc lại toàn bộ tín hiệu đang có — đánh giá, vuốt khảo sát, '
                'nhật ký, thực đơn — rồi ghi một dataset_version mới.',
                style: TextStyle(color: AppColors.textSecondary),
              ),
              const SizedBox(height: 16),
              _Field(
                label: 'Phiên bản',
                hint: 'để trống cho máy tự đặt',
                controller: _version,
                help: 'Tối đa 15 ký tự: tên mô hình sinh ra từ nó còn phải '
                    'vừa một cột rộng 20. Để trống là cách dùng đúng cho '
                    'lịch chạy tự động.',
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: _Field(
                      label: 'Tỷ lệ mẫu âm',
                      controller: _ratio,
                      help: 'Từ 0 đến 10.',
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: _Field(
                      label: 'Số fold',
                      controller: _folds,
                      help: 'Từ 2 đến 20.',
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(child: _Field(label: 'Seed', controller: _seed)),
                ],
              ),
              const SizedBox(height: 12),
              _Choice(
                label: 'Nguồn mẫu âm',
                options: _pools,
                value: _pool,
                onChanged: (v) => setState(() => _pool = v),
              ),
              const SizedBox(height: 18),
              FilledButton(
                onPressed: _building ? null : _build,
                child: Text(_building ? 'Đang gửi…' : 'Dựng lại tập huấn luyện'),
              ),
              if (_buildError case final ApiFailure f) _Problem(failure: f),
              if (_built case final MlJob job)
                _Queued(
                  job: job,
                  extra: 'dataset_version: ${job.datasetVersion}',
                ),
            ],
          ),
        ),
        const SizedBox(height: 16),
        AppCard(
          title: 'Bước 2 · Huấn luyện mô hình',
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Text(
                'Khớp mô hình vào một tập huấn luyện ĐÃ CÓ. Chạy bước này '
                'trước khi bước 1 xong thì nó khớp lại đúng bộ dữ liệu cũ, '
                'và không chỗ nào báo rằng chẳng học được gì thêm.',
                style: TextStyle(color: AppColors.textSecondary),
              ),
              const SizedBox(height: 16),
              _Field(
                label: 'Phiên bản tập huấn luyện',
                controller: _datasetVersion,
                help: 'Bắt buộc, cố ý không có mặc định. Bước 1 điền sẵn ô '
                    'này khi nó trả lời.',
              ),
              const SizedBox(height: 12),
              _Choice(
                label: 'Thuật toán',
                options: _algorithms,
                value: _algorithm,
                onChanged: (v) => setState(() => _algorithm = v),
              ),
              const SizedBox(height: 4),
              // A plain Switch, not a SwitchListTile: the tile paints its
              // background on the nearest Material ancestor, and AppCard is
              // a decorated Container, so Flutter asserts that the ink and
              // the background would be invisible.
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Switch(
                    value: _activate,
                    onChanged: (v) => setState(() => _activate = v),
                  ),
                  const SizedBox(width: 12),
                  const Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        SizedBox(height: 8),
                        Text('Kích hoạt ngay sau khi huấn luyện xong'),
                        SizedBox(height: 2),
                        Text(
                          'Bật là mô hình mới phục vụ gợi ý cho mọi người. Tắt '
                          'thì nó chỉ được lưu lại để xem số liệu trước.',
                          style: TextStyle(
                            fontSize: 12.5,
                            color: AppColors.textSecondary,
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              ListenableBuilder(
                listenable: _datasetVersion,
                builder: (context, _) => FilledButton(
                  onPressed:
                      _training || _datasetVersion.text.trim().isEmpty
                      ? null
                      : _train,
                  child: Text(_training ? 'Đang gửi…' : 'Huấn luyện mô hình'),
                ),
              ),
              if (_trainError case final ApiFailure f) _Problem(failure: f),
              if (_trained case final MlJob job) _Queued(job: job),
            ],
          ),
        ),
      ],
    );
  }
}

/// The two rules that make this screen two steps instead of two buttons.
class _OrderNote extends StatelessWidget {
  const _OrderNote();

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.fromLTRB(18, 16, 18, 16),
      decoration: BoxDecoration(
        color: AppColors.accentSoft,
        borderRadius: BorderRadius.circular(20),
      ),
      child: const Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            'Dựng trước, đợi xong, rồi mới huấn luyện',
            style: TextStyle(fontWeight: FontWeight.w600),
          ),
          SizedBox(height: 6),
          Text(
            'Hai việc này chạy nền và dùng CHUNG một khóa, nên bấm bước 2 '
            'khi bước 1 chưa xong sẽ bị từ chối. Máy chủ không có chỗ hỏi '
            'job đã xong chưa, nên màn này không hiện tiến độ được: nó chỉ '
            'báo yêu cầu đã được nhận.',
            style: TextStyle(color: AppColors.textSecondary, height: 1.35),
          ),
        ],
      ),
    );
  }
}

/// What came back from a `202`. Deliberately not a progress indicator.
class _Queued extends StatelessWidget {
  const _Queued({required this.job, this.extra});

  final MlJob job;
  final String? extra;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(top: 14),
      child: Container(
        width: double.infinity,
        padding: const EdgeInsets.all(14),
        decoration: BoxDecoration(
          color: AppColors.surfaceMuted,
          borderRadius: BorderRadius.circular(16),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'Đã nhận — ${job.status}',
              style: const TextStyle(fontWeight: FontWeight.w600),
            ),
            const SizedBox(height: 4),
            Text('job: ${job.jobId}'),
            if (extra != null) Text(extra!),
            Text('bắt đầu: ${job.startedAt}'),
            const SizedBox(height: 6),
            const Text(
              'Chạy nền. Kết quả xem ở nhật ký máy chủ hoặc bảng ml_models.',
              style: TextStyle(color: AppColors.textSecondary),
            ),
          ],
        ),
      ),
    );
  }
}

class _Problem extends StatelessWidget {
  const _Problem({required this.failure});

  final ApiFailure failure;

  @override
  Widget build(BuildContext context) {
    // 409 is the one failure with a specific meaning here: the shared lock
    // is held, so the other job has not finished.
    final busy = failure.status == 409;
    return Padding(
      padding: const EdgeInsets.only(top: 14),
      child: Text(
        busy
            ? 'Đang có một việc chạy dở trên dịch vụ ML. Đợi nó xong rồi '
                  'thử lại — hai việc dùng chung một khóa.'
            : failure.message,
        style: const TextStyle(color: AppColors.danger),
      ),
    );
  }
}

class _Field extends StatelessWidget {
  const _Field({
    required this.label,
    required this.controller,
    this.hint,
    this.help,
  });

  final String label;
  final TextEditingController controller;
  final String? hint;
  final String? help;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        TextField(
          controller: controller,
          decoration: InputDecoration(labelText: label, hintText: hint),
        ),
        if (help != null)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: Text(
              help!,
              style: const TextStyle(
                fontSize: 12.5,
                color: AppColors.textSecondary,
              ),
            ),
          ),
      ],
    );
  }
}

class _Choice extends StatelessWidget {
  const _Choice({
    required this.label,
    required this.options,
    required this.value,
    required this.onChanged,
  });

  final String label;
  final Map<String, String> options;
  final String value;
  final ValueChanged<String> onChanged;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          label,
          style: const TextStyle(
            fontSize: 12.5,
            color: AppColors.textSecondary,
          ),
        ),
        const SizedBox(height: 8),
        Wrap(
          spacing: 8,
          children: [
            for (final entry in options.entries)
              ChoiceChip(
                label: Text(entry.value),
                selected: entry.key == value,
                onSelected: (_) => onChanged(entry.key),
              ),
          ],
        ),
      ],
    );
  }
}
