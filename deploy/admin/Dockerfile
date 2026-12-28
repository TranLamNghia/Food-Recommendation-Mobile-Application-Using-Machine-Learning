# The administration console — static files, served by nginx.
#
# Built and deployed like this:
#
#     cd mobile
#     flutter build web --release -t lib/main_admin.dart \
#       --dart-define=API_BASE_URL=https://<api>/api/v1
#     cd ..
#     Copy-Item -Recurse -Force mobile/build/web deploy/admin/web
#     gcloud run deploy datn-admin --source deploy/admin --region asia-southeast1
#     python tools/check/check_admin_bundle.py --write
#
# Dòng cuối là bắt buộc, và phải chạy SAU khi deploy xong. Nó ghi commit
# vừa được dựng vào `BUILT_FROM`, thứ mà job `admin` trong
# `.github/workflows/test.yml` đọc để biết bundle trên Cloud Run đã cũ hay
# chưa. Quên dòng đó thì lần kiểm sau báo cũ dù vừa deploy; quên deploy mà
# vẫn chạy nó thì chốt chặn nói dối, nên thứ tự quan trọng.
#
# Đây là thứ thay cho việc đưa trang này vào CI/CD. Dựng Flutter web trong
# Cloud Build cần SDK 3.47.2, mà ảnh Flutter công khai mới nhất là 3.44.0.
#
# Why Cloud Run and not a Cloud Storage bucket. A bucket would be simpler
# and cheaper, but every bucket shares one hostname:
# `storage.googleapis.com`. CORS matches on ORIGIN, so allowing the
# console would mean allowing that whole domain — every page anybody
# hosts on Cloud Storage, worldwide, able to call this API with a
# reader's browser and their session.
#
# A Cloud Run service gets a hostname of its own, so `CORS_ORIGINS` can
# name exactly one origin. That is the same rule the backend's CORS
# comment states, applied here rather than quietly broken.

FROM nginx:1.27-alpine

# The Flutter build output. Copied in rather than built here: a Flutter
# SDK image is well over a gigabyte, and the build already happens on the
# machine that has Flutter installed.
COPY web/ /usr/share/nginx/html/

COPY nginx.conf /etc/nginx/conf.d/default.conf

# Cloud Run assigns the port at start time and nginx cannot read an
# environment variable in its config, so the template is rewritten once
# at boot. `${PORT:-8080}` keeps the image runnable by hand.
CMD ["/bin/sh", "-c", "sed -i \"s/listen  *8080/listen ${PORT:-8080}/\" /etc/nginx/conf.d/default.conf && nginx -g 'daemon off;'"]
