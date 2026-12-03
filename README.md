# Ma Sói trên Telegram

Bot chơi Ma Sói cho nhóm Telegram. Bot chạy liên tục trên máy chủ và tự kết nối Telegram bằng long polling — không cần tên miền, webhook hay mở cổng ra ngoài.

Bản hiện tại: **v28**.

## Cần chuẩn bị

- Token bot do [@BotFather](https://t.me/BotFather) cấp qua lệnh `/newbot`.
- Một nơi chạy bot: Railway, hoặc VPS Linux có Docker.

## Cài trên Railway

1. Đưa mã nguồn lên một repo GitHub riêng. Giữ `Dockerfile` ở gốc repo. **Không đưa token lên GitHub.**
2. Trên railway.com chọn **New Project → Deploy from GitHub Repo** rồi chọn repo đó.
3. Mở **Variables**, thêm `MASOI_TOKEN` với token bot.
4. Tạo volume và gắn vào đường dẫn `/data`. Giữ **1 replica**, tắt Serverless/App Sleeping.
5. Deploy và chờ log hiện dòng `Bot đang chạy: @...`.

## Cài trên VPS (Docker Compose)

Giải nén mã nguồn lên VPS. Tạo tệp `.env` cạnh `Dockerfile` với nội dung:

```sh
MASOI_TOKEN=token_cua_ban
```

Sau đó chạy:

```sh
chmod 600 .env
docker compose up -d --build
docker compose logs --tail 50 bot
```

Thấy tên bot trong log là xong. Volume `lang` giữ cấu hình và lịch sử. Không chạy hai bot cùng một token.

## Cách chơi

1. Thêm bot vào nhóm và cấp quyền admin **Xóa tin nhắn**.
2. Bất kỳ thành viên nào gõ `/choi` để mở bàn.
3. Mỗi người bấm **Tham gia**, rồi bấm **Start** bot trong tin nhắn riêng để nhận vai. Cần tối thiểu 5 người.
4. Chủ phòng bấm **▶️ Bắt đầu** trên bảng trong nhóm để chia vai.

Các lệnh chính:

| Lệnh | Tác dụng |
| --- | --- |
| `/choi` | Mở bàn mới |
| `/lang` | Tìm lại bàn đang mở |
| `/luot` | Mở lại hành động đang chờ |
| `/luat` | Xem luật chơi |
| `/quantri` | Chủ phòng chỉnh bộ vai, nhịp chơi, kiểu bỏ phiếu (trong tin riêng) |
| `/sovai` | Xem sổ vai và ảnh |

## Luật thắng

- Kết ván, người thuộc phe thắng được **1 điểm**, kể cả đã chết trong ván.
- Người bỏ ván hoặc bị loại vì treo máy không được tính thắng.
- Bảng điểm của mỗi làng reset lúc **00:00 thứ Hai** theo giờ Việt Nam.
- Nếu làng bỏ phiếu xử **Thằng chán đời**, phe Người Xấu thắng ngay.

## Vai và hình ảnh

- Mở `So-vai-47-vai.html` để xem tên, cách chơi và tranh của 47 vai trong `media/roles`.
- Khi chia vai, bot gửi tranh kèm mô tả qua tin nhắn riêng.
- Phòng 5–7 người dùng bộ **Cơ bản**; từ 8 người dùng bộ **Nâng cao**. Chủ phòng có thể đổi trong `/quantri`.

## Cập nhật bot

Chờ ván đang chơi kết thúc, cập nhật mã nguồn rồi deploy lại. Giữ nguyên `MASOI_TOKEN` và volume dữ liệu.

- **Railway:** đẩy mã nguồn mới lên repo của service rồi deploy lại.
- **VPS:** chép mã nguồn mới vào thư mục dự án rồi chạy `docker compose up -d --build`.

Khi cập nhật bản có ảnh, đưa cả thư mục `media` và tệp `MaSoi.csproj` lên máy chủ.

## Lỗi thường gặp

- **401**: token sai.
- **409**: đang có bot khác chạy cùng token, hoặc webhook cũ chưa xóa.
- Restart giữa ván sẽ mất ván đang chơi vì ván nằm trong bộ nhớ.

## Tài liệu thêm

- `CAP-NHAT-UIUX.md` — thay đổi giao diện nhóm.
- `docs/` — ghi chú các bản cập nhật.
