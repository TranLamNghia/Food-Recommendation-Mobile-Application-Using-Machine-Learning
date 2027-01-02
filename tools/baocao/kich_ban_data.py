# -*- coding: utf-8 -*-
"""Kịch bản 18 use case trong Chương 2, viết gọn để bảng và sơ đồ hoạt động
của một use case nằm vừa một trang.

Nguồn: mã trong backend/ và ml/ (đối chiếu 31/12/2026). Các flowchart FC01–FC18
trong Diagram.mdj là bản thiết kế ban đầu, có bước không còn đúng với mã.

    mã → ([luồng chính], [luồng thay thế và ngoại lệ])
"""

KICH_BAN = {
    "FC01": ([
        "Người dùng nhập tên hiển thị, email, mật khẩu; ứng dụng gọi POST /auth/register.",
        "Kiểm tra email đúng dạng, mật khẩu từ 8 ký tự, có cả chữ và số.",
        "Kiểm tra email chưa có trong bảng users.",
        "Băm mật khẩu bằng BCrypt, thêm dòng users với vai trò “user”.",
        "Phát accessToken, refreshToken và mở màn khai báo sức khỏe.",
    ], [
        "Bước 2 không đạt: báo VALIDATION_FAILED, quay lại bước 1.",
        "Bước 3 trùng email: báo EMAIL_ALREADY_EXISTS, quay lại bước 1.",
    ]),
    "FC02": ([
        "Mở ứng dụng; máy không còn refreshToken dùng được.",
        "Người dùng nhập email và mật khẩu; ứng dụng gọi POST /auth/login.",
        "Đọc users theo email, đối chiếu mật khẩu với password_hash.",
        "Kiểm tra tài khoản đang hoạt động (is_active = 1).",
        "Phát accessToken và refreshToken, gọi GET /auth/me.",
        "Hồ sơ và khảo sát đã đủ: mở thực đơn hôm nay.",
    ], [
        "Máy còn refreshToken hợp lệ: gọi POST /auth/refresh, chuyển tới bước 6; hết hạn thì tiếp tục bước 2.",
        "Bước 3 sai: báo INVALID_CREDENTIALS, quay lại bước 2.",
        "Bước 4 tài khoản bị khóa: báo ACCOUNT_DISABLED, dừng.",
        "Bước 6 còn thiếu: mở phần khai báo hoặc khảo sát; quản trị viên vào trang quản trị.",
    ]),
    "FC03": ([
        "Người dùng nhập email; ứng dụng gọi POST /auth/forgot-password.",
        "Kiểm tra tài khoản đang hoạt động và nhận dưới 3 mã trong 15 phút.",
        "Sinh mã dùng một lần, hạn 15 phút, lưu bản băm vào password_resets.",
        "Gửi mã qua email.",
        "Người dùng nhập mã và mật khẩu mới; gọi POST /auth/reset-password.",
        "Kiểm tra mã còn hạn, chưa dùng; lưu mật khẩu mới, thu hồi mọi phiên cũ.",
        "Mở màn đăng nhập.",
    ], [
        "Bước 2 không đạt: vẫn trả 202 như khi thành công để không lộ email nào có tài khoản, không gửi mã.",
        "Bước 6 mã sai hoặc hết hạn: báo RESET_TOKEN_INVALID, quay lại bước 5 hoặc xin mã mới.",
    ]),
    "FC04": ([
        "Người dùng nhập mật khẩu hiện tại và mật khẩu mới; gọi PUT /auth/password.",
        "Đọc password_hash, đối chiếu mật khẩu hiện tại.",
        "Kiểm tra mật khẩu mới đạt quy tắc và khác mật khẩu cũ.",
        "Băm và lưu mật khẩu mới vào users.",
        "Thu hồi mọi refreshToken của tài khoản.",
        "Báo thành công và yêu cầu đăng nhập lại.",
    ], [
        "Bước 2 sai: báo INVALID_CREDENTIALS, quay lại bước 1.",
        "Bước 3 không đạt: báo VALIDATION_FAILED, quay lại bước 1.",
    ]),
    "FC05": ([
        "Tải từ điển bệnh lý bằng GET /conditions.",
        "Người dùng nhập giới tính, năm sinh, chiều cao, cân nặng, mục tiêu, mức vận động; chọn bệnh lý, dị ứng, chế độ ăn.",
        "Gọi PUT /profile; kiểm tra chiều cao 50–250 cm, cân nặng 20–300 kg.",
        "Tính BMI, BMR, TDEE và năng lượng mục tiêu; lưu health_profiles, body_logs.",
        "Gọi PUT /profile/conditions, thay toàn bộ user_conditions trong một giao dịch.",
        "Hiển thị hạn mức, chuyển sang khảo sát khẩu vị.",
    ], [
        "Bước 3 không đạt: báo VALIDATION_FAILED, quay lại bước 2.",
    ]),
    "FC06": ([
        "Gọi GET /onboarding/survey; kiểm tra đã có hồ sơ và chưa làm khảo sát.",
        "Lọc món theo bệnh lý, dị ứng, chế độ ăn (Bộ lọc F1).",
        "Chọn 30 món đại diện, phủ các nhóm món.",
        "Người dùng vuốt từng món: thích, không thích, bình thường, chưa từng ăn.",
        "Gọi POST /onboarding/survey; kiểm tra có ít nhất 20 lượt có ý kiến.",
        "Lưu interactions, dựng vector sở thích 20 chiều vào user_preference_profiles.",
        "Ghi thời điểm hoàn tất và hiển thị gu ăn.",
    ], [
        "Bước 1 không đạt: báo ONBOARDING_ALREADY_COMPLETED hoặc PROFILE_REQUIRED, dừng.",
        "Bước 5 chưa đủ: báo ONBOARDING_INSUFFICIENT, quay lại bước 4.",
    ]),
    "FC07": ([
        "Gọi GET /meal-plans?date=…, tìm meal_plans của ngày đã chọn.",
        "Chưa có thì kiểm tra hồ sơ sức khỏe rồi sinh thực đơn.",
        "Tính năng lượng mục tiêu và chia theo bốn bữa.",
        "Loại món vi phạm ràng buộc cứng (Bộ lọc F1).",
        "Chấm điểm các món còn lại theo giai đoạn của người dùng.",
        "Ghép món bằng tham lam và tìm kiếm cục bộ, kiểm các ngưỡng theo ngày.",
        "Lưu meal_plans, meal_plan_items; hiển thị thực đơn và hạn mức.",
    ], [
        "Bước 1 đã có thực đơn: hiển thị ngay, dừng.",
        "Bước 2 chưa có hồ sơ: báo PROFILE_REQUIRED, dừng.",
        "Bước 6 không đủ món: báo NO_FEASIBLE_PLAN, dừng; còn ngưỡng chưa đạt thì vẫn trả thực đơn kèm cảnh báo.",
    ]),
    "FC08": ([
        "Người dùng chọn “Đổi món khác”; gọi GET /meal-plan-items/{id}/alternatives.",
        "Kiểm tra món thuộc thực đơn của chính người gọi.",
        "Lấy các món đã qua Bộ lọc F1, cùng vai trò, chưa có trong ngày.",
        "Xếp theo điểm sở thích, mặc định trả 5 món kèm chênh lệch năng lượng.",
        "Người dùng chọn một món; gọi PUT /meal-plan-items/{id}/replace.",
        "Kiểm tra lại món mới, ghi món thay thế và tính lại năng lượng ngày.",
        "Hiển thị thực đơn đã đổi.",
    ], [
        "Bước 2 không phải của mình: từ chối yêu cầu, dừng.",
        "Bước 5 không ưng món nào: tìm món khác theo tên hoặc giữ nguyên.",
        "Bước 6 món không phù hợp: báo VALIDATION_FAILED, quay lại bước 5.",
    ]),
    "FC09": ([
        "Người dùng chọn một món; gọi GET /foods/{id}.",
        "Đọc foods, chỉ lấy món chung hoặc món của chính người gọi.",
        "Đọc food_nutrition, food_tags và đánh giá đã có.",
        "Đối chiếu món với các quy tắc của bệnh lý, dị ứng đã khai.",
        "Hiển thị dinh dưỡng, nhãn và cảnh báo; chất khuyết ghi “chưa có số liệu”.",
    ], [
        "Bước 2 không thấy món hoặc là món riêng của người khác: báo NOT_FOUND, dừng.",
    ]),
    "FC10": ([
        "Người dùng mở nhật ký, chọn số sao cho món đã ăn; gọi POST /feedbacks.",
        "Kiểm tra số sao từ 1 đến 5.",
        "Kiểm tra món đã có trong thực đơn và trong nhật ký của người gọi.",
        "Thêm một dòng feedbacks; mỗi lần đánh giá là một dòng mới.",
        "Dựng lại hồ sơ sở thích và cập nhật giai đoạn gợi ý.",
        "Hiển thị số sao đã lưu.",
    ], [
        "Bước 2 không đạt: báo VALIDATION_FAILED, quay lại bước 1.",
        "Bước 3 chưa đủ: báo FEEDBACK_NOT_ALLOWED, dừng.",
    ]),
    "FC11": ([
        "Mở nhật ký theo ngày bằng GET /food-diary?date=….",
        "Người dùng tìm món, chọn bữa và phần ăn; gọi POST /food-diary.",
        "Kiểm tra phần ăn, ngày không ở tương lai và món chưa ghi trong bữa đó.",
        "Thêm food_diary với bữa và số suất đã ăn.",
        "Gọi GET /food-diary/summary: cộng dinh dưỡng theo số suất, so với hạn mức.",
        "Hiển thị phần đã nạp và phần còn lại.",
    ], [
        "Bước 2 không tìm thấy món: thêm món riêng (FC13).",
        "Bước 3 không đạt: báo lý do, quay lại bước 2.",
    ]),
    "FC12": ([
        "Mở màn Tiến trình; gọi GET /stats/progress.",
        "Đọc body_logs, food_diary; tính BMI và phân loại theo ngưỡng châu Á.",
        "Hiển thị chỉ số, biểu đồ cân nặng và năng lượng đã ăn.",
        "Người dùng nhập cân nặng, ngày đo; gọi POST /body-logs.",
        "Kiểm tra cân nặng 20–300 kg, ngày không ở tương lai.",
        "Lưu body_logs (mỗi ngày một dòng), cập nhật cân nặng trong hồ sơ.",
        "Vẽ lại biểu đồ; hạn mức ngày mai tính theo cân nặng mới.",
    ], [
        "Bước 3 chưa đủ hai lần cân: mời ghi cân nặng thay cho đường biểu diễn.",
        "Bước 4 không ghi cân nặng: dừng.",
        "Bước 5 không đạt: báo VALIDATION_FAILED, quay lại bước 4.",
    ]),
    "FC13": ([
        "Người dùng không tìm thấy món trong danh mục, chọn “Thêm món của tôi”.",
        "Nhập tên, nhóm, vai trò, khẩu phần, dinh dưỡng và nhãn dị ứng; gọi POST /foods.",
        "Kiểm tra dữ liệu bắt buộc và khoảng giá trị.",
        "Kiểm tra trùng tên trong món riêng của chính người đó.",
        "Lưu foods với owner_id là người gọi và food_nutrition; chất chưa biết để trống.",
        "Ghi món vào bữa đã chọn trong nhật ký.",
    ], [
        "Bước 3 không đạt: báo VALIDATION_FAILED, quay lại bước 2.",
        "Bước 4 trùng: báo FOOD_ALREADY_EXISTS, quay lại bước 2.",
    ]),
    "FC14": ([
        "Kiểm tra quyền; mở danh mục bằng GET /admin/foods, lọc theo nhóm và trạng thái.",
        "Quản trị viên chọn món, sửa thông tin, dinh dưỡng, nhãn hoặc trạng thái.",
        "Gọi PUT /admin/foods/{id}; kiểm tra khẩu phần 1–5000 g, mức cay 0–3, nhóm và nhãn có thật.",
        "Lưu foods, food_nutrition và thay toàn bộ food_tags.",
        "Hiển thị món; báo khi vector đặc trưng đã cũ và cần dựng lại.",
    ], [
        "Bước 1 không phải quản trị viên: báo ADMIN_REQUIRED, dừng.",
        "Bước 3 không đạt: báo VALIDATION_FAILED, quay lại bước 2.",
    ]),
    "FC15": ([
        "Kiểm tra quyền; gọi GET /admin/users, lọc theo vai trò, trạng thái, từ khóa.",
        "Quản trị viên chọn tài khoản và chọn khóa hoặc mở khóa.",
        "Khóa: nhập lý do; gọi PATCH /admin/users/{id} với is_active = 0.",
        "Mở khóa: gọi PATCH /admin/users/{id} với is_active = 1.",
        "Lưu trạng thái; nếu khóa thì thu hồi mọi phiên đăng nhập.",
        "Hiển thị trạng thái mới. Tài khoản không bị xóa khỏi cơ sở dữ liệu.",
    ], [
        "Bước 1 không phải quản trị viên: báo ADMIN_REQUIRED, dừng.",
        "Bước 3 thiếu lý do: báo VALIDATION_FAILED; tự khóa mình: báo SELF_LOCK_FORBIDDEN.",
    ]),
    "FC16": ([
        "Kiểm tra quyền; gọi GET /admin/stats/users với khoảng ngày.",
        "Đếm người dùng, người đã xong khảo sát, người chưa có hồ sơ sở thích.",
        "Đếm người dùng theo giai đoạn gợi ý và theo bệnh lý đã khai.",
        "Đếm mẫu trong ml_training_samples theo nguồn và theo tuần.",
        "Hiển thị số liệu tổng hợp, không kèm thông tin định danh.",
    ], [
        "Bước 1 không phải quản trị viên: báo ADMIN_REQUIRED, dừng.",
        "Bước 4 chưa có tín hiệu từ bữa ăn thật: ghi chú rõ trên màn hình.",
    ]),
    "FC17": ([
        "Kiểm tra quyền; gọi GET /admin/stats/foods.",
        "Đếm món theo nhóm và theo vai trò trong bữa, chỉ tính danh mục chung.",
        "Đếm số món còn thiếu từng chất trong food_nutrition.",
        "Tính độ phủ của mức cay và của điểm phổ biến.",
        "Hiển thị số liệu danh mục món.",
    ], [
        "Bước 1 không phải quản trị viên: báo ADMIN_REQUIRED, dừng.",
        "Bước 4 điểm phổ biến chưa đủ: ghi rõ số món đã có điểm.",
    ]),
    "FC18": ([
        "Kiểm tra quyền; gọi GET /admin/conditions lấy bệnh lý kèm quy tắc.",
        "Quản trị viên chọn quy tắc, sửa ngưỡng, phạm vi, tính bắt buộc, mức bằng chứng.",
        "Gọi PUT /admin/condition-rules/{id}; kiểm tra quy tắc đúng dạng.",
        "Thử quy tắc trên toàn bộ danh mục, đếm món còn lại theo vai trò.",
        "Lưu condition_rules; đếm thực đơn bị ảnh hưởng.",
        "Hiển thị quy tắc và số món còn lại.",
    ], [
        "Bước 1 không phải quản trị viên: báo ADMIN_REQUIRED, dừng.",
        "Bước 3 không đạt: báo VALIDATION_FAILED, quay lại bước 2.",
        "Bước 4 một vai trò cạn món: báo RULE_TOO_RESTRICTIVE, quay lại bước 2.",
    ]),
}

# Lời dẫn dưới tiêu đề từng sơ đồ tuần tự.
TUAN_TU_MO_TA = {
    "SD01": "Giao diện gửi tên hiển thị, email và mật khẩu tới AuthController. Lớp RegisterAccount kiểm tra dữ liệu và email trùng trước khi băm mật khẩu, lưu tài khoản và phát hai token.",
    "SD02": "Lớp SignIn trả cùng một mã lỗi cho email sai và mật khẩu sai. Chỉ khi tài khoản đang hoạt động thì token mới được phát và giao diện mới hỏi tiếp trạng thái hồ sơ.",
    "SD03": "Luồng gồm hai yêu cầu tách nhau: xin mã và đặt lại mật khẩu. Yêu cầu thứ nhất luôn trả 202; yêu cầu thứ hai kiểm tra mã, lưu mật khẩu mới và thu hồi mọi phiên cũ.",
    "SD04": "Lớp ChangePassword đối chiếu mật khẩu cũ trước, sau đó mới xét mật khẩu mới. Lưu xong, mọi refresh token bị thu hồi nên người dùng phải đăng nhập lại.",
    "SD05": "Hồ sơ thể trạng và danh sách bệnh lý được gửi bằng hai yêu cầu nối tiếp. UpsertProfile tính BMR, TDEE và năng lượng mục tiêu ngay khi lưu, nên giao diện hiển thị được hạn mức mà không phải tính lại.",
    "SD06": "Bộ món khảo sát do dịch vụ học máy chọn sau khi đã lọc theo bệnh lý. Các lượt vuốt được gửi một lần ở cuối phiên; dịch vụ học máy dựng vector sở thích từ những lượt vuốt đó.",
    "SD07": "GetPlanByDate trả ngay thực đơn đã lưu nếu có. Ngày chưa có thực đơn thì PlanBuilder gọi dịch vụ học máy để lọc, chấm điểm và ghép món, rồi lưu kết quả trước khi trả về.",
    "SD08": "Việc lấy danh sách thay thế và việc đổi món là hai yêu cầu riêng. Ở yêu cầu thứ hai, món mới được kiểm tra lại với bệnh lý đã khai, không dựa vào danh sách mà giao diện đang giữ.",
    "SD09": "Lớp GetFoodDetail gộp số liệu dinh dưỡng, nhãn, đánh giá và kết quả đối chiếu quy tắc an toàn vào một câu trả lời, nên màn chi tiết chỉ cần một yêu cầu.",
    "SD10": "Lớp RateFood chỉ nhận đánh giá cho món đã được gợi ý và đã ăn. Lưu xong, hồ sơ sở thích được dựng lại để lần gợi ý sau dùng ngay tín hiệu mới.",
    "SD11": "Sau khi ghi món, giao diện gọi tiếp phần tổng kết ngày. Phần tổng kết cộng dinh dưỡng từ nhật ký rồi so với hạn mức trong hồ sơ.",
    "SD12": "Màn Tiến trình đọc báo cáo qua StatsController. Khi người dùng ghi cân nặng, LogWeight lưu số đo và cập nhật hồ sơ, sau đó biểu đồ được vẽ lại.",
    "SD13": "Món riêng được tạo trước, sau đó mới được ghi vào nhật ký bằng một yêu cầu thứ hai. Tên món chỉ bị kiểm tra trùng trong phạm vi món của chính người dùng.",
    "SD14": "Mọi yêu cầu tới phần quản trị đều qua bước kiểm tra vai trò. EditCatalogueFood trả kèm một cờ cho biết vector đặc trưng của món đã cũ và cần được dựng lại.",
    "SD15": "SetAccountActive dùng chung cho cả khóa và mở khóa. Trường hợp khóa có thêm bước thu hồi phiên đăng nhập, và quản trị viên không thể tự khóa tài khoản của mình.",
    "SD16": "AdminStatsReader chỉ trả số đếm đã gộp. Không có email, họ tên hay số đo cơ thể nào rời khỏi máy chủ qua đường dẫn này.",
    "SD17": "Số liệu món ăn gồm phân bố theo nhóm, theo vai trò và số ô dinh dưỡng còn trống. Món riêng của người dùng không được tính.",
    "SD18": "Trước khi lưu, SaveConditionRule nhờ dịch vụ học máy thử quy tắc mới trên toàn bộ danh mục. Quy tắc làm một vai trò món cạn hẳn thì bị từ chối.",
}
