# Cập nhật Ma Sói từ V15 lên V16

1. Chờ ván đang chơi kết thúc. Giải nén gói cập nhật trên máy.
2. Vào repo GitHub đang kết nối với Railway. Bấm **Add file → Upload files**. Kéo toàn bộ nội dung bên trong thư mục vừa giải nén vào gốc repo, giữ nguyên các thư mục con. Bấm **Commit changes**. Dockerfile đã có sẵn ở gốc repo V15.
3. Mở **Deployments** của service Railway. Khi bản triển khai mới chạy và log hiện “Bot đang chạy”, vào Telegram thử một ván. Giữ volume tại `/data`, `MASOI_DATA_DIR=/data` và token hiện tại.
4. Cấp bot quyền admin **Xóa tin nhắn**. Admin gõ `/choi`, mọi người bấm **Tham gia ván mới** rồi **Start**. Từ 5 người, chủ phòng có thể bấm **Bắt đầu ván** trong tin riêng. Người đã vào có nút **Rời sảnh** trước khi đóng sảnh.

## Chơi ở V16

- Bộ cơ bản dành cho 5–7 người. Bộ nâng cao luôn có Sói săn, có vai tìm thông tin, từ 6 người có vai hỗ trợ phòng thủ nếu các vai đó được phép. Thợ xây đi theo cặp. Trong bàn thường dưới 10 người, đàn Sói là nguồn tấn công đêm chính của Người Xấu. Từ 10 đến 14 người có thể có thêm một nguồn tấn công riêng. Admin có thể chọn **Hỗn loạn** trong cài đặt sảnh để cho phép nhiều tổ hợp mạnh hơn.
- Nhịp nhanh gồm 45 giây đêm đầu, 30 giây đêm sau, 60 giây thảo luận và tối đa 30 giây bầu. Khi còn tối đa 5 người, thảo luận nhanh còn 45 giây. Nhịp thong thả tương ứng là 60, 45, 90 và 40 giây, thảo luận cuối ván còn 50 giây. Thời gian gửi thẻ, gửi menu và mạng Telegram có thể làm tổng thời gian dài hơn. Đủ phiếu thì chốt sớm.
- Lỡ một lần bầu chính sẽ có tin nhắc riêng. Lỡ hai lần liên tiếp sẽ bị loại vì vắng mặt. Bot chỉ tính lượt đã gửi được phiếu. Lượt bầu phụ trong cùng ngày không tạo thêm lỗi vắng mặt.
- Bình minh kể nguyên nhân chết kể cả khi giấu lá bài. Sau khi công bố, bot xóa tin nhóm của người đã chết. Mỗi người được nhắc tối đa một lần mỗi 60 giây, cả nhóm tối đa một lời nhắc mỗi 15 giây. Tin nhân danh nhóm/kênh không xác định được người gửi. Thợ săn đủ điều kiện có 30 giây để bắn trong tin riêng dù đang chết.
- Hòa giải hủy mọi lượt xử còn lại trong ngày. Bảo vệ đã chọn hợp lệ vẫn có hiệu lực khi người bảo vệ chết trong cùng đêm. Người bị cắn còn sống được xử lý chuyển hóa trước khi xét thắng theo quân số.
- Nếu chủ phòng mất kết nối, admin khác gõ `/quantri` **trong nhóm**, bấm **Mở quản lý** rồi **Nhận quản lý** trong tin riêng. Cuối ván, admin bấm **Chơi ván nữa** để mở sảnh mới.
- Khi V16 khởi động lại, bot đóng sảnh hoặc ván V16 bị gián đoạn, đóng bảng quản lý cũ và đánh dấu ván dở không tính thắng thua. Người chơi vào sảnh mới do admin mở. Dữ liệu cần được lưu trên volume.

## Kiểm tra dành cho người phát triển

Dùng .NET 8, chạy `dotnet run --project tests/GameChecks.csproj -c Release` từ thư mục dự án. Bài kiểm tra dùng SQLite tạm và Telegram giả lập, bao gồm chia vai và một ván từ mở bàn tới chơi lại.
