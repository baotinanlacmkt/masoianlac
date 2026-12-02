using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.ReplyMarkups;
using Werewolf_Node.Helpers;

namespace Werewolf_Node
{
    // Each game owns one public board and one private host panel.
    internal sealed class GameUi
    {
        readonly Werewolf game;
        readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        int boardId, managerId;
        string boardContent, managerContent;
        bool finished, replay;
        int seconds, tickRefreshPending;
        internal long HostId;
        internal string HostName;
        internal string ManagerView = "main";
        internal bool StopWasJoining;
        internal int ManagerMessageId => managerId;
        internal int BoardMessageId => boardId;
        internal int ResultMessageId { get; set; }
        internal int ReplayMessageId => ResultMessageId != 0 ? ResultMessageId : boardId;
        internal string GameId => game.Guid;

        internal GameUi(Werewolf game, User host)
        {
            this.game = game;
            HostId = host.Id;
            HostName = Clean(host.FirstName + " " + host.LastName);
            seconds = Settings.GameJoinTime;
        }

        static string Clean(string value) =>
            (value ?? "").Replace("\n", " ").Replace("\r", " ").Trim();
        static string Name(string value)
        {
            var text = Clean(value);
            return text.Length > 40 ? text.Substring(0, 40) + "…" : text;
        }
        static string Clock(int value) => value <= 0 ? "00:00" : $"{value / 60:00}:{value % 60:00}";

        internal static InlineKeyboardButton Open(string label, string argument) =>
            InlineKeyboardButton.WithUrl(label, "https://t.me/" + Program.Me.Username + "?start=" + argument);
        InlineKeyboardButton Control(string label, string action) =>
            InlineKeyboardButton.WithCallbackData(label, "host|" + game.Guid + "|" + action);
        static InlineKeyboardMarkup Rows(IEnumerable<InlineKeyboardButton[]> rows) =>
            new InlineKeyboardMarkup(rows);

        internal void SetSeconds(int value)
        {
            Interlocked.Exchange(ref seconds, Math.Max(0, value));
            if (value % 10 == 0) Refresh();
        }

        internal void BeginPhase(int duration)
        {
            Interlocked.Exchange(ref seconds, Math.Max(0, duration));
            Refresh();
        }

        internal void Tick()
        {
            if (seconds > 0 && Interlocked.Decrement(ref seconds) % 10 == 0
                && Interlocked.CompareExchange(ref tickRefreshPending, 1, 0) == 0)
                _ = RefreshTickAsync();
        }

        private async Task RefreshTickAsync()
        {
            try { await RefreshAsync(); }
            finally { Interlocked.Exchange(ref tickRefreshPending, 0); }
        }

        internal void Refresh() => RefreshAsync().GetAwaiter().GetResult();

        internal async Task RefreshAsync(bool openManager = false)
        {
            await gate.WaitAsync();
            try
            {
                var players = game.Snapshot();
                var rows = new List<InlineKeyboardButton[]>();
                string text;
                if (finished)
                {
                    text = "🏮 Hết ván. Đứng dậy, lau mặt.\n" + (replay
                        ? "Muốn chơi lại thì bấm Chơi ván nữa. Không thì xéo."
                        : "Gõ /choi trong nhóm mà mở ván mới.");
                    if (replay) rows.Add(new[] {
                        InlineKeyboardButton.WithCallbackData("🔁 Chơi ván nữa", "again|" + game.Guid) });
                }
                else if (game.IsJoining && !game.KillTimer)
                {
                    var missing = Math.Max(0, Settings.MinPlayers - players.Length);
                    var ready = players.Count(p => p.HasPM);
                    var roster = string.Join(", ", players.Take(12).Select(p => Name(p.Name) + (p.HasPM ? " ✅" : " ⚠️")));
                    if (players.Length > 12) roster += $" +{players.Length - 12} mạng nữa";
                    text = $"🏮 SÂN ĐÌNH · {players.Length}/{Settings.MaxPlayers} ghế\n"
                        + $"Chủ phòng: {HostName} · Bộ vai: {game.DeckName}\n\n"
                        + (missing > 0
                            ? $"Thiếu {missing} mạng nữa mới mở ván. Đứng nhìn à?\n"
                            : "Đủ ghế rồi. Bấm Bắt đầu đi, đừng để cả làng ngồi chờ.\n")
                        + $"⏳ Còn {Clock(seconds)} là đóng cổng. Vào muộn thì nghe kể.\n"
                        + $"Có mặt: {roster}\n"
                        + $"Sẵn sàng {ready}/{players.Length}. ⚠️ là chưa mở tin riêng — đứa đó sẽ không nhận được vai.";
                    if (missing == 0)
                        rows.Add(new[] { InlineKeyboardButton.WithCallbackData("▶️ Bắt đầu ngay", "begin|" + game.Guid) });
                    rows.Add(new[] { Open("🙋 Tham gia", "join" + Program.ClientId + game.Guid) });
                    rows.Add(new[] {
                        InlineKeyboardButton.WithCallbackData("⏳ +60 giây", "extend|" + game.Guid),
                        InlineKeyboardButton.WithCallbackData("📣 Gọi làng", "invite|" + game.Guid) });
                    rows.Add(new[] { Open("📖 Cách chơi", "help" + game.Guid), Open("⚙️ Quản lý bàn", "manage" + game.Guid) });
                }
                else if (game.IsInitializing || game.IsJoining && game.KillTimer)
                {
                    text = "🏮 Đang chia bài. Mở tin riêng ra mà nhận vai. Đứa nào chưa mở thì ngồi ngoài nhìn.";
                }
                else
                {
                    var phase = game.Time == Werewolf.GameTime.Night ? $"🌙 ĐÊM {game.GameDay}"
                        : game.Time == Werewolf.GameTime.Lynch ? $"🗳 XỬ ÁN · NGÀY {game.GameDay}" : $"☀️ NGÀY {game.GameDay}";
                    text = (game.Paused ? "⏸ TẠM DỪNG" : game.ShotSeconds > 0 ? "🏹 PHÁT BẮN CUỐI" : phase)
                        + "\n"
                        + (game.Paused ? "Chờ chủ phòng mở lại. Ngồi im."
                            : game.ShotSeconds > 0 ? $"Thợ săn còn {Clock(game.ShotSeconds)} để chọn trong tin riêng."
                            : seconds > 0 ? $"{Clock(seconds)} nữa là hết giờ."
                            : "Đang kiểm phiếu. Đừng thở mạnh.")
                        + $"\nCòn sống {players.Count(p => !p.PubliclyDead)}/{players.Length}\n"
                        + string.Join(", ", players.Where(p => !p.PubliclyDead).Select(p => Name(p.Name)));
                    var dead = players.Where(p => p.PubliclyDead).ToArray();
                    if (dead.Length > 0)
                        text += "\nĐã ngỏm: " + string.Join(", ", dead.Select(p =>
                            Name(p.Name) + (game.ShowRolesOnDeath ? " (" + Program.RoleName(p.PlayerRole) + ")" : "")));
                    if (!game.Paused)
                    {
                        var label = game.Time == Werewolf.GameTime.Lynch ? "🗳 Vào xiên"
                            : game.Time == Werewolf.GameTime.Night ? "🩸 Mở tin riêng" : "🤫 Xem vai";
                        if (game.ShotSeconds > 0) label = "🏹 Bắn đi";
                        var command = game.ShotSeconds == 0 && game.Time == Werewolf.GameTime.Day ? "vai" : "turn" + game.Guid;
                        rows.Add(new[] { Open(label, command) });
                    }
                }
                var board = await Upsert(game.ChatId, boardId, boardContent, text, Rows(rows));
                boardId = board.Id;
                boardContent = board.Content;
                if (!finished) RoomJournal.Track(game, boardId, HostId, managerId);
                if (openManager || managerId != 0)
                {
                    var manager = Manager(players.Length);
                    var saved = await Upsert(HostId, managerId, managerContent, manager.Text, manager.Markup);
                    managerId = saved.Id;
                    managerContent = saved.Content;
                    if (!finished) RoomJournal.Track(game, boardId, HostId, managerId);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Chưa cập nhật được bảng ván: " + e.GetType().Name);
            }
            finally { gate.Release(); }
        }

        (string Text, InlineKeyboardMarkup Markup) Manager(int count)
        {
            var rows = new List<InlineKeyboardButton[]>();
            string text = "⚙️ Bảng điều khiển · " + Clean(game.ChatGroup) + "\n";
            if (finished)
                return (text + "Ván xong rồi. Dẹp bảng.", Rows(rows));
            if (ManagerView == "stop" && StopWasJoining != game.IsJoining)
                ManagerView = "main";
            if (ManagerView == "stop")
            {
                text += game.IsJoining ? "Đóng sảnh chờ? Đứa nào đang ngồi sẽ bị đá ra." : "Dừng ván giữa chừng?\nVán chết ngay tại đây, không cứu được.";
                rows.Add(new[] { Control(game.IsJoining ? "☠️ Đóng sảnh" : "☠️ Dừng ván", "end"),
                    Control(game.IsJoining ? "Thôi, giữ lại" : "Thôi, chơi tiếp", "back") });
            }
            else if (ManagerView == "config" && game.IsJoining)
            {
                text += Program.Rules(game) + "\nChỉnh gì thì chỉnh, xong tự lưu cho ván sau. Đừng có hỏi lại.";
                var pace = (game.NightSeconds, game.DaySeconds, game.VoteSeconds) switch
                {
                    (30, 60, 30) => "Nhanh",
                    (45, 90, 40) => "Thong thả",
                    _ => "Tùy chỉnh"
                };
                rows.Add(new[] { Control("Bộ vai · " + (game.GameMode == Shared.GameMode.Chaos ? "Hỗn loạn" : game.AdvancedRoles ? "Nâng cao" : "Theo số người"), "roles") });
                rows.Add(new[] { Control("Nhịp · " + pace, "pace") });
                rows.Add(new[] { Control("Lật vai khi chết · " + (game.ShowRolesOnDeath ? "Có" : "Không"), "death") });
                rows.Add(new[] { Control("Bỏ phiếu · " + (game.SecretLynch ? "Kín" : "Công khai"), "ballot") });
                rows.Add(new[] { Control("← Quay lại", "back") });
            }
            else
            {
                text += "Chủ phòng: " + HostName;
                if (game.IsJoining)
                {
                    text += $"\n{count} mạng đang ngồi.";
                    if (count >= Settings.MinPlayers && !game.KillTimer)
                        rows.Add(new[] { Control("🎬 Mở màn", "begin") });
                    else text += game.KillTimer ? "\nSảnh đang đóng." : $"\nThiếu {Settings.MinPlayers - count} mạng nữa.";
                    if (!game.KillTimer) rows.Add(new[] { Control("⏳ Thêm 60 giây", "extend") });
                    rows.Add(new[] { Control("⚙️ Cài đặt ván", "config") });
                }
                else if (game.IsInitializing) text += "\nĐang chia bài. Đợi.";
                else if (game.IsRunning)
                    rows.Add(new[] { Control(game.Paused ? "▶️ Chạy tiếp" : "⏸ Tạm dừng", game.Paused ? "resume" : "pause") });
                rows.Add(new[] { Control(game.IsJoining ? "☠️ Đóng sảnh" : "☠️ Dừng ván", "stop") });
            }
            return (text, Rows(rows));
        }

        static async Task<(int Id, string Content)> Upsert(long chat, int id, string previous,
            string text, InlineKeyboardMarkup markup)
        {
            string content = text + "\n" + string.Join("\n", markup.InlineKeyboard.SelectMany(r => r)
                .Select(b => b.Text + "|" + b.CallbackData + "|" + b.Url));
            if (id != 0 && previous == content) return (id, previous);
            if (id != 0)
            {
                try
                {
                    await Program.Bot.EditMessageTextAsync(chat, id, text, replyMarkup: markup);
                    return (id, content);
                }
                catch (ApiRequestException e) when (e.Message.Contains("message is not modified"))
                { return (id, content); }
                catch (ApiRequestException e) when (e.Message.Contains("message to edit not found")
                    || e.Message.Contains("message can't be edited"))
                { /* Recreate only if this particular message is no longer editable. */ }
            }
            var message = await Program.Bot.SendTextMessageAsync(chat, text, replyMarkup: markup,
                disableWebPagePreview: true);
            return (message.MessageId, content);
        }

        internal void Finish(bool allowReplay = false)
        {
            finished = true;
            replay = replay || allowReplay;
            Refresh();
        }

        internal async Task Transfer(User next)
        {
            await gate.WaitAsync();
            try
            {
                if (finished || HostId == next.Id) return;
                if (managerId != 0) await Program.ClearButtons(HostId, managerId);
                HostId = next.Id;
                HostName = Clean(next.FirstName + " " + next.LastName);
                managerId = 0;
                managerContent = null;
                ManagerView = "main";
            }
            finally { gate.Release(); }
            await RefreshAsync(openManager: true);
        }

        internal async Task OpenReplay()
        {
            if (ResultMessageId != 0)
            {
                try
                {
                    await Program.Bot.EditMessageReplyMarkupAsync(game.ChatId, ResultMessageId,
                        new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("Chơi ván nữa", "again|" + game.Guid)));
                    return;
                }
                catch { ResultMessageId = 0; }
            }
            Finish(allowReplay:true);
        }

        internal async Task CloseReplay()
        {
            replay = false;
            if (ResultMessageId != 0)
                await Program.ClearButtons(game.ChatId, ResultMessageId);
            await RefreshAsync();
        }
    }
}
