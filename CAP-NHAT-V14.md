# V15 thay thế cơ chế khóa chat V14

Admin mở bàn. Người chết gửi tin trong ván sẽ bị xóa tin, kèm lời nhắc uống canh Mạnh Bà tối đa một lần mỗi 60 giây cho mỗi người.
Bot cần quyền admin Xóa tin nhắn và nhận được tin trong nhóm.
Bot xử lý cả tin mới và tin chỉnh sửa. Người sống, người ngoài ván và tin sau khi hết ván không bị xử lý.
Admin chơi bằng tài khoản cá nhân cũng được xét theo trạng thái chết. Tin dưới danh nghĩa nhóm/kênh không thể quy về người thật nên được bỏ qua.
Tin có thể hiện thoáng qua trước khi bot xóa. Xóa tin không bảo đảm ngăn người khác đọc thông báo đẩy.
Bot không tạo hạn chế chat mới. Nếu từng chạy V14, hãy giữ quyền Hạn chế thành viên và Volume /data cho đến khi bot khôi phục xong quyền cũ.
Nếu không có quyền xóa, bot báo lúc mở bàn. Nếu quyền bị mất giữa ván, bot nhắc trong nhóm khi xóa thất bại.
