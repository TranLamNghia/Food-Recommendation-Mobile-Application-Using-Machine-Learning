# Quy tắc làm báo cáo Word (bản nháp để đóng gói thành skill)

Tổng hợp từ quá trình hoàn thiện bộ hồ sơ thực tập: Báo cáo (Phụ lục 06), Nhật ký công việc (Phụ lục 05), Kế hoạch (Phụ lục 04), Nhận xét doanh nghiệp (Phụ lục 07).
Tài liệu chia 3 lớp:
1. Quy trình làm việc an toàn với file của người dùng.
2. Quy tắc trình bày theo mẫu.
3. Các bẫy kỹ thuật của Word/OOXML.

---

## 1. Quy trình làm việc

### 1.1. An toàn với file của người dùng
- **Luôn sửa trên bản mới nhất của người dùng**, sửa tại chỗ. Người dùng thường tự sửa file giữa các lượt (đổi header, căn lề bảng, đổi tên file…). Không bao giờ dựng lại file từ script sinh ban đầu, vì làm vậy sẽ xóa hết chỉnh sửa tay.
- Quy trình mỗi lần sửa:
  1. Sao lưu file hiện tại vào thư mục `bak/` riêng cho lần sửa đó.
  2. Chạy script sửa trên bản sao lưu, ghi ra file mới.
  3. Kiểm tra cấu trúc (`validate.py --original <bản sao lưu>`).
  4. Xuất PDF và xem bằng mắt các trang liên quan.
  5. Trước khi chép đè vào file gốc:
     - Kiểm tra file **đang mở trong Word** hay không. File khóa tên là `~$` + tên file bỏ 2 ký tự đầu, ví dụ `~$anLamNghia-NKCV.docx`. Chỉ kiểm tra đúng file khóa của file đó, không chặn cả thư mục.
     - Kiểm tra file **có đổi từ lúc sao lưu** hay không (so hash). Nếu đổi thì sao lưu lại bản mới và áp chỉnh sửa lên bản đó.
  6. Nếu file đang mở: báo người dùng lưu và đóng file, không tự đóng Word.
- Không bao giờ tắt tiến trình Word của người dùng. Xuất PDF hay cập nhật mục lục thì chạy một tiến trình Word riêng qua COM.
- Các bản nộp đã gửi mentor (báo cáo tuần cũ) là chỉ đọc, không sửa.
- File trong thư mục "bản gốc" (ví dụ `Tuan1-2-3`) giữ nguyên. Chỉ sửa trong thư mục bản nộp.
- Báo cho người dùng đường dẫn đầy đủ của thư mục sao lưu sau mỗi lần sửa.

### 1.2. Công cụ
- **Đọc/sửa:** python-docx kết hợp lxml.
  - Sửa ở mức XML (`pPr`, `numbering.xml`, phần header/footer), không dùng các API làm mất định dạng như `paragraph.text = ...`.
  - Khi nhân bản đoạn (`deepcopy`), xóa `w14:paraId`/`w14:textId` và bookmark trong bản sao.
- **Word COM (PowerShell):** dùng cho những việc python-docx không làm được:
  - Repaginate.
  - Cập nhật Mục lục (`TablesOfContents.Update()`).
  - Cập nhật số trang trong Danh sách bảng/hình.
  - Xuất PDF.
- **Kiểm tra bằng mắt:**
  - PyMuPDF xuất PDF ra ảnh, PIL ghép nhiều trang thành lưới để xem nhanh.
  - Đọc text từng trang để kiểm tra header, số trang, mục lục khớp trang thật.
- **Script soi định dạng nên có sẵn:**
  - `fmt_dump`: style, cỡ chữ, đậm/nghiêng, căn lề, spacing, ind, keepNext, numbering, section của từng đoạn.
  - `sects`: header/footer nào gán cho section nào.
  - `orphan`: trang kết thúc bằng tiêu đề hoặc nhãn bị bỏ lại.
  - `pick`: xuất các trang chọn ra ảnh lưới.
  - `diff_docx`: so text hai file.
- **Kiểm tra cấu trúc:** `validate.py file.docx --original bản_trước.docx`.

### 1.3. Đọc mẫu trước khi sửa
- Đọc **XML thật** của file mẫu, không đoán theo giao diện.
  - Ví dụ: đoạn "Nội dung A" trong mẫu không có thụt lề. Nó bắt đầu bằng một ký tự Tab và có điểm dừng Tab ở 0,95 cm, nên đo trong Word sẽ thấy thụt 0,95 cm.
  - Khi người dùng đưa một con số đo được, tìm xem con số đó đến từ `ind`, `tabs` hay numbering.
- Lập bản đồ section → header/footer của mẫu (`sects`) rồi dựng lại đúng cấu trúc đó, không chỉ sửa chữ trong header.
- Đọc cả phần chữ hướng dẫn trong ngoặc `{…}` và các khối "Ghi chú" của mẫu: nhiều quy tắc chỉ nằm ở đó (cỡ chữ, nội dung cần có, cách ghi tài liệu tham khảo, in hai mặt…).
- Thông số có thể khác nhau giữa các section, ví dụ header/footer cách mép 1,6 cm chỉ ở phần thân. Đọc thông số của **từng** section, đừng chỉ đọc section cuối.

### 1.4. Giao tiếp
- Khi có nhiều cách hiểu một yêu cầu định dạng (ví dụ "thụt lề 0,95"), nói rõ mình hiểu thế nào. Nếu cách hiểu thay đổi kết quả nhiều, hỏi trước.
- Quy tắc của mẫu nào chỉ áp cho tài liệu của mẫu đó. Ví dụ: header "tên báo cáo" là quy tắc riêng của Phụ lục 06, không áp sang Phụ lục 04/05/07.
- Chữ màu đỏ trong file người dùng thường là ghi chú nhắc việc, ví dụ dòng cần xóa. Thấy chữ màu lạ thì hỏi.
- Mỗi lần báo kết quả nêu rõ:
  - đã đổi gì, và giá trị trước → sau;
  - số trang trước → sau;
  - những gì cố ý không đổi;
  - file nào chưa chép được vì đang mở.

---

## 2. Quy tắc trình bày theo mẫu

### 2.1. Chung cho mọi phụ lục
- Font Times New Roman. Khổ A4.
- Lề trang lấy theo file mẫu của từng phụ lục:
  - Phụ lục 06: trên 2,5 / dưới 2,5 / trái 3 / phải 2 cm.
  - Phụ lục 05: trên 2,5 / dưới 2,5 / trái 2,5 / phải 2 cm.
- Header của Phụ lục 04/05/07 giữ đúng như mẫu: "Phụ lục 0X", in nghiêng, góc trên bên phải.
- **Chữ thường nếu có thụt lề thì thụt 0,95 cm (540 twip).** Áp cho:
  - thụt đầu dòng của đoạn văn;
  - lề của gạch đầu dòng;
  - lề của tiêu đề mục con;
  - dòng thứ hai trở đi của Tài liệu tham khảo.
- Giãn dòng phần thân 1,3: `line=312, lineRule=auto`. Bảng có thể giữ giãn dòng nhỏ hơn cho gọn.
- Gạch đầu dòng dùng Bullets thật của Word (dấu "-"), không gõ "- " vào chữ.
- Xóa hết chữ hướng dẫn của mẫu trước khi nộp:
  - các ghi chú trong ngoặc `{…}`;
  - các khối "Ghi chú …";
  - dòng chấm `……`;
  - dòng gợi ý (ví dụ "Tường thuật công việc hàng ngày bằng văn bản").
- Ảnh chụp màn hình nền tối phải đổi sang nền sáng trước khi in: đảo độ sáng theo HLS và giữ màu sắc.

### 2.2. Ngắt trang
- **Chỉ ngắt trang khi kết thúc một phần lớn**, tức các tiêu đề cấp cao nhất: Bìa, Nhận xét, Lời nói đầu (gồm Lời cảm ơn), Mục lục, Danh sách bảng/hình, Danh sách ký hiệu, Mở đầu, Chương 1, Chương 2, …, Kết luận/Tổng kết, Tài liệu tham khảo, Phụ lục.
- **Không ngắt trang** trước các mục con: 1., 2., 1.1, 1.1.1, tên bảng, tên hình. Nội dung trong một phần chảy liên tục.
- Cách ngắt:
  - **Section break (Next Page)** khi phần sau đổi header, footer hoặc kiểu đánh số trang (ví dụ: bìa → Nhận xét, danh sách ký hiệu → Mở đầu, Kết luận → Tài liệu tham khảo → Phụ lục).
  - Nếu header/footer không đổi, dùng "Page break before" trên tiêu đề lớn hoặc ngắt trang thường.
  - Mẫu Phụ lục 06 làm đúng như vậy: chỉ có ngắt ở ranh giới các phần lớn, bên trong chương không có ngắt trang nào.
- Bên trong một phần, tránh tiêu đề bị bỏ lại cuối trang bằng keepNext, không bằng ngắt trang.
- Nhật ký công việc (Phụ lục 05) không có phần lớn nào cần tách trang, nên không dùng ngắt trang (xem 2.5).

### 2.3. Tên bảng, tên hình, công thức
- **Tên bảng đặt TRÊN bảng. Tên hình đặt DƯỚI hình.**
- Định dạng tên bảng/hình: TNR cỡ 13, chữ thường (không in đậm, không in nghiêng), căn giữa, giãn dòng 1,3.
- Đánh số theo chương: chữ số thứ nhất là số chương, chữ số thứ hai là thứ tự trong chương (Bảng 2.1, Hình 3.2).
  - Bảng và hình đánh số **riêng**.
  - Mỗi bảng, hình (cả sơ đồ) phải có số và tên.
- Dùng Caption của Word để đánh số, và Cross-reference khi nhắc tới bảng/hình trong bài.
  - Danh sách bảng/hình lấy từ Caption, phải cập nhật bằng Word.
  - Trong Danh sách, ghi "BẢNG x.y …" và "HÌNH x.y …", cỡ 13.
- Bảng nhiều trang: hàng tiêu đề lặp lại, không cắt hàng ngang trang. Tên bảng giữ cùng trang với bảng (keepNext).
- Công thức:
  - Soạn bằng Equation hoặc MathType, không chụp ảnh hay copy từ PDF.
  - Số công thức đặt bên phải, theo chương, ví dụ (3.1).

### 2.4. Báo cáo (Phụ lục 06)

**Thứ tự, section, header/footer**

| Phần | Header | Đánh số trang | Header/footer cách mép |
|---|---|---|---|
| 2 trang bìa (bìa cứng + bìa lót, nội dung giống nhau) | "Phụ lục 06", nghiêng, góc phải | Không | 1,27 cm |
| Nhận xét GVHD, Nhận xét DN, Lời nói đầu, Mục lục, Danh sách bảng/hình, Danh sách ký hiệu | Kế thừa "Phụ lục 06" | La Mã, bắt đầu i ở trang Nhận xét | 1,27 cm |
| Mở đầu → các chương → Kết luận | Tên báo cáo: TNR nghiêng cỡ 10, căn giữa | Ả Rập, bắt đầu 1 ở Mở đầu | **1,6 cm** |
| Tài liệu tham khảo | **Rỗng** (gán header rỗng tường minh) | Tiếp tục; footer giống phần trước | 1,27 cm |
| Phụ lục | Rỗng | Đánh lại từ 1, footer "Phụ lục" | 1,27 cm |

- **Footer** từ Mở đầu: "Sinh viên thực hiện: …", "Giảng viên hướng dẫn: …", số trang ở bên phải. Ba phần cách nhau bằng Tab. TNR cỡ 10.
- **In:** in hai mặt giấy từ trang Mục lục đến hết phần Phụ lục.
- Nên làm theo kiểu "Long Document":
  - dùng Heading, Caption, Bookmark, Cross-reference;
  - Mục lục và Danh sách bảng/hình sinh tự động.

**Trang bìa** (2 trang giống nhau, khung viền đoạn)
- "ĐẠI HỌC ĐÀ NẴNG", tên trường, tên khoa: cỡ 14, đậm, căn giữa.
- "BÁO CÁO" / "THỰC TẬP TỐT NGHIỆP": cỡ 25, đậm.
- "NGÀNH: …", "CHUYÊN NGÀNH: …": cỡ 16, đậm.
- "BÁO CÁO:": cỡ 14, đậm.
- Tên báo cáo: in đậm, cỡ 20–30 tùy độ dài.
- Khối thông tin cỡ 14: Giảng viên hướng dẫn, Doanh nghiệp, Sinh viên thực hiện, Mã sinh viên, Lớp. Các dòng sau thụt dòng đầu 3,81 cm cho thẳng cột.
- Dòng cuối "Đà Nẵng, tháng/năm": cỡ 13, đậm, căn giữa.

**Phần đầu**
- **Nhận xét của GVHD và Nhận xét của doanh nghiệp:** mỗi phần một trang. Để trống để dán bản nhận xét, hoặc thay bằng bản nhận xét.
- **Lời nói đầu:**
  - Lời cảm ơn trình bày **trong** Lời nói đầu, không tách thành phần riêng.
  - Cuối phần có "Sinh viên thực hiện" (đậm, căn phải), bên dưới là chữ ký và họ tên (căn phải).
- **Tiêu đề phần** (LỜI NÓI ĐẦU, MỤC LỤC, DANH SÁCH…, MỞ ĐẦU, KẾT LUẬN, TÀI LIỆU THAM KHẢO, PHỤ LỤC): cỡ 14, đậm, căn giữa, chữ in hoa. Sau tiêu đề có **2 dòng trống**.
- **Mục lục:**
  - TNR cỡ 13, giãn dòng 1,3, cách sau 6pt.
  - Số trang căn phải bằng tab phải có dấu chấm dẫn (khoảng 16 cm).
  - Có cột chữ "Trang" phía trên.
  - Liệt kê cả các trang phần đầu (Nhận xét, Lời nói đầu, Mục lục, Danh sách…) với số La Mã.
  - In **đậm**: MỞ ĐẦU, Chương N, mục x.y, KẾT LUẬN, TÀI LIỆU THAM KHẢO, PHỤ LỤC.
  - In **thường**: tiểu mục x.y.z và các dòng của phần đầu.
- **Danh sách các bảng, hình vẽ:** liệt kê bảng trước, hình sau, cỡ 13, có số trang.
- **Danh sách các ký hiệu, chữ viết tắt:**
  - Hai nhóm "KÝ HIỆU:" và "CHỮ VIẾT TẮT:".
  - Mỗi mục gồm ký hiệu (hoặc chữ viết tắt) và phần diễn giải.
  - Chỉ liệt kê cụm từ lặp lại nhiều lần trong báo cáo.

**Phần thân**
- **Mở đầu** cần trình bày:
  - mục đích thực hiện báo cáo;
  - mục tiêu báo cáo;
  - phạm vi và đối tượng;
  - phương pháp;
  - cấu trúc báo cáo.
- **Tiêu đề chương:** "Chương N: TÊN CHƯƠNG", cỡ 14, đậm, căn giữa, tên chương in hoa. Sau tiêu đề có 2 dòng trống.
- **Mục con:**
  - Mục x.y: đậm, cỡ 13.
  - Tiểu mục x.y.z: đậm nghiêng, cỡ 13.
  - Giãn dòng 1,3, căn đều hai bên.
  - Đánh số **tự động**, số in đậm.
  - Lề trái 0,95 cm, treo 0,95 cm.
- **Đoạn văn:** cỡ 13, chữ thường, căn đều hai bên, giãn dòng 1,3, cách sau 6pt, thụt đầu dòng 0,95 cm.
- **Kết luận:**
  - Nêu kết luận chung, khẳng định kết quả đạt được, đóng góp, đề xuất và kiến nghị (nếu có).
  - Có thể trình bày theo Outline, Numbering hoặc Bullets.

**Phần cuối**
- **Tài liệu tham khảo:**
  - Liệt kê **theo thứ tự trích dẫn** trong báo cáo, đánh số [1], [2]…
  - Cỡ 13, giãn dòng 1,3, căn đều hai bên.
  - Tên sách, bài báo hoặc tài liệu in nghiêng.
  - Cách ghi theo loại tài liệu:

    | Loại | Cách ghi |
    |---|---|
    | Sách | Tác giả (năm). *Tên sách*, lần xuất bản, nhà xuất bản, nơi xuất bản. |
    | Tạp chí, bài báo | Tác giả (năm). *Tên bài báo*, tên tạp chí, tập/số, các trang. |
    | Khóa luận, luận văn | Tác giả (năm). *Tên đề tài*, loại luận văn, tên trường. |
    | Internet | Tác giả (năm). *Tên tài liệu*, địa chỉ trang web. |

- **Phụ lục:**
  - Tiêu đề cỡ 14, đậm.
  - Nội dung TNR **cỡ 12**, giãn dòng 1,3, căn đều hai bên.
  - Đánh số trang lại từ 1.

### 2.5. Nhật ký công việc (Phụ lục 05)
- **Không dùng ngắt trang** trong file:
  - không bật "Page break before";
  - section break đổi thành Continuous nếu hai section giống nhau về khổ giấy và lề.
- Khoảng trống dùng khoảng cách trước/sau đoạn, không chèn dòng trống. Dòng trống thừa ở cuối file có thể đẩy ra một trang trắng.
- Phân cấp nội dung trong "2. Nhật ký công việc":

| Cấp | Ví dụ | Định dạng |
|---|---|---|
| 1. Mục lớn | "2. Nhật ký công việc" | Giống "1. Kế hoạch công việc" (đậm) |
| 2. Tuần | "Tuần 1 (từ ngày … đến ngày …): …" | Đậm, căn trái, cách trên 12pt |
| | "Mục tiêu tuần: …" | Nhãn đậm, nội dung thường |
| 3. Ngày | "Ngày 1 (Thứ 2, 05/10/2026), buổi sáng và chiều, …" | Đậm nghiêng, cách trên 9pt |
| 4. Nhãn | "Nội dung công việc đã thực hiện:", "Mục tiêu đạt được so mục tiêu đặt ra:", "Phương pháp đã sử dụng:", "Các hỗ trợ đã được thực thi:", "Kết quả đạt được:" | Đậm, thụt 0,95 cm |
| 5. Nội dung | Từng ý | Bullet "-", dấu thẳng dưới nhãn (0,95 cm), chữ ở 1,45 cm, cách sau 2pt |

- Giãn dòng phần thân 1,3. Bảng kế hoạch giữ giãn dòng nhỏ.
- Khối chữ ký phải đi cùng dòng nội dung cuối cùng (keepNext), không để chữ ký đứng một mình trên trang.

### 2.6. Kế hoạch (Phụ lục 04)
- Bảng kế hoạch theo tuần:
  - hàng tiêu đề lặp lại ở mỗi trang (`tblHeader`);
  - không cho hàng bị cắt ngang trang (`cantSplit`).
- Tiêu đề mục (ví dụ "IV. NỘI DUNG THAM GIA HKDN") phải là đoạn riêng. Mẫu có chỗ gộp nó chung đoạn với dòng Email bằng ngắt dòng, cần tách ra.
- Dùng chuỗi keepNext để khối "Xác nhận của Giảng viên hướng dẫn" không bị đẩy sang trang mới một mình.
- Muốn một trang trông đầy hơn thì viết thêm nội dung vào các hàng, không chỉnh cỡ chữ hay lề.

---

## 3. Bẫy kỹ thuật Word / OOXML

- **Thứ tự phần tử trong `pPr`** phải đúng schema:
  1. `pStyle`
  2. `keepNext`, `keepLines`, `pageBreakBefore`
  3. `framePr`, `widowControl`
  4. `numPr`
  5. …, `spacing`, `ind`
  6. `jc`
  7. `rPr`
  8. `sectPr` (luôn ở cuối)

  Sai thứ tự thì Word báo lỗi file.
- **Header kế thừa theo section:**
  - Section không có `headerReference` sẽ dùng header của section trước.
  - Muốn header dừng ở đâu (ví dụ Tài liệu tham khảo), phải gán cho section đó một header **rỗng tường minh**.
  - Section đầu tiên không có header thì không hiện header.
- **Footer rỗng tường minh** cũng chặn kế thừa: trang sẽ mất tên và số trang. Muốn dùng lại footer trước thì link to previous.
- **Đánh số mục theo chương:**
  - Word không hiển thị đúng `%1` khi dùng `startOverride` cho cấp 0 không dùng tới, nên mọi chương đều ra "1.x".
  - Cách đúng: mỗi chương một `abstractNum` riêng, với `lvlText` ghi cứng số chương (`"2.%2."`, `"2.%2.%3."`).
  - Định dạng số (đậm, đậm nghiêng) đặt trong `rPr` của từng cấp.
- **Nhân bản trang bìa:**
  - Body có thể chứa `bookmarkEnd` nằm xen giữa các đoạn, nên chỉ lọc lấy `w:p`.
  - Khung bìa có thể là viền đoạn (`pBdr`), không phải viền trang.
  - Bìa nhân bản đặt trong section riêng không đánh số trang.
- **Ước lượng số trang:** Word không cộng dồn spacing sau của đoạn trước với spacing trước của đoạn sau, nên ước lượng thường dư. Luôn xuất PDF để biết số trang thật.
- **Tiêu đề hoặc nhãn bị bỏ lại cuối trang:**
  - bật keepNext cho tiêu đề tuần, dòng ngày, nhãn;
  - bật keepNext cho dòng nội dung cuối trước khối chữ ký;
  - sau mỗi lần sửa, chạy `orphan` trên PDF.
- **Thay ảnh:**
  - Tìm đúng chú thích có ảnh ngay phía trên. Dòng trong Danh sách hình cũng có cùng chữ và hay khớp trước.
  - Kiểm tra phần ảnh không bị nhiều chỗ dùng chung trước khi thay nội dung ảnh.
- **Mục lục và số trang tự động** chỉ đúng sau khi Word repaginate. python-docx không tính được trang.
- Lưu lại bằng python-docx có thể làm file nhỏ đi do cách nén khác. Không mất nội dung.
- Bộ đánh số tự tạo nên có `nsid` riêng để không đụng danh sách có sẵn.

---

## 4. Checklist trước khi giao file
- [ ] Đã sao lưu và sửa trên bản mới nhất của người dùng.
- [ ] `validate.py` báo PASSED.
- [ ] Đã xuất PDF và xem các trang bị ảnh hưởng.
- [ ] Header từng phần đúng bảng ở mục 2.4 (Báo cáo) hoặc đúng "Phụ lục 0X" (phụ lục khác).
- [ ] Chỉ ngắt trang ở ranh giới các phần lớn, không ngắt trước mục con (mục 2.2).
- [ ] Tên bảng ở trên bảng, tên hình ở dưới hình, đánh số theo chương, bảng và hình đánh số riêng.
- [ ] Số trang: bìa không số, phần đầu số La Mã, thân số Ả Rập bắt đầu 1 ở Mở đầu.
- [ ] Mục lục và Danh sách bảng/hình khớp số trang thật.
- [ ] Không có tiêu đề hoặc nhãn bị bỏ lại cuối trang, không có trang trắng.
- [ ] Không còn chữ hướng dẫn của mẫu (`{…}`, "Ghi chú…", dòng chấm), không còn chữ màu đỏ hay ghi chú tạm.
- [ ] Ảnh in được (không nền tối).
- [ ] File không đang mở trong Word và không đổi từ lúc sao lưu khi chép đè.

---

## 5. Bài học từ những lần làm sai
1. **Áp quy tắc header cho mọi file:**
   - *Sai:* thấy ghi chú "header là tên báo cáo" trong Phụ lục 06 nên đổi header cả Phụ lục 04/05/07.
   - *Đúng:* quy tắc chỉ thuộc về Báo cáo. Ngay trong Báo cáo, header cũng thay đổi theo từng phần (xem bảng ở mục 2.4).
2. **Hiểu sai "thụt lề 0,95":**
   - *Sai:* đổi lề của danh sách và tiêu đề mà chưa soi mẫu.
   - *Đúng:* soi XML của đoạn "Nội dung A" trước. Con số 0,95 cm đến từ điểm dừng Tab, và áp cho mọi chữ thường có thụt lề.
3. **Theo mẫu tuyệt đối nhưng khó đọc:**
   - *Vấn đề:* làm Nhật ký đúng thông số mẫu, mọi dòng cách 12pt trước và sau, thì đúng mẫu nhưng không thấy phân cấp.
   - *Cách làm:* phải cân bằng giữa đúng mẫu và dễ đọc. Đề xuất phân cấp như bảng ở mục 2.5.
4. **Chữ đỏ:** người dùng tô đỏ để nhắc chính mình xóa dòng đó. Nên hỏi ngay khi thấy chữ màu lạ.
5. **Section break Next Page cũng là ngắt trang.** Khi người dùng nói "không dùng ngắt trang" thì xử lý cả section break.
6. **Danh sách bảng/hình lệch số trang** sau khi người dùng tự sửa làm file ngắn đi. Luôn cập nhật lại bằng Word trước khi giao.
