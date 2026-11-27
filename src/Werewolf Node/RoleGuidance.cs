using System;
using Werewolf_Node.Models;
using Shared;

namespace Werewolf_Node
{
    internal static class RoleGuidance
    {
        internal static string TeamLabel(ITeam team) => team switch
        {
            ITeam.Village => "phe Dân (người tốt)",
            ITeam.Wolf => "phe Sói (phe xấu đối đầu làng)",
            ITeam.Cult => "phe Hội kín (phe xấu đối đầu làng)",
            ITeam.Tanner => "phe riêng của Kẻ cầu án",
            ITeam.SerialKiller => "phe riêng của Sát nhân đơn độc",
            ITeam.Arsonist => "phe riêng của Kẻ phóng hỏa",
            ITeam.Thief => "nhóm chờ nhận vai và phe mới",
            _ => "phe có mục tiêu riêng"
        };

        internal const string LoveObjective =
            "<b>Bạn đang được se duyên</b>\n"
            + "Giữ người yêu sống cùng mình. Một người chết do diễn biến thông thường có thể kéo người kia chết theo. "
            + "Hai người là cặp cuối cùng còn sống thì thắng cùng nhau. Người yêu cũng có thể được tính thắng cùng người thuộc phe thắng. "
            + "Liên kết này vẫn có ảnh hưởng khi một trong hai đổi phe.";

        internal static string Describe(IPlayer player, ITeam? previousTeam = null)
        {
            string intro = previousTeam.HasValue
                ? previousTeam.Value == player.Team
                    ? "Bạn vừa đổi vai hoặc kỹ năng. Bạn vẫn thuộc " + TeamLabel(player.Team) + "."
                    : "Bạn đã chuyển từ " + TeamLabel(previousTeam.Value) + " sang " + TeamLabel(player.Team) + "."
                : "Bạn thuộc " + TeamLabel(player.Team) + ".";
            string objective = player.Team switch
            {
                ITeam.Village =>
                    "<b>Để thắng</b>\nCùng làng loại Ma Sói, Sói đầu đàn, Sói con, Sói ẩn mình, Sói băng, Hội viên bí mật, Sát nhân đơn độc và Kẻ phóng hỏa. "
                    + "Quản trò còn kiểm tra những người đang chờ hóa Sói trước khi công bố chiến thắng.\n\n"
                    + "<b>Việc cần làm</b>\nDùng kỹ năng ghi trên lá bài, chia sẻ suy luận và bỏ phiếu tìm kẻ địch. "
                    + "Bảo vệ những người bạn có căn cứ tin là đồng minh. "
                    + "Kẻ chỉ điểm giúp Sói nên cần cảnh giác. Kẻ cầu án muốn bị bỏ phiếu loại, hãy cân nhắc trước khi xử họ.",
                ITeam.Wolf =>
                    "<b>Để thắng</b>\nPhối hợp với đàn Sói làm giảm phe Dân và vượt qua các phe cạnh tranh như Hội kín, "
                    + "Sát nhân đơn độc, Kẻ phóng hỏa. Khi đàn đủ ưu thế và các điều kiện cuối ván được thỏa mãn, Quản trò xử phe Sói thắng.\n\n"
                    + "<b>Việc cần làm</b>\n"
                    + (player.PlayerRole == IRole.Sorcerer
                        ? "Dò tìm Tiên tri và thông tin có lợi cho Sói. Bạn hỗ trợ đàn bằng kỹ năng dò và thảo luận ban ngày."
                        : player.PlayerRole == IRole.SnowWolf
                            ? "Dùng đóng băng để chặn kỹ năng của đối thủ và hỗ trợ đàn. Khi Quản trò chuyển bạn thành Ma Sói, bạn sẽ nhận lượt đi săn."
                            : "Ban đêm chọn mục tiêu cùng đàn trong tin riêng. Ban ngày giữ kín thân phận và hướng cuộc bỏ phiếu có lợi cho Sói.")
                    + "\nNhững Sói Quản trò đã giới thiệu là đồng đội của bạn. Kẻ chỉ điểm cũng theo phe Sói, dù danh tính có thể chưa được biết.",
                ITeam.Cult =>
                    "<b>Để thắng</b>\nCùng Hội kín kết nạp người chơi để kiểm soát những người còn sống. "
                    + "Dân, Sói, Sát nhân đơn độc và Kẻ phóng hỏa đều có thể cản mục tiêu của hội.\n\n"
                    + "<b>Việc cần làm</b>\nMỗi đêm chọn người để kết nạp cùng các hội viên. Ban ngày bảo vệ hội bằng suy luận và lá phiếu. "
                    + "Thợ săn Hội kín là đối thủ nguy hiểm, kết nạp họ có thể khiến hội mất người. "
                    + "Kỹ năng và mục tiêu cũ đã được thay bằng vai Hội viên bí mật.",
                ITeam.Tanner =>
                    "<b>Để thắng</b>\nKhiến cả làng bỏ phiếu loại chính bạn. Bạn có mục tiêu riêng, độc lập với phe Dân và Sói.\n\n"
                    + "<b>Việc cần làm</b>\nTạo nghi ngờ đủ để bị đưa ra xử, đồng thời sống sót đến cuộc bỏ phiếu. "
                    + "Bạn không cần loại một loại nhân vật cụ thể. Bị Sói ăn, bị bắn hoặc chết bởi kỹ năng khác không hoàn thành mục tiêu.",
                ITeam.SerialKiller =>
                    "<b>Để thắng</b>\nGiành kết cục có lợi cho phe riêng của bạn và còn sống lúc được xử thắng. "
                    + "Dân, Sói, Hội kín và Kẻ phóng hỏa đều là đối thủ. Quản trò có thể xử thắng khi còn hai người, "
                    + "nhưng cặp tình nhân và Thợ săn có quy tắc riêng.\n\n"
                    + "<b>Việc cần làm</b>\nMỗi đêm chọn một người để giết. Ban ngày giữ kín thân phận, cân bằng các phe và tránh bị làng bỏ phiếu loại.",
                ITeam.Arsonist =>
                    "<b>Để thắng</b>\nGiành kết cục có lợi cho phe riêng của bạn và còn sống lúc được xử thắng. "
                    + "Dân, Sói, Hội kín và Sát nhân đơn độc đều có thể là đối thủ cần xử lý. "
                    + "Cuối ván còn xét cặp tình nhân, Sát nhân đơn độc và Xạ thủ còn đạn.\n\n"
                    + "<b>Việc cần làm</b>\nBan đêm tẩm dầu để chuẩn bị hoặc châm lửa những mục tiêu đã tẩm. "
                    + "Giữ kín kế hoạch và chú ý Người hộ mệnh có thể rửa dầu hoặc bảo vệ mục tiêu.",
                ITeam.Thief =>
                    "<b>Để thắng</b>\nMục tiêu phụ thuộc vào vai và phe bạn nhận được. "
                    + "Sống sót một mình khi còn ở thân phận hiện tại không tự đem lại chiến thắng.\n\n"
                    + "<b>Việc cần làm</b>\n"
                    + (player.PlayerRole == IRole.Doppelgänger
                        ? "Chọn hình mẫu đêm đầu. Khi họ chết, bạn thừa hưởng vai họ đang mang."
                        : "Chọn người để lấy vai khi Quản trò mở lượt. Chế độ thường có lượt trộm đêm đầu, chế độ mở rộng có quy tắc riêng ghi trên lá bài.")
                    + "\nSau khi nhận vai, đọc hướng dẫn mới để biết đồng đội và đối thủ của mình.",
                _ => "<b>Việc cần làm</b>\nĐọc lá bài và thông báo riêng để theo đúng mục tiêu hiện tại."
            };
            if(player.PlayerRole == IRole.Cursed)
                objective += "\n\n<b>Vai có thể đổi phe</b>\nNếu cuộc tấn công kích hoạt lời nguyền, bạn hóa Ma Sói. Từ khi Quản trò xác nhận chuyển vai, hãy theo mục tiêu phe Sói.";
            if(player.PlayerRole == IRole.WildChild)
                objective += "\n\n<b>Vai có thể đổi phe</b>\nHình mẫu chết sẽ khiến bạn hóa Ma Sói. Quản trò sẽ gửi lại đồng đội và mục tiêu khi chuyển vai.";
            if(player.PlayerRole == IRole.Traitor)
                objective += "\n\n<b>Vai có thể đổi phe</b>\nKhi đàn Sói hết và điều kiện chuyển vai được đáp ứng, bạn hóa Ma Sói. Khi ấy mục tiêu đổi sang giúp phe Sói thắng.";
            if(player.InLove) objective += "\n\n" + LoveObjective;
            if(player.IsDead) intro += "\nBạn đã bị loại và theo dõi phần chơi còn lại.";
            return "<b>Mục tiêu của bạn</b>\n" + intro + "\n\n" + objective;
        }
    }
}
