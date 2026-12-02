# Ma Sói trên Telegram · v28

Gói v28 chứa mã nguồn, ảnh và tệp cấu hình để cài mới hoặc cập nhật. Nếu bot đang chạy, chờ hết ván rồi chép các tệp của gói này vào dự án hiện tại. Giữ volume và token hiện có.

Sau mỗi lượt bỏ phiếu, nhóm nhận bảng kiểm phiếu trước phán quyết. Bảng xếp theo số phiếu hợp lệ. Nếu phiếu Trưởng làng có trọng số hai, bảng ghi thêm số người thực tế đã bầu cho ứng viên.

Ai mở bàn đầu tiên bằng /choi hoặc nút Chơi ván nữa sẽ làm chủ phòng của ván đó. Khi đã có bàn, dùng /lang để tìm bàn. Chủ phòng bấm Quản lý bàn để chỉnh bộ vai, nhịp chơi, kiểu bỏ phiếu và cách lật vai trước khi bắt đầu. Bot tự lưu bốn lựa chọn cho nhóm trong lang.db mỗi khi chủ phòng chỉnh. Ván sau dùng cấu hình gần nhất dù đổi chủ phòng hoặc bot khởi động lại. Chủ phòng tự động vào bàn. Hãy Start bot trong tin riêng để nhận vai.
Chạy một tiến trình bot liên tục. Người chơi chỉ mở Telegram. Bot chủ động kết nối Telegram bằng long polling, không cần tên miền, webhook hoặc cổng vào công khai.

## Railway (qua trình duyệt)
1. Đưa nội dung thư mục đã giải nén vào một repo GitHub riêng của bạn. Kiểm tra Dockerfile nằm ngay ở gốc repo. Không đưa token lên GitHub.
2. Trên railway.com chọn New Project → Deploy from GitHub Repo, cấp quyền đọc repo vừa tạo. Railway tự nhận Dockerfile.
3. Trong service → Variables, thêm MASOI_TOKEN với token do @BotFather cấp qua /newbot. Tạo volume và gắn vào service tại /data. Giữ 1 replica và tắt Serverless/App Sleeping nếu đang bật. Chọn gói đủ tài nguyên cho dịch vụ chạy liên tục; xem chi phí trên tài khoản trước khi bật.
4. Áp dụng thay đổi và Deploy. Trong Deploy Logs chờ dòng “Bot đang chạy: @...”. Nếu lần đầu deploy trước khi nhập token thất bại, thêm biến rồi redeploy.
5. Thêm bot vào nhóm, cấp quyền admin Xóa tin nhắn rồi bất kỳ thành viên nào cũng có thể gõ /choi. Mỗi người bấm Tham gia rồi Start trong tin riêng. Tối thiểu 5 người; chủ phòng bấm ▶️ Bắt đầu ngay trên bảng sảnh của nhóm để chia vai sớm.

## Nếu đã có VPS Linux và Docker Compose
Giải nén gói lên VPS. Trong cùng thư mục Dockerfile tạo file .env riêng với một dòng MASOI_TOKEN=token_cua_ban rồi đặt quyền chmod 600 .env. Chạy:
```sh
docker compose up -d --build
docker compose logs --tail 50 bot
```
Có thể đóng SSH sau khi thấy tên bot trong log. Volume lang lưu cấu hình và lịch sử. Không chạy hai bot cùng token. Nếu chuyển từ bản Windows, đóng bản cũ trước. Lỗi 401: kiểm tra token. Lỗi 409: kiểm tra phiên polling khác hoặc webhook cũ. Dừng để bảo trì sau khi kết ván: ván đang chơi ở bộ nhớ, restart sẽ mất ván dở.

## Tranh vai trong Telegram
Mở `So-vai-47-vai.html` để xem tên, cách chơi và tranh của 47 vai trong `media/roles`. Bot gửi tranh kèm lời giới thiệu khi chia vai qua tin riêng. Vai ngỡ mình là Tiên tri nhận cùng tranh với Tiên tri để giữ bí mật trong ván.

## Cập nhật host đang chạy
Chờ ván đang chơi kết thúc. Với Railway, cập nhật mã nguồn từ gói này vào repo của service hiện tại rồi deploy lại. Với VPS, cập nhật các tệp trong thư mục dự án và chạy lại `docker compose up -d --build` từ chính thư mục đó. Giữ biến MASOI_TOKEN và volume dữ liệu hiện tại. Sau khi bot khởi động, mở sổ vai bằng /sovai để kiểm tra thẻ ảnh.


## Giao diện nhóm mới
Xem CAP-NHAT-UIUX.md để cập nhật bot đang chạy. Chủ phòng dùng /quantri trong tin riêng. Người chơi dùng /luot để mở lại hành động còn chờ. /lang trong nhóm giúp tìm lại bảng trạng thái. Đồng hồ trên bảng được cập nhật mỗi 10 giây.

## Bộ vai và ảnh cuối ván
Mặc định, phòng 5–7 người dùng bộ Cơ bản. Phe Tốt có một Dân làng và một vai điều tra rút đều giữa Tiên tri và Thám tử. Từ 6 người, thêm một vai bảo vệ rút đều giữa Người hộ mệnh và Thợ rèn. Các ghế Tốt còn lại rút từ Dân làng, Trưởng làng, Hoàng tử, Người hòa giải và Người say. Bàn 5 người rút đều một vai Xấu giữa Ma Sói, Sát nhân và Kẻ phóng hỏa. Ở bàn 6–7 người, 25% ván có Cương Thi tiềm ẩn thay một ghế Tốt (6 người) hoặc Sói thứ hai (7 người). Từ 8 người, bot dùng bộ Nâng cao. Chủ phòng có thể chọn Nâng cao cho phòng nhỏ trong /quantri → Cài đặt ván → Bộ vai. Lựa chọn áp dụng cho sảnh hiện tại.

Khi kết ván, bot gửi ảnh kết quả cùng nút Chơi ván nữa, sau đó gửi danh sách vai theo luật của nhóm. Khi cập nhật bản này, đưa cả thư mục `media/results` và tệp `MaSoi.csproj` lên host cùng mã nguồn để Docker đóng gói ảnh.

## Hướng dẫn cho người mới
Gõ /luat trong nhóm hoặc trong tin riêng với Quản trò. Nút Cách chơi ở sảnh mở cùng hướng dẫn, gồm cách vào ván, mục tiêu từng phe, cách dùng kỹ năng, thảo luận và bỏ phiếu.

## Ảnh diễn biến trong ván
Bản tin sáng dùng hai ảnh bình minh tùy có người bị loại hay không. Ảnh khi có người bị loại dùng chung cho mọi nguyên nhân để giữ kín manh mối. Một số sự kiện công khai như xử án, nổ súng, người yêu chết theo và một số kỹ năng cũng có ảnh. Thông báo riêng về Sói tấn công, phóng hỏa, Sát nhân và các kết quả kỹ năng chính có ảnh kèm. Khi gửi ảnh lỗi, Quản trò thử gửi lại nội dung dạng chữ.

Khi cập nhật từ v4, tải lên thư mục src, thư mục media (bao gồm media/events) và tệp MaSoi.csproj tại gốc repo. Nếu cập nhật từ bản cũ hơn, dùng cả các tệp của gói này cần cho bản cài hiện tại.


## Luật hai phe
Chỉ người còn sống thuộc phe thắng khi kết ván được tính thắng và cộng 1 điểm. Tất cả người chơi còn lại đều thua. Các kỹ năng gốc có thể đổi vai hoặc đổi phe. Nếu làng bỏ phiếu xử Thằng chán đời, Người Xấu thắng ngay.

## Bản v9
Cương Thi thay Hội viên bí mật, Người hùng cảm tử thay Thợ săn Hội kín. Cập nhật cả src và media/roles cùng các sổ vai đi kèm.

Bảng điểm của mỗi làng bắt đầu tuần mới lúc 00:00 thứ Hai theo giờ Việt Nam. Ván được tính theo thời điểm kết thúc.

Khi sảnh đang mở, chủ phòng có thể bấm **📣 Thông báo cho cả làng** trên bảng nhóm để mời người chơi. Chủ phòng bấm **⏳ Gia hạn +60 giây** trên bảng nhóm hoặc trong Quản lý bàn. Mỗi lần bấm cộng thêm một phút vào thời gian còn lại. Chủ phòng có thể bấm nhiều lần và vẫn có thể bắt đầu sớm khi đủ người.

Hỗn loạn trộn riêng các vai Tốt và Xấu đang bật. Ví dụ bàn 8 người chia 2 suất Xấu, bàn 12 người chia 3. Bot giữ ít nhất một vai có thể tấn công chủ động (Sói săn, Sát nhân hoặc Kẻ phóng hỏa), còn vai điều tra và bảo vệ có thể vắng mặt. Bàn 6 người vẫn có cơ hội nhận thêm một Cương Thi tiềm ẩn, khởi đầu thuộc phe Tốt.
