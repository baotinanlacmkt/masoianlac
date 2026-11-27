# Cập nhật giao diện Ma Sói Hội Bạn

## Dành cho bot đã chạy trên Railway
1. Chờ ván hiện tại kết thúc.
2. Giải nén gói mới trên máy.
3. Mở kho GitHub của bạn ở trang chính, nơi đang có Dockerfile, MaSoi.csproj và thư mục src.
4. Chọn Add file → Upload files, kéo nguyên thư mục src của gói mới vào. GitHub sẽ cập nhật các tệp cùng đường dẫn và thêm GameUi.cs. Kiểm tra trước khi lưu để đường dẫn bắt đầu bằng src/Werewolf Node/ và src/Languages/.
5. Bấm Commit changes lên nhánh Railway đang theo dõi. Đợi Railway triển khai commit mới. Trong Deployments, kiểm tra commit khớp với lần cập nhật GitHub. Nếu chưa chạy tự động, dùng lệnh Deploy Latest Commit trên Railway.
6. Khi log hiện “Bot đang chạy”, mở tin riêng với bot, bấm Start nếu cần, rồi gõ /quantri.
7. Trong nhóm, gõ /choi để mở một ván mới. Bảng sảnh có Tham gia và Cách chơi. Chủ phòng nhận bảng quản lý trong tin riêng.

Cập nhật lần này cần toàn bộ thư mục src vì có thay đổi mã giao diện và cách quản lý nút. Gói đã chứa đủ tên, mô tả và hình ảnh của 45 vai. Token và ổ /data tiếp tục dùng cấu hình trên Railway. Ván đang diễn ra sẽ mất khi bot khởi động lại.

## Giao diện đã thay đổi
- Trong sảnh, người chơi thấy Tham gia và Cách chơi.
- Chủ phòng dùng /quantri trong tin riêng để bắt đầu, đổi luật, hủy sảnh, tạm dừng, tiếp tục hoặc dừng ván.
- Nút Bắt đầu ván xuất hiện khi đủ 5 người. Sảnh vẫn có thời gian tự chốt như phiên bản trước.
- Mỗi ván dùng một bảng trạng thái chung. Đồng hồ cập nhật theo nhịp 10 giây. /lang gửi một tin nhắn trích dẫn để tìm lại bảng này.
- Ban đêm có Mở tin riêng. Khi bỏ phiếu có Đi bỏ phiếu. Ban ngày có Xem vai của tôi.
- /luot trong tin riêng mở lại lựa chọn còn chờ. Nút trên bản lựa chọn cũ bị đóng.
- Khi kết thúc lượt, bị loại hoặc kết thúc ván, bot đóng các nút hành động cũ.
- Xác nhận dùng kỹ năng có Quay lại. Dừng ván có Tiếp tục chơi. Các xác nhận đã hủy không được dùng lại.
- Kết thúc ván có Chơi ván nữa. Người bấm mở sảnh mới trở thành chủ phòng.

## Kiểm tra sau cập nhật
Tạo sảnh, mở /quantri trong tin riêng, thử vào Cài đặt ván rồi Quay lại. Khi đủ người, bấm Bắt đầu ván. Kiểm tra /luot, thử tạm dừng rồi tiếp tục. Khi thử Dừng ván, chọn Tiếp tục chơi để xác nhận nút quay lại hoạt động.

Bản này đã được biên dịch cho Linux và kiểm tra bằng Telegram mô phỏng. Cần kiểm tra lần đầu trên bot thật sau khi triển khai.

## Hướng dẫn phe và chuyển vai
Sau khi chia vai, bot gửi lá bài và một tin Mục tiêu của bạn. Tin này nêu phe, việc cần làm, các phe đối địch và điều kiện thắng.
Dân được giải thích là người tốt. Sói và Hội kín được giải thích là phe xấu đối đầu làng. Những vai độc lập được giải thích theo mục tiêu riêng.
Khi đổi vai, người chơi nhận lại lá bài và mục tiêu theo phe thực tế. Thông báo nêu phe trước và phe sau khi có chuyển phe.
Người bị Sói đầu đàn cắn nhận thông báo đang chờ chuyển hóa. Hướng dẫn phe Sói xuất hiện khi chuyển hóa thực sự được xử lý.
Sói băng chuyển thành Ma Sói, người bị trộm vai, Tiên tri tập sự kế nhiệm, người vào Hội kín và khách quán rượu đổi vai đều được cập nhật.
Cặp tình nhân có phần hướng dẫn bổ sung. Tiên tri lạc lối vẫn nhận nội dung giống Tiên tri trong tin riêng.
Gõ /vai để xem lại lá bài và mục tiêu hiện tại.
