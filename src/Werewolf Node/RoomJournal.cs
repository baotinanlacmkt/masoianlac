using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Database;
using Telegram.Bot;
using Telegram.Bot.Exceptions;

namespace Werewolf_Node
{
    internal static class RoomJournal
    {
        internal record Entry(long Chat, string Game, int DatabaseId, int Board, long Host, int Panel);
        static readonly ConcurrentDictionary<string, Entry> active = new();
        static string Folder => Path.Combine(WWContext.UserDirectory, "active-rooms");

        internal static void Track(Werewolf game, int board, long host, int panel)
        {
            if (board <= 0 || game.Removed != 0) return;
            var entry = new Entry(game.ChatId, game.Guid, game.GameId, board, host, panel);
            if (active.TryGetValue(game.Guid, out var last) && entry == last) return;
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, game.Guid + ".json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(entry));
            File.Move(path + ".tmp", path, true);
            active[game.Guid] = entry;
        }

        internal static void Close(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            active.TryRemove(id, out _);
            var path = Path.Combine(Folder, id + ".json");
            if (File.Exists(path)) File.Delete(path);
        }

        internal static async Task Recover()
        {
            Directory.CreateDirectory(Folder);
            foreach (var path in Directory.GetFiles(Folder, "*.json"))
            {
                try
                {
                    var entry = JsonSerializer.Deserialize<Entry>(File.ReadAllText(path));
                    if (entry == null || active.ContainsKey(entry.Game)) continue;
                    using var db = new WWContext();
                    var game = db.Games.Find(entry.DatabaseId);
                    string message = game?.TimeEnded != null && game.Winner != "Interrupted"
                        ? "🏮 Ván đã kết thúc và kết quả đã được lưu. Admin gõ /choi để mở bàn mới."
                        : "🏮 Quản trò vừa khởi động lại. Bàn cũ đã đóng, ván dở không tính thắng thua. Admin gõ /choi để mở bàn mới.";
                    if (game != null && !game.TimeEnded.HasValue)
                    {
                        game.TimeEnded = DateTime.Now;
                        game.Winner = "Interrupted";
                        db.SaveChanges();
                    }
                    try { await Program.Bot.EditMessageTextAsync(entry.Chat, entry.Board, message); }
                    catch (ApiRequestException e) when (e.Message.Contains("message is not modified")) { }
                    catch (ApiRequestException e) when (e.ErrorCode == 400) { await Program.Bot.SendTextMessageAsync(entry.Chat, message); }
                    if (entry.Panel > 0) await Program.ClearButtons(entry.Host, entry.Panel);
                    File.Delete(path);
                }
                catch (Exception e) { Console.WriteLine("Chưa đóng được bàn cũ: " + e.GetType().Name); }
            }
        }
    }
}
