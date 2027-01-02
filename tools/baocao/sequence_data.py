# -*- coding: utf-8 -*-
"""Nội dung 18 sơ đồ tuần tự, mỗi use case một sơ đồ.

Tên lớp, endpoint, mã lỗi và tên bảng là tên THẬT trong mã; `kiem_ten` của
`sequence_lib.py` đối chiếu chúng với `backend/` và `db/schema.sql`.

Một sơ đồ là `(mã, tên use case, [(ký hiệu, tên đường đời)], kịch bản)`. Ký
hiệu U luôn là tác nhân. Kịch bản mỗi dòng một việc:

    A > B: chữ       A gọi B
    A < B: chữ       B trả lời A
    A =: chữ         A tự xử lý
    alt: điều kiện   mở khung (alt / opt / loop)
    else: điều kiện  nhánh khác của khung alt
    end              đóng khung
"""
from __future__ import annotations

_ADMIN = """
C =: Kiểm tra vai trò admin
alt: không phải admin
G < C: 403 ADMIN_REQUIRED
U < G: Báo không có quyền
else: là admin
"""

TUAN_TU = [
    ("SD01", "Đăng ký", [
        ("U", ""), ("G", "Giao diện đăng ký"), ("C", "AuthController"),
        ("H", "RegisterAccount"), ("D", "CSDL")], """
U > G: Nhập tên, email, mật khẩu
G =: Kiểm tra định dạng
G > C: POST /auth/register
C > H: HandleAsync(req)
H > D: Tìm email trong users
H < D: Kết quả
alt: email đã có
C < H: EMAIL_ALREADY_EXISTS
G < C: 409
U < G: Báo email đã đăng ký
else: email chưa có
H =: Băm mật khẩu
H > D: Thêm users, refresh_tokens
H < D: Đã lưu
C < H: Cặp token
G < C: 201 và cặp token
U < G: Mở màn khai báo sức khỏe
end
"""),
    ("SD02", "Đăng nhập", [
        ("U", ""), ("G", "Giao diện đăng nhập"), ("C", "AuthController"),
        ("H", "SignIn"), ("D", "CSDL")], """
U > G: Nhập email, mật khẩu
G > C: POST /auth/login
C > H: HandleAsync(req)
H > D: Đọc users theo email
H < D: Tài khoản
H =: Đối chiếu mật khẩu băm
alt: sai thông tin
C < H: INVALID_CREDENTIALS
G < C: 401
U < G: Báo email hoặc mật khẩu sai
else: bị khóa
C < H: ACCOUNT_DISABLED
G < C: 403
U < G: Báo tài khoản bị khóa
else: hợp lệ
H > D: Lưu refresh_tokens
H < D: Đã lưu
C < H: Cặp token
G < C: 200 và cặp token
G > C: GET /auth/me
G < C: Thông tin tài khoản
U < G: Mở màn theo mức hoàn tất hồ sơ
end
"""),
    ("SD03", "Quên mật khẩu", [
        ("U", ""), ("G", "Giao diện quên mật khẩu"), ("C", "PasswordController"),
        ("H1", "RequestResetCode"), ("H2", "ResetPassword"), ("D", "CSDL")], """
U > G: Nhập email
G > C: POST /auth/forgot-password
C > H1: HandleAsync(req)
H1 > D: Đọc users, đếm password_resets
H1 < D: Kết quả
opt: được cấp mã
H1 > D: Lưu password_resets, hạn 15 phút
H1 < D: Đã lưu
H1 =: Gửi mã qua email
end
C < H1: Thông báo chung
G < C: 202
U < G: Mời kiểm tra hộp thư
U > G: Nhập mã, mật khẩu mới
G > C: POST /auth/reset-password
C > H2: HandleAsync(req)
H2 > D: Tìm mã trong password_resets
H2 < D: Kết quả
alt: mã không hợp lệ
C < H2: RESET_TOKEN_INVALID
G < C: 400
U < G: Báo mã sai hoặc hết hạn
else: mã hợp lệ
H2 > D: Lưu mật khẩu mới, hủy mã
H2 < D: Đã lưu
H2 > D: Thu hồi refresh_tokens
H2 < D: Đã thu hồi
C < H2: Thành công
G < C: 200
U < G: Mở màn đăng nhập
end
"""),
    ("SD04", "Đổi mật khẩu", [
        ("U", ""), ("G", "Giao diện đổi mật khẩu"), ("C", "PasswordController"),
        ("H", "ChangePassword"), ("D", "CSDL")], """
U > G: Nhập mật khẩu cũ và mới
G > C: PUT /auth/password
C > H: HandleAsync(userId, req)
H > D: Đọc users
H < D: Tài khoản
H =: Đối chiếu mật khẩu
alt: mật khẩu cũ sai
C < H: INVALID_CREDENTIALS
G < C: 401
U < G: Báo mật khẩu cũ không đúng
else: trùng mật khẩu cũ
C < H: VALIDATION_FAILED
G < C: 400
U < G: Yêu cầu mật khẩu khác
else: hợp lệ
H > D: Lưu mật khẩu mới vào users
H < D: Đã lưu
H > D: Thu hồi refresh_tokens
H < D: Đã thu hồi
C < H: Thành công
G < C: 200
U < G: Yêu cầu đăng nhập lại
end
"""),
    ("SD05", "Điền hoặc Chọn thông tin cá nhân phù hợp với sức khỏe cá nhân", [
        ("U", ""), ("G", "Giao diện khai báo"), ("C", "ProfileController"),
        ("H1", "UpsertProfile"), ("H2", "ReplaceMyConditions"), ("D", "CSDL")], """
U > G: Nhập thể trạng, mục tiêu
U > G: Chọn bệnh lý, dị ứng, chế độ ăn
G > C: PUT /profile
C > H1: HandleAsync(uid, req)
alt: dữ liệu sai
C < H1: VALIDATION_FAILED
G < C: 400
U < G: Báo lỗi, cho sửa lại
else: hợp lệ
H1 =: Tính BMR, TDEE, mục tiêu
H1 > D: Lưu health_profiles, body_logs
H1 < D: Đã lưu
C < H1: Hồ sơ và hạn mức
G < C: 200 hoặc 201
G > C: PUT /profile/conditions
C > H2: HandleAsync(uid, req)
H2 > D: Thay danh sách user_conditions
H2 < D: Đã lưu
C < H2: Bệnh lý đã khai
G < C: 200
U < G: Hiển thị hạn mức dinh dưỡng
end
"""),
    ("SD06", "Lựa chọn món ăn yêu thích dựa vào tình trạng sức khỏe", [
        ("U", ""), ("G", "Giao diện khảo sát"), ("C", "SurveyController"),
        ("H1", "GetSurveyDeck"), ("H2", "SubmitSurvey"), ("M", "Dịch vụ ML"),
        ("D", "CSDL")], """
U > G: Mở khảo sát khẩu vị
G > C: GET /onboarding/survey
C > H1: HandleAsync(uid, size)
H1 > D: Kiểm tra điều kiện
H1 < D: Đủ điều kiện
H1 > M: POST /survey-deck
M > D: Đọc quy tắc và món
M < D: Dữ liệu
M =: Lọc và chọn món
H1 < M: Bộ món
C < H1: Các thẻ món
G < C: 200
loop: còn món trong bộ
U < G: Hiển thị thẻ món
U > G: Vuốt chọn mức yêu thích
end
G > C: POST /onboarding/survey
C > H2: HandleAsync(uid, req)
alt: chưa đủ ý kiến
C < H2: ONBOARDING_INSUFFICIENT
G < C: 422
U < G: Yêu cầu cho thêm ý kiến
else: đủ
H2 > D: Lưu interactions
H2 < D: Đã lưu
H2 > M: Dựng lại hồ sơ sở thích
M > D: Lưu user_preference_profiles
M < D: Đã lưu
H2 < M: Hồ sơ sở thích
H2 > D: Đánh dấu đã xong khảo sát
H2 < D: Đã lưu
C < H2: Gu ăn nhận ra được
G < C: 200
U < G: Hiển thị gu ăn
end
"""),
    ("SD07", "Xem thực đơn ngày", [
        ("U", ""), ("G", "Giao diện thực đơn"), ("C", "MealPlanController"),
        ("H1", "GetPlanByDate"), ("H2", "PlanBuilder"), ("M", "Dịch vụ ML"),
        ("D", "CSDL")], """
U > G: Chọn ngày
G > C: GET /meal-plans?date=
C > H1: HandleAsync(uid, date)
H1 > D: Tìm meal_plans của ngày
H1 < D: Kết quả
opt: chưa có thực đơn
H1 > H2: GenerateAsync(uid, day)
H2 > M: POST /plan
M > D: Đọc hồ sơ, quy tắc, món
M < D: Dữ liệu
M =: Lọc, chấm điểm, ghép bữa
alt: không dựng được
H2 < M: Lý do
H1 < H2: Lỗi kèm lý do
C < H1: Lỗi kèm lý do
G < C: 409 hoặc 422
U < G: Báo chưa dựng được
else: dựng được
H2 < M: Các món theo bữa
H2 > D: Lưu meal_plans và các món
H2 < D: Đã lưu
H1 < H2: Thực đơn mới
end
end
C < H1: Thực đơn của ngày
G < C: 200
U < G: Hiển thị thực đơn và hạn mức
"""),
    ("SD08", "Đổi món ăn trong thực đơn", [
        ("U", ""), ("G", "Giao diện đổi món"), ("C", "MealPlanItemController"),
        ("H1", "ListAlternatives"), ("H2", "ReplacePlanItem"),
        ("M", "Dịch vụ ML"), ("D", "CSDL")], """
U > G: Chọn “Đổi món khác”
G > C: GET …/{id}/alternatives
C > H1: HandleAsync(…)
H1 > D: Đọc món và thực đơn
H1 < D: Món hiện tại
H1 > M: POST /predict
H1 < M: Điểm các món phù hợp
H1 =: Giữ món cùng vai trò
C < H1: Danh sách thay thế
G < C: 200
U < G: Hiển thị món thay thế
U > G: Chọn món mới
G > C: PUT …/{id}/replace
C > H2: HandleAsync(…)
H2 > D: Kiểm tra quyền và món mới
H2 < D: Hợp lệ
H2 > M: POST /predict cho món mới
H2 < M: Kết quả lọc
alt: món không phù hợp
C < H2: VALIDATION_FAILED
G < C: 422
U < G: Báo món không phù hợp
else: phù hợp
H2 > D: Thay dòng meal_plan_items
H2 < D: Đã lưu
C < H2: Thực đơn đã tính lại
G < C: 200
U < G: Hiển thị thực đơn mới
end
"""),
    ("SD09", "Xem chi tiết món ăn", [
        ("U", ""), ("G", "Giao diện chi tiết món"), ("C", "FoodController"),
        ("H", "GetFoodDetail"), ("M", "Dịch vụ ML"), ("D", "CSDL")], """
U > G: Chọn một món
G > C: GET /foods/{id}
C > H: HandleAsync(uid, id)
H > D: Đọc foods được phép xem
H < D: Kết quả
alt: không thấy món
C < H: NOT_FOUND
G < C: 404
U < G: Báo không tìm thấy món
else: tìm thấy
H > D: Đọc food_nutrition
H < D: Số liệu dinh dưỡng
H > M: POST /foods/safety
H < M: Quy tắc bị vi phạm
H > D: Đọc food_tags, feedbacks
H < D: Nhãn và đánh giá
C < H: Chi tiết món
G < C: 200
U < G: Hiển thị món và cảnh báo
end
"""),
    ("SD10", "Đánh giá món ăn trong thực đơn", [
        ("U", ""), ("G", "Giao diện nhật ký"), ("C", "FeedbackController"),
        ("H", "RateFood"), ("M", "Dịch vụ ML"), ("D", "CSDL")], """
U > G: Chọn số sao cho món đã ăn
G > C: POST /feedbacks
C > H: HandleAsync(uid, req)
H > D: Tìm món đã gợi ý, đã ăn
H < D: Kết quả
alt: chưa gợi ý hoặc chưa ăn
C < H: FEEDBACK_NOT_ALLOWED
G < C: 409
U < G: Báo chưa được đánh giá
else: đủ điều kiện
H > D: Thêm feedbacks
H < D: Đã lưu
H > M: Dựng lại hồ sơ sở thích
M > D: Lưu user_preference_profiles
M < D: Đã lưu
H < M: Hồ sơ sở thích mới
C < H: Đánh giá đã lưu
G < C: 201
U < G: Hiển thị số sao
end
"""),
    ("SD11", "Ghi nhật ký ăn uống", [
        ("U", ""), ("G", "Giao diện nhật ký"), ("C", "FoodDiaryController"),
        ("H1", "AddDiaryEntry"), ("H2", "GetDiarySummary"), ("D", "CSDL")], """
U > G: Chọn ngày, món và bữa đã ăn
G > C: POST /food-diary
C > H1: HandleAsync(uid, req)
H1 > D: Đọc food_nutrition, food_diary
H1 < D: Kết quả
alt: không ghi được
C < H1: Lý do
G < C: 400, 404 hoặc 409
U < G: Báo lý do chưa ghi được
else: hợp lệ
H1 > D: Thêm food_diary
H1 < D: Đã lưu
C < H1: Dòng nhật ký
G < C: 201
G > C: GET /food-diary/summary
C > H2: HandleAsync(uid, date)
H2 > D: Đọc nhật ký và hạn mức
H2 < D: Dữ liệu
H2 =: Cộng dinh dưỡng
C < H2: Đã nạp, còn lại
G < C: 200
U < G: Hiển thị tổng kết ngày
end
"""),
    ("SD12", "Theo dõi tình trạng cơ thể", [
        ("U", ""), ("G", "Giao diện tiến trình"), ("C1", "StatsController"),
        ("H1", "GetProgressReport"), ("C2", "BodyLogController"),
        ("H2", "LogWeight"), ("D", "CSDL")], """
U > G: Mở màn Tiến trình
G > C1: GET /stats/progress
C1 > H1: HandleAsync(…)
H1 > D: Đọc body_logs, food_diary
H1 < D: Dữ liệu
C1 < H1: Báo cáo tiến trình
G < C1: 200
U < G: Hiển thị biểu đồ, BMI
opt: ghi cân nặng mới
U > G: Nhập cân nặng, ngày đo
G > C2: POST /body-logs
C2 > H2: HandleAsync(uid, req)
alt: ngày chưa tới
C2 < H2: VALIDATION_FAILED
G < C2: 400
U < G: Báo ngày không hợp lệ
else: hợp lệ
H2 > D: Lưu body_logs, health_profiles
H2 < D: Đã lưu
C2 < H2: Cân nặng và BMI
G < C2: 200 hoặc 201
U < G: Vẽ lại biểu đồ
end
end
"""),
    ("SD13", "Thêm món ăn của tôi vào thực đơn", [
        ("U", ""), ("G", "Giao diện món của tôi"), ("C1", "FoodController"),
        ("H1", "CreateOwnFood"), ("C2", "FoodDiaryController"),
        ("H2", "AddDiaryEntry"), ("D", "CSDL")], """
U > G: Nhập thông tin món
G =: Kiểm tra ô bắt buộc
G > C1: POST /foods
C1 > H1: HandleAsync(uid, req)
H1 > D: Kiểm tra nhóm, nhãn, tên trùng
H1 < D: Kết quả
alt: trùng tên món riêng
C1 < H1: FOOD_ALREADY_EXISTS
G < C1: 409
U < G: Báo món đã có
else: hợp lệ
H1 > D: Thêm foods, food_nutrition
H1 < D: Đã lưu
C1 < H1: Món vừa tạo
G < C1: 201
G > C2: POST /food-diary
C2 > H2: HandleAsync(uid, req)
H2 > D: Thêm food_diary
H2 < D: Đã lưu
C2 < H2: Dòng nhật ký
G < C2: 201
U < G: Hiển thị món trong bữa
end
"""),
    ("SD14", "Cập nhật thông tin món ăn", [
        ("U", ""), ("G", "Trang danh mục món"), ("C", "AdminFoodController"),
        ("H1", "ListCatalogue"), ("H2", "EditCatalogueFood"), ("D", "CSDL")], """
U > G: Mở mục Danh mục món
G > C: GET /admin/foods
""" + _ADMIN.strip() + """
C > H1: HandleAsync(…)
H1 > D: Đọc foods, food_nutrition
H1 < D: Danh sách món
C < H1: Một trang món
G < C: 200
U < G: Hiển thị danh mục
U > G: Sửa món và lưu
G > C: PUT /admin/foods/{id}
C > H2: HandleAsync(id, req)
H2 > D: Kiểm tra món, nhóm, nhãn
H2 < D: Kết quả
alt: dữ liệu sai
C < H2: VALIDATION_FAILED
G < C: 400
U < G: Báo lỗi dữ liệu
else: hợp lệ
H2 > D: Lưu foods, food_nutrition
H2 < D: Đã lưu
C < H2: Món, cờ vector đã cũ
G < C: 200
U < G: Hiển thị món đã sửa
end
end
"""),
    ("SD15", "Quản lý tài khoản người dùng", [
        ("U", ""), ("G", "Trang người dùng"), ("C", "AdminUserController"),
        ("H1", "ListAccounts"), ("H2", "SetAccountActive"), ("D", "CSDL")], """
U > G: Mở mục Người dùng
G > C: GET /admin/users
""" + _ADMIN.strip() + """
C > H1: HandleAsync(…)
H1 > D: Đọc users
H1 < D: Danh sách
C < H1: Một trang tài khoản
G < C: 200
U < G: Hiển thị danh sách
U > G: Khóa hoặc mở khóa
G > C: PATCH /admin/users/{id}
C > H2: HandleAsync(id, req)
H2 > D: Đọc users
H2 < D: Tài khoản
alt: tự khóa mình
C < H2: SELF_LOCK_FORBIDDEN
G < C: 409
U < G: Báo không thể tự khóa
else: hợp lệ
H2 > D: Lưu trạng thái vào users
H2 < D: Đã lưu
opt: khóa tài khoản
H2 > D: Thu hồi refresh_tokens
H2 < D: Đã thu hồi
end
C < H2: Trạng thái mới
G < C: 200
U < G: Hiển thị trạng thái mới
end
end
"""),
    ("SD16", "Xem số liệu phân tích người dùng", [
        ("U", ""), ("G", "Trang số liệu"), ("C", "AdminStatsController"),
        ("H", "AdminStatsReader"), ("D", "CSDL")], """
U > G: Mở mục Số liệu
G > C: GET /admin/stats/users
""" + _ADMIN.strip() + """
C > H: UsersAsync(from, to)
H > D: Đếm users theo giai đoạn
H < D: Số liệu
H > D: Đếm ml_training_samples
H < D: Số liệu
H > D: Đếm user_conditions
H < D: Số liệu
C < H: Số liệu tổng hợp
G < C: 200
U < G: Hiển thị số liệu người dùng
end
"""),
    ("SD17", "Xem số liệu phân tích món ăn", [
        ("U", ""), ("G", "Trang số liệu"), ("C", "AdminStatsController"),
        ("H", "AdminStatsReader"), ("D", "CSDL")], """
U > G: Mở mục Số liệu
G > C: GET /admin/stats/foods
""" + _ADMIN.strip() + """
C > H: FoodsAsync()
H > D: Đếm foods theo nhóm, vai trò
H < D: Số liệu
H > D: Đếm ô trống trong food_nutrition
H < D: Số liệu
H =: Xét độ phổ biến
C < H: Số liệu tổng hợp
G < C: 200
U < G: Hiển thị số liệu món ăn
end
"""),
    ("SD18", "Quản lý bệnh lý và ngưỡng dinh dưỡng", [
        ("U", ""), ("G", "Trang bệnh lý"), ("C", "AdminConditionController"),
        ("H1", "ListConditionRules"), ("H2", "SaveConditionRule"),
        ("M", "Dịch vụ ML"), ("D", "CSDL")], """
U > G: Mở mục Bệnh lý
G > C: GET /admin/conditions
""" + _ADMIN.strip() + """
C > H1: HandleAsync()
H1 > D: Đọc conditions, condition_rules
H1 < D: Dữ liệu
C < H1: Bệnh lý kèm quy tắc
G < C: 200
U < G: Hiển thị các quy tắc
U > G: Sửa quy tắc và gửi
G > C: PUT /admin/condition-rules/{id}
C > H2: HandleAsync(id, req)
H2 > M: Thử quy tắc mới
M =: Thử trên mọi món
H2 < M: Số món còn lại
alt: quy tắc sai
C < H2: VALIDATION_FAILED
G < C: 400
U < G: Báo quy tắc không hợp lệ
else: cạn một vai trò
C < H2: RULE_TOO_RESTRICTIVE
G < C: 422
U < G: Báo vai trò món bị cạn
else: đạt
H2 > D: Đếm thực đơn bị ảnh hưởng
H2 < D: Số thực đơn
H2 > D: Lưu condition_rules
H2 < D: Đã lưu
C < H2: Quy tắc và ảnh hưởng
G < C: 200
U < G: Hiển thị kết quả thử
end
end
"""),
]
