/// Where a finished assistant command points — mục E.2 của
/// `docs/VOICE_AGENT_FUNCTIONS.md`.
///
/// Trợ lý trả lời bằng một câu, và câu đó thường nói về một thứ người dùng
/// đang muốn nhìn: bữa vừa được đánh giá, thực đơn của ngày nào đó. Trước
/// đây sheet đóng lại là hết; người dùng phải tự đi tìm.
///
/// Lớp này là **đích đến**, không phải lệnh điều hướng: nó chỉ nói màn nào,
/// ngày nào, món nào. Ai đọc nó quyết định có đi hay không — và hiện tại
/// người quyết định là người dùng, qua một cái nút, chứ không phải app tự
/// nhảy. Lý do nằm ở chỗ đầu vào là giọng nói: một câu bị nghe sai mà tự
/// nhảy màn thì người dùng bị kéo tới nơi họ không định tới, và còn chưa
/// kịp đọc dòng chữ "nghe được" để biết vì sao.
library;

/// Màn hình trong [HomeShell] mà một đích đến trỏ về.
///
/// Chỉ hai màn, vì chỉ hai màn có thứ để trỏ tới: thực đơn có món của ngày,
/// nhật ký có món đã ăn. Tiến trình và Tôi không gắn với một món hay một
/// ngày cụ thể nào.
enum AssistantScreen {
  /// Tab Thực đơn — `DailyPlanScreen`, cũng là nơi có thẻ hạn mức ngày.
  plan,

  /// Tab Nhật ký — `DiaryScreen`, cũng là **giao diện đánh giá**: sao nằm
  /// trên từng dòng món đã ăn.
  diary,
}

/// Một chỗ cụ thể trong app, đủ để mở ra và cuộn tới.
class AssistantDestination {
  const AssistantDestination({
    required this.screen,
    required this.date,
    required this.label,
    this.foodId,
  });

  final AssistantScreen screen;

  /// Ngày cần mở, đã cắt về 0 giờ.
  final DateTime date;

  /// Món cần cuộn tới và làm nổi, khi câu trả lời nói về đúng một món.
  /// `null` nghĩa là chỉ mở đúng ngày, không nhắm món nào.
  final String? foodId;

  /// Chữ trên nút. Viết sẵn ở đây thay vì ở sheet, để chỗ nào quyết định
  /// đích đến thì chỗ đó đặt tên cho nó.
  final String label;

  /// Đích đến cho một lượt trợ lý đã xong, hoặc `null` khi câu trả lời
  /// không trỏ về đâu cả.
  ///
  /// [intent] là tên function backend đã chọn. [ratedOn] và [ratedFoodId]
  /// đến từ bước xác nhận chứ không từ câu trả lời cuối: `rating` trong
  /// response mang `foodId` nhưng **không** mang ngày của bữa, còn
  /// `confirmation` thì mang cả hai — nên người gọi giữ lại chúng qua bước
  /// bấm nút xác nhận.
  static AssistantDestination? of({
    required String? intent,
    DateTime? planDate,
    DateTime? ratedOn,
    String? ratedFoodId,
  }) {
    switch (intent) {
      // Đánh giá xong thì dòng món nằm trong nhật ký, và nhật ký chính là
      // giao diện đánh giá — mở tới đó là người dùng thấy ngay số sao vừa
      // chấm nằm trên đúng dòng của nó.
      case 'rate_food':
        if (ratedOn == null) return null;
        return AssistantDestination(
          screen: AssistantScreen.diary,
          date: _dateOnly(ratedOn),
          foodId: ratedFoodId,
          label: 'Mở nhật ký',
        );

      // "Hôm nay ăn gì", "xem hạn mức ngày" — cả hai đều kết thúc ở thực
      // đơn, vì thẻ hạn mức ngày nằm trên chính màn đó.
      case 'get_recommendations':
        if (planDate == null) return null;
        return AssistantDestination(
          screen: AssistantScreen.plan,
          date: _dateOnly(planDate),
          label: 'Mở thực đơn',
        );

      // `get_recent_meals` cố ý KHÔNG có ở đây. Nó trả về một khoảng ngày
      // ("mấy hôm nay tôi ăn gì"), mà nhật ký mở được đúng một ngày — chọn
      // bừa một ngày trong khoảng là đoán hộ người dùng. Khi nào nhật ký
      // nhận được một khoảng thì thêm vào.
      default:
        return null;
    }
  }

  static DateTime _dateOnly(DateTime d) => DateTime(d.year, d.month, d.day);

  @override
  bool operator ==(Object other) =>
      other is AssistantDestination &&
      other.screen == screen &&
      other.date == date &&
      other.foodId == foodId &&
      other.label == label;

  @override
  int get hashCode => Object.hash(screen, date, foodId, label);

  @override
  String toString() =>
      'AssistantDestination($screen, ${date.toIso8601String().substring(0, 10)}'
      '${foodId == null ? '' : ', $foodId'})';
}
