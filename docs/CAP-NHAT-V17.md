# Cập nhật Ma Sói lên V17

Cách cập nhật giống V16: chờ ván đang chơi kết thúc, đẩy mã nguồn mới lên repo rồi deploy lại. Giữ volume `/data`, `MASOI_DATA_DIR=/data` và token hiện tại.

## Phe

- **Người Tốt**: các vai làng. Thắng khi không còn Người Xấu, Cương Thi, Sát nhân và Kẻ phóng hỏa.
- **Người Xấu (Bầy Sói)**: Sói các loại cùng vai hỗ trợ Sói. Thắng khi đông bằng hoặc hơn số người còn lại và Cương Thi đã hết.
- **Cương Thi**: thắng khi đông bằng hoặc hơn số người còn lại và Bầy Sói đã hết.
- **Sát nhân đơn độc**: thắng khi chỉ còn tối đa một người khác.
- **Kẻ phóng hỏa**: thắng khi những người còn lại không còn ai biết giết.
- **Thằng chán đời**: thắng một mình nếu bị làng treo cổ.
- **Cặp tình nhân** khác phe thắng riêng khi là hai người cuối cùng còn sống.

## Chia vai

- 5–7 người vẫn dùng bộ **Cơ bản** như V16.
- Bộ **Nâng cao** chia theo số người:

| Số người | Vai Xấu tối đa (thường / Hỗn loạn) | Số Sói | Phe độc lập tối đa (thường / Hỗn loạn) |
|---|---|---|---|
| 5 | 1 / 2 | 1 | 0 / 1 |
| 6–9 | 2 / 2–3 | 1 (6), 2 (7–9) | 1 / 2 |
| 10–17 | 3–4 / 3–6 | 2–4 | 1 / 2 |
| 18+ | khoảng 1/4 / khoảng 1/3 bàn | 4–5 | 2 / 3 |

- Mỗi suất phe độc lập có khoảng 2/3 khả năng xuất hiện, nên ván nào cũng khác nhau.
- Cương Thi chỉ có từ 10 người và không đi chung Sát nhân hay Kẻ phóng hỏa. Dưới 14 người có tối đa 1 kẻ giết người độc lập.
- Vai hỗ trợ Sói chỉ có từ 9 người và khi có Sói. Kẻ phản bội và Kẻ bị nguyền chỉ có khi có Sói. Thợ săn Cương Thi chỉ có khi có Cương Thi.
- Luôn có một vai soi; từ 6 người luôn có một vai bảo vệ. Vai bắn hoặc giết của làng: tối đa 1 dưới 10 người, 2 vai từ 10 đến 17, 3 vai từ 18. Hội Tam Điểm đi theo cặp từ 8 người. Khoảng 1/6 bàn là Dân thường.
- **Hỗn loạn**: nhiều vai Xấu và phe độc lập hơn, có thể bớt một Sói, không bắt buộc vai soi và vai bảo vệ.

## Nhịp thông báo

- Hết giờ bầu: bot báo đang kiểm phiếu, nghỉ 2,5 giây, hiện bảng phiếu, nghỉ 3 giây rồi mới công bố người bị xử.
- Trước màn đêm nghỉ 3 giây. Lúc bình minh, mỗi cái chết được công bố cách nhau 2 giây. Ban ngày nghỉ 1,5 giây trước lời mở màn thảo luận.
- Kết ván: nghỉ 3 giây trước ảnh kết quả, 2,5 giây trước bảng vai.
- Đồng hồ thảo luận và bỏ phiếu chỉ bắt đầu sau khi tin đã gửi xong, nên khoảng nghỉ không làm mất thời gian chơi.
- Biến môi trường `MASOI_BEAT_SCALE` chỉnh độ dài khoảng nghỉ: `1` mặc định, `0.5` nhanh gấp đôi, `0` tắt.

## Kiểm tra dành cho người phát triển

Chạy `dotnet run --project tests/GameChecks.csproj -c Release`. Bài kiểm tra chia vai chạy 21.700 lần chia cho bàn 5–35 người ở cả hai chế độ. Bộ test tự đặt `MASOI_BEAT_SCALE=0`.
