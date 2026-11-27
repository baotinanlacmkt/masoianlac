using Werewolf_Node.Models;

namespace Werewolf_Node
{
    internal static class RoleGuidance
    {
        internal const string LoveObjective = "Se duyên không đổi phe. Khi một người bị loại, người kia có thể chết theo. Mỗi người thắng theo phe của mình.";
        internal static string Describe(IPlayer player, ITeam? previousTeam = null)
        {
            var objective = player.Team == ITeam.Wolf
                ? "<b>Người Xấu</b> · Đưa số Người Xấu còn sống lên bằng hoặc nhiều hơn số Người Tốt."
                : "<b>Người Tốt</b> · Loại hết Người Xấu.";
            return objective + (player.InLove ? "\n" + LoveObjective : "");
        }
    }
}
