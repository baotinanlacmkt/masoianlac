using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Database;
using Werewolf_Node.Models;
using Shared;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using Werewolf_Node.Helpers;

namespace Werewolf_Node
{
    internal static class Program
    {
        internal static readonly Random R = Random.Shared;
        internal static readonly string ClientId = Guid.NewGuid().ToString("N").Substring(0,16);
        internal static readonly Dictionary<string,LangFile> Languages = new Dictionary<string,LangFile>();
        internal static XDocument English;
        internal static TelegramBotClient Bot;
        internal static User Me;
        internal const long ErrorGroup = long.MinValue;
        internal static FileVersionInfo Version => FileVersionInfo.GetVersionInfo(typeof(Program).Assembly.Location);
        static readonly ConcurrentDictionary<long,Werewolf> games = new ConcurrentDictionary<long,Werewolf>();
        static readonly SemaphoreSlim[] openingGates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
        static readonly object membership = new();
        static readonly ConcurrentDictionary<long,GameUi> lastFinished = new ConcurrentDictionary<long,GameUi>();
        static readonly ConcurrentDictionary<long,(string GameId, int MessageId, bool Confirming)> abilityPrompts = new();
        static readonly SemaphoreSlim buttonCleanup = new SemaphoreSlim(1, 1);
        static readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string[] commands = {"choi","lang","vai","luot","sovai","luat","quantri"};
        static readonly string[] hints = {"Mở hoặc tìm ván của nhóm","Xem bảng trạng thái ván","Xem riêng lá bài của bạn","Mở lượt hành động của bạn","Tra cứu 47 vai","Học cách chơi và xem luật ván","Quản lý ván trong tin riêng"};
        static void Main()
        {
            using var instance = new Mutex(true, "MaSoiHoiBan_DangChay", out var first);
            if(!first){Console.WriteLine("Bot đã mở trên máy này. Hãy dùng cửa sổ đang chạy.");return;}
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
            try { Run().GetAwaiter().GetResult(); }
            catch(Exception e) { Console.Error.WriteLine("Không thể khởi động: " + SafeMessage(e)); Environment.ExitCode=1; }
        }

        static string SafeMessage(Exception error)
        {
            var token=Environment.GetEnvironmentVariable("MASOI_TOKEN");
            var reason=error.GetBaseException().Message;
            return string.IsNullOrEmpty(token)?reason:reason.Replace(token,"[token]");
        }

        static async Task Run()
        {
            foreach(var path in Directory.GetFiles(Path.Combine(root,"Languages"),"*.xml"))
                Languages[Path.GetFileNameWithoutExtension(path)] = new LangFile(path);
            UpdateVietnameseRoleText(Languages["Vietnamese"].Doc);
            English = Languages["English"].Doc;
            WWContext.Initialize();
            Bot = new TelegramBotClient(Environment.GetEnvironmentVariable("MASOI_TOKEN"));
            Me = await Bot.GetMeAsync();
            await RoomJournal.Recover();
            await ChatModeration.RestoreInactive();
            _ = ChatModeration.RecoveryLoop();
            await Bot.SetMyCommandsAsync(commands.Select((c,i)=>new BotCommand {Command=c,Description=hints[i]}));
            Console.WriteLine("Bot đang chạy: @" + Me.Username);
            int offset=0;
            while(true)
            {
                Update[] updates;
                try { updates=await Bot.GetUpdatesAsync(offset:offset,timeout:20,allowedUpdates:new[]{UpdateType.Message,UpdateType.EditedMessage,UpdateType.CallbackQuery}); }
                catch(Telegram.Bot.Exceptions.ApiRequestException e) when(e.ErrorCode==409 || e.ErrorCode==401) { throw; }
                catch(Exception e) {Console.WriteLine("Chờ kết nối: "+e.GetType().Name); await Task.Delay(3000); continue;}
                if (updates.Length == 0) continue;
                // Each room consumes its updates in Telegram order. Different rooms can progress together.
                var lanes = updates.GroupBy(UpdateRoom).ToArray();
                await Parallel.ForEachAsync(lanes, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (lane, token) =>
                {
                    foreach (var update in lane)
                    {
                        try
                        {
                            if (update.CallbackQuery != null) await Click(update.CallbackQuery);
                            else
                            {
                                var message = update.Message ?? update.EditedMessage;
                                if (message?.From == null) continue;
                                if (message.Chat.Id < 0)
                                {
                                    using var roster = new WWContext();
                                    TrackMember(roster, message.Chat.Id, message.From);
                                    foreach (var joined in message.NewChatMembers ?? Array.Empty<User>())
                                        TrackMember(roster, message.Chat.Id, joined);
                                    if (message.LeftChatMember is { } left && roster.Set<VillageMember>().Find(message.Chat.Id,left.Id) is { } entry)
                                        roster.Remove(entry);
                                    roster.SaveChanges();
                                }
                                games.TryGetValue(message.Chat.Id, out var room);
                                if (!await ChatModeration.HandleMessage(room, message) && update.Message != null)
                                    await Command(message);
                            }
                        }
                        catch (Exception error) { Console.WriteLine("Lỗi xử lý: " + SafeMessage(error)); }
                    }
                });
                offset = updates[^1].Id + 1;
            }
        }

        static void TrackMember(WWContext db, long chat, User user)
        {
            if (user.IsBot) return;
            var member = db.Set<VillageMember>().Find(chat,user.Id);
            if (member == null)
            {
                member = new VillageMember { ChatId=chat, UserId=user.Id };
                db.Add(member);
            }
            member.Label = string.IsNullOrWhiteSpace(user.Username) ? user.FirstName : "@" + user.Username;
        }

        static async Task AnnounceLobby(long chat, User host)
        {
            using var db = new WWContext();
            TrackMember(db,chat,host);
            db.SaveChanges();
            var mentions = db.Set<VillageMember>().Where(m=>m.ChatId==chat && m.UserId!=host.Id)
                .OrderBy(m=>m.UserId).AsEnumerable().Select(m=>Mention(m.UserId,m.Label)).ToArray();
            var heading = $"🔔 Loa loa, dân làng ơi! Trưởng phòng {Mention(host.Id,host.FirstName)} đã mở bàn!";
            const string invite = "Mau tề tựu về đình, lần theo dấu chân lạ và tìm ra kẻ đội lốt dân lành! 🐾 Gõ /lang để vào bàn.";
            if (mentions.Length == 0) await Send(heading+"\nKính mời các con dân trong làng! "+invite,chat);
            foreach (var batch in mentions.Chunk(20))
                await Send(heading+"\nKính mời các con dân trong làng "+string.Join(", ",batch)+"! "+invite,chat);
        }

        internal static string Mention(long id,string label) =>
            $"<a href=\"tg://user?id={id}\">{System.Net.WebUtility.HtmlEncode(label ?? id.ToString())}</a>";

        static long UpdateRoom(Update update)
        {
            var query = update.CallbackQuery;
            var message = query?.Message ?? update.Message ?? update.EditedMessage;
            if (message == null || message.Chat.Id < 0) return message?.Chat.Id ?? 0;
            var data = query?.Data ?? message.Text ?? "";
            var explicitRoom = data.StartsWith("/start ") || query != null
                ? games.Values.FirstOrDefault(g => data.Contains(g.Guid, StringComparison.Ordinal)) : null;
            return explicitRoom?.ChatId ?? Mine(query?.From.Id ?? message.From?.Id ?? 0)?.ChatId ?? message.Chat.Id;
        }

        internal static bool IsGameActive(string id) => games.Values.Any(g => g.Guid == id && g.IsRunning);

        internal static void RemoveGame(Werewolf g, bool allowReplay = false)
        {
            if (g == null || Interlocked.Exchange(ref g.Removed, 1) != 0) return;
            g.IsRunning = false;
            g.IsJoining = false;
            g.MessageQueueing = false;
            try
            {
                g.FlushPublic();
                g.MarkInterrupted();
                foreach (var player in g.Snapshot())
                {
                    player.CurrentQuestion = null;
                    CloseAbility(player.Id, g.Guid);
                }
                ChatModeration.Forget(g.ChatId);
                g.Ui?.Finish();
                if (allowReplay && g.Ui != null) lastFinished[g.ChatId] = g.Ui;
            }
            finally
            {
                try { RoomJournal.Close(g.Guid); }
                finally { ((ICollection<KeyValuePair<long,Werewolf>>)games).Remove(new(g.ChatId, g)); }
            }
            if (allowReplay && g.Ui != null)
                g.Ui.OpenReplay().GetAwaiter().GetResult();
        }

        internal static async Task<T> SendWithBackoff<T>(Func<Task<T>> send)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return await send(); }
                catch (Telegram.Bot.Exceptions.ApiRequestException ex) when (ex.ErrorCode == 429 && attempt < 2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, ex.Parameters?.RetryAfter ?? 1)));
                }
            }
        }

        internal static async Task<Message> Send(string message,long id,bool clearKeyboard=false,InlineKeyboardMarkup customMenu=null,Werewolf game=null,bool notify=false,bool preview=false)
        {
            if(id==ErrorGroup) {Console.Error.WriteLine(message);return null;}
            IReplyMarkup markup=clearKeyboard ? (IReplyMarkup)new ReplyKeyboardRemove() : customMenu;
            return await SendWithBackoff(() => Bot.SendTextMessageAsync(id,message,parseMode:ParseMode.Html,replyMarkup:markup,disableWebPagePreview:!preview,disableNotification:notify));
        }

        internal static async Task SendPlayerCard(Werewolf game, IPlayer player, ITeam? previousTeam = null)
        {
            var visible = player.PlayerRole == IRole.Fool ? IRole.Seer : player.PlayerRole;
            var description = RoleName(visible) + "\n" + Card(visible.ToString(), "Book");
            await SendRoleCard(player.Id, player.PlayerRole, description);
            var goal = player.PlayerRole is IRole.Mason or IRole.Beholder ? game.GetRoleInfo(player.PlayerRole) : "";
            if (previousTeam.HasValue)
                goal += "\nBạn vừa nhận vai mới. Phe hiện tại: " + (player.Team == ITeam.Wolf ? "Người Xấu." : "Người Tốt.");
            if (player.InLove) goal += "\n" + RoleGuidance.LoveObjective;
            if (player.Team == ITeam.Wolf)
                goal += "\nĐồng đội còn sống: " + string.Join(", ", game.Players.Where(p => !p.IsDead && p.Id != player.Id && p.Team == ITeam.Wolf).Select(p => System.Net.WebUtility.HtmlEncode(p.Name)).DefaultIfEmpty("chỉ có bạn"));
            if (!string.IsNullOrWhiteSpace(goal)) await Send(goal.Trim(), player.Id);
        }

        static readonly ConcurrentDictionary<string, string> photoIds = new();
        static readonly ConcurrentDictionary<string, SemaphoreSlim> firstPhotoUploads = new();

        static async Task<Message> SendArtwork(long chat, string folder, string filename,
            string caption, InlineKeyboardMarkup menu = null)
        {
            var path = Path.Combine(root, "media", folder, filename);
            async Task<Message> SendCached(string fileId)
            {
                try
                {
                    return await SendWithBackoff(() => Bot.SendPhotoAsync(chat, new InputFileId(fileId),
                        caption: caption, parseMode: ParseMode.Html, replyMarkup: menu));
                }
                catch (Telegram.Bot.Exceptions.ApiRequestException error) when (error.ErrorCode == 400 &&
                    (error.Message.Contains("file identifier", StringComparison.OrdinalIgnoreCase) ||
                     error.Message.Contains("FILE_REFERENCE", StringComparison.OrdinalIgnoreCase)))
                {
                    ((ICollection<KeyValuePair<string, string>>)photoIds)
                        .Remove(new KeyValuePair<string, string>(path, fileId));
                    return null;
                }
            }

            if (photoIds.TryGetValue(path, out var cached))
            {
                var sent = await SendCached(cached);
                if (sent != null) return sent;
            }

            var gate = firstPhotoUploads.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            try
            {
                if (photoIds.TryGetValue(path, out cached))
                {
                    var sent = await SendCached(cached);
                    if (sent != null) return sent;
                }
                var result = await SendWithBackoff(async () =>
                {
                    using var image = System.IO.File.OpenRead(path);
                    return await Bot.SendPhotoAsync(chat, new InputFile(image, filename),
                        caption: caption, parseMode: ParseMode.Html, replyMarkup: menu);
                });
                var fileId = result.Photo?.LastOrDefault()?.FileId;
                if (!string.IsNullOrEmpty(fileId)) photoIds[path] = fileId;
                return result;
            }
            finally { gate.Release(); }
        }

        internal static async Task<Message> SendRoleCard(long id, IRole role, string description,
            bool catalog = false, InlineKeyboardMarkup menu = null)
        {
            var visibleRole = !catalog && role == IRole.Fool ? IRole.Seer : role;
            var filename = visibleRole == IRole.Doppelgänger ? "Doppelganger.jpg" : visibleRole + ".jpg";
            try
            {
                bool fits = description.Length <= 1024;
                var photo = await SendArtwork(id, "roles", filename, fits ? description : null, fits ? menu : null);
                if (fits) return photo;
            }
            catch (Exception error)
            {
                Console.WriteLine("Ảnh vai chưa gửi được: " + error.GetType().Name);
            }
            return await Send(description, id, customMenu: menu);
        }

        internal static async Task SendEvent(long chat, string text, string artwork)
        {
            if (text.Length <= 1024)
            {
                try
                {
                    var filename = artwork + ".jpg";
                    await SendArtwork(chat, "events", filename, text);
                    return;
                }
                catch (Exception error)
                {
                    Console.WriteLine("Ảnh diễn biến chưa gửi được: " + error.GetType().Name);
                }
            }

            try
            {
                await Send(text, chat);
            }
            catch (Exception error)
            {
                Console.WriteLine("Thông báo diễn biến chưa gửi được: " + error.GetType().Name);
            }
        }

        static Task<Message> Say(long id,string text,params InlineKeyboardButton[] keys) =>
            Bot.SendTextMessageAsync(id,text,replyMarkup:keys.Length==0?null:new InlineKeyboardMarkup(keys));
        static InlineKeyboardButton Open(string title,string cmd) =>
            InlineKeyboardButton.WithUrl(title,"https://t.me/"+Me.Username+"?start="+cmd);
        static Werewolf Mine(long uid) => games.Values.FirstOrDefault(g=>g.Snapshot().Any(p=>p.Id==uid));
        internal static string Rules(Werewolf g) => g==null ? "Mỗi đứa một vai. Đêm làm việc kín, ngày cãi nhau, chiều bỏ phiếu. Chỉ đứa còn sống và đứng đúng phe thắng mới được 1 điểm. Muốn chơi thì gõ /choi." :
            $"Luật ván • {g.ChatGroup}\nBộ vai: {g.DeckName}.\nĐêm đầu {g.NightSeconds+15}s · đêm sau {g.NightSeconds}s · cãi nhau tối đa {g.DaySeconds}s (còn ≤5 mạng thì cắt ngắn) · bỏ phiếu tối đa {g.VoteSeconds}s.\nPhiếu {(g.SecretLynch?"kín":"công khai")}. Chết thì {(g.ShowRolesOnDeath?"lật bài":"giấu mặt")}. Trượt hai lượt bầu liên tiếp là bị tống cổ.";
        internal static Task<Message> SendHowToPlay(long chat, Werewolf room)
        {
            const string guide = """
                🐺 <b>MA SÓI · LUẬT CỦA LÀNG</b>

                <i>Làng có sói. Sói biết mặt nhau, còn dân làng thì không. Đêm đêm lại có đèn tắt mãi mãi. Chiều chiều cả làng phải chỉ tay vào một người. Chỉ sai là tự tay chôn người vô tội.</i>

                🔔 <b>1. Gõ mõ tập hợp</b>
                • Ai trong nhóm cũng gõ được /choi để mở bàn. Người mở bàn là <b>trưởng phòng</b> và tự có tên trong làng.
                • Người khác bấm <b>🙋 Tham gia</b>, mở tin riêng với Quản trò, rồi bấm <b>Start</b> nếu Telegram hỏi. Tên có ✅ là đã sẵn sàng. Tên có ⚠️ là chưa mở tin riêng, nên sẽ không nhận được vai.
                • Đủ 5 người, trưởng phòng bấm <b>▶️ Bắt đầu ngay</b>. Mỗi người nhận một lá bài riêng ghi phe, kỹ năng, điều kiện thắng. Giữ kín; nói thật hay nói dối là quyền của bạn.

                🌙 <b>2. Đêm xuống: kẻ thức, người ngủ</b>
                • Ai có việc ban đêm được Quản trò gọi trong tin riêng (Tiên tri soi, Người hộ mệnh che chở…). Chọn trước khi hết giờ; lỡ đóng thì gõ /luot.
                • Đàn Sói bàn nhau chọn con mồi. Cả đàn chỉ có <b>một vết cắn</b> mỗi đêm. Sát nhân đơn độc và Kẻ phóng hỏa đi săn theo cách riêng.
                • Ở phòng từ 6 người, một Dân làng có thể tỉnh dậy thành <b>Cương Thi</b> vào đầu đêm 2 hoặc đêm 3 (mỗi mốc 50%). <b>Người hùng cảm tử</b> có 30% cơ hội lao ra chết thay người sắp bị Sói cắn. Vai có thể đổi giữa ván; mở /vai để xem phe hiện tại.

                ☀️ <b>3. Trời sáng: cả làng ra đình</b>
                • Bản tin sáng cho biết ai không còn thức dậy.
                • Đừng theo người nói to nhất. Hãy hỏi những câu buộc người ta phải nhớ: “Hôm qua bạn nghi anh thợ rèn. Sao sáng nay lại đổi ý?” Kẻ nói dối hay quên lời mình đã nói.
                • Đến giờ xử, bấm <b>🗳 Vào xiên</b> và chọn người trong tin riêng. Ai nhiều phiếu nhất bị xử; hòa ở vị trí đầu thì không ai bị xử. Nếu có người dùng kỹ năng <b>Hòa giải</b>, làng ngừng xử án đến hết ngày.
                • Đã nhận phiếu mà bỏ lỡ hai lần bầu chính liên tiếp thì bị loại vì vắng mặt.

                🏮 <b>4. Ai còn nghe được hồi mõ cuối?</b>
                • <b>Người Tốt</b> thắng khi loại hết Người Xấu.
                • <b>Người Xấu</b> thắng khi số Người Xấu còn sống bằng hoặc nhiều hơn số Người Tốt.
                • Cả làng cùng bị loại thì ván hòa.
                • Nếu làng bỏ phiếu xử <b>Thằng chán đời</b>, Người Xấu thắng ngay, kể cả khi hắn là người xấu cuối cùng. Hắn chết vì Sói, lửa, súng hay vì người yêu chết theo thì không tính.
                • Chỉ ai <b>còn sống và thuộc phe thắng</b> mới thắng và được cộng 1 điểm vào bảng xếp hạng làng. Những người còn lại đều thua.

                👻 <b>Khi bạn đã bị loại</b>
                Người chết không được nói: từ lúc bị công bố, tin nhắn của bạn trong nhóm sẽ bị xóa đến hết ván. Cứ ngồi xem và giữ kín manh mối. Nếu nhận lượt kỹ năng cuối, hãy quyết định trước khi hết giờ.

                📜 /lang tìm bảng ván · /vai đọc lại lá bài · /luot mở lượt đang chờ · /sovai tra cứu đủ 47 vai · /luat đọc lại luật này
                """;
            var settings = room == null
                ? "Mặc định, phòng 5–7 người dùng bộ Cơ bản. Từ 8 người dùng bộ Nâng cao. Chủ phòng có thể chọn Nâng cao cho phòng nhỏ."
                : System.Net.WebUtility.HtmlEncode(Rules(room));
            return Send(guide + "\n\n<b>Luật phòng</b>\n" + settings, chat);
        }

        static async Task<string> OpenLobby(Chat chat, User host, string replayId = null, int messageId = 0)
        {
            long id = chat.Id;
            var gate = openingGates[(int)((ulong)id % (ulong)openingGates.Length)];
            await gate.WaitAsync();
            try
            {
                if (games.TryGetValue(id, out var active))
                    return $"Nhóm đã có bàn do {active.Ui.HostName} quản lý. Gõ /lang để xem bàn hiện tại.";
                if (replayId != null)
                {
                    if (!lastFinished.TryGetValue(id, out var previous) || previous.GameId != replayId || previous.ReplayMessageId != messageId)
                        return "Nút này thuộc ván cũ. Gõ /choi để mở bàn mới.";
                    var member = await ChatModeration.Member(id, host.Id);
                    if ((string)member["status"] is not ("creator" or "administrator" or "member") &&
                        !((string)member["status"] == "restricted" && (bool?)member["is_member"] == true))
                        return "Bạn cần là thành viên của nhóm để mở bàn.";
                }
                var readiness = await ChatModeration.Readiness(id, chat.Type);
                if (readiness != null) return readiness;
                using(var db=new WWContext()){
                    if(!db.Groups.Any(x=>x.GroupId==id)){
                        var grp=new Group{GroupId=id,Name=chat.Title,Language="Vietnamese",BotInGroup=true,MaxPlayers=35,DayTime=60,NightTime=30,LynchTime=30,ShowRolesEnd="All",Flags=(long)(GroupDefaults.LoadDefaults() & ~GroupConfig.Update)};
                        grp.AddFlag(GroupConfig.AllowArsonist);grp.AddFlag(GroupConfig.EnableSecretLynch);grp.RemoveFlag(GroupConfig.ShowRolesDeath);
                        db.Groups.Add(grp);db.SaveChanges();
                    }
                }
                Werewolf room;
                lock (membership)
                {
                    if (Mine(host.Id) != null) return "Bạn đang ở một ván khác.";
                    room = new Werewolf(id, host, chat.Title, GameMode.Normal);
                if (!room.MessageQueueing) return "Chưa mở được bàn. Hãy thử lại bằng /choi.";
                    lock (room.InputGate) room.AddPlayer(host);
                    games[id] = room;
                }
                if (lastFinished.TryRemove(id, out var oldBoard)) await oldBoard.CloseReplay();
                await room.Ui.RefreshAsync(openManager:true);
                // Trưởng phòng tự vào làng khi mở bàn. Gửi được bảng quản lý vào tin riêng
                // nghĩa là Quản trò nhắn riêng được cho họ, nên đánh dấu Sẵn sàng luôn.
                if (room.Ui.ManagerMessageId != 0)
                {
                    var owner = room.Snapshot().FirstOrDefault(p => p.Id == host.Id);
                    if (owner != null && !owner.HasPM)
                    {
                        owner.HasPM = true;
                        await room.Ui.RefreshAsync();
                    }
                }
                return null;
            }
            finally { gate.Release(); }
        }

        static async Task Command(Message m)
        {
            if(m.Text==null || !m.Text.StartsWith("/")) return;
            var parts=m.Text.Trim().Split(new[]{' '},2);
            var word=parts[0].Split('@');
            if(word.Length>1 && !String.Equals(word[1],Me.Username,StringComparison.OrdinalIgnoreCase)) return;
            var cmd=word[0].TrimStart('/').ToLowerInvariant();
            long id=m.Chat.Id,uid=m.From.Id;
            bool pm=m.Chat.Type==ChatType.Private;
            games.TryGetValue(id,out var game);
            if(cmd=="start" && pm){
                var arg=parts.Length==2?parts[1]:"";
                if(arg.StartsWith("join")){
                    if (!arg.StartsWith("join"+ClientId)) { await Say(id,"Sảnh này đã hết hiệu lực. Mở sảnh hiện tại trong nhóm nhé."); return; }
                    var target=games.Values.FirstOrDefault(g=>g.Guid==arg.Substring(4+ClientId.Length));
                    if(target==null || !target.IsJoining){await Say(id,"Sảnh đã đóng. Gõ /lang trong nhóm để xem ván.");return;}
                    var already=Mine(uid);
                    if(already!=null){
                        if(already==target){
                            // Người đã ngồi sẵn (vd: trưởng phòng) bấm Tham gia: đã mở tin riêng nên đánh dấu Sẵn sàng.
                            var me=target.Snapshot().FirstOrDefault(p=>p.Id==uid);
                            if(me!=null && !me.HasPM){me.HasPM=true;await target.Ui.RefreshAsync(uid==target.Ui.HostId);}
                            await Say(id,"Bạn đã vào làng và sẵn sàng.");
                        }
                        else await Say(id,"Bạn đang ở một ván khác.");
                        return;
                    }
                    var member=await ChatModeration.Member(target.ChatId,uid);
                    if((string)member["status"] is "left" or "kicked" || ((string)member["status"] == "restricted" && (bool?)member["is_member"] == false)){await Say(id,"Bạn cần vào nhóm đang mở ván.");return;}
                    lock (membership)
                    {
                        if (Mine(uid) == null)
                            lock (target.InputGate) target.AddPlayer(m.From, true);
                    }
                    await target.Ui.RefreshAsync(uid==target.Ui.HostId); return;
                }
                if (arg.StartsWith("manage"))
                {
                    var room = games.Values.FirstOrDefault(g => g.Guid == arg.Substring(6));
                    if (room == null || (room.Ui.HostId != uid && !await ChatModeration.IsAdmin(room.ChatId, uid)))
                    { await Say(uid,"Bàn đã đóng hoặc bạn chưa có quyền quản lý bàn này."); return; }
                    var me = room.Snapshot().FirstOrDefault(p => p.Id == uid);
                    if (me != null) me.HasPM = true;
                    if (room.Ui.HostId == uid) await room.Ui.RefreshAsync(openManager:true);
                    else await Say(uid, "Bạn muốn nhận quản lý bàn " + room.ChatGroup + "? Chủ phòng hiện tại sẽ được báo.",
                        InlineKeyboardButton.WithCallbackData("Nhận quản lý", "take|" + room.Guid));
                    return;
                }
                if (arg.StartsWith("turn")) {
                    await OpenTurn(id, games.Values.FirstOrDefault(g => g.Guid == arg.Substring(4)));
                    return;
                }
                if (arg == "help") {
                    await SendHowToPlay(id, Mine(uid));
                    return;
                }
                if (arg.StartsWith("help")) {
                    var room = games.Values.FirstOrDefault(g => g.Guid == arg.Substring(4));
                    await SendHowToPlay(id, room);
                    return;
                }
                cmd=arg=="vai" || arg=="sovai" || arg=="luot" || arg=="quantri" ? arg : "welcome";
            }
            if(cmd=="choi" && !pm){
                if(m.Chat.Type is not (ChatType.Group or ChatType.Supergroup)) return;
                if(m.From.IsBot || m.SenderChat != null){await Say(id,"Hãy dùng tài khoản cá nhân để mở bàn và nhận bảng quản lý riêng.");return;}
                var notice = await OpenLobby(m.Chat, m.From);
                if (notice != null) await Say(id, notice);
                return;
            }
            if(cmd=="lang" && !pm){if(game==null)await Say(id,"Làng chưa có ván. Gõ /choi để mở.");else await Board(game);return;}
            if(cmd=="quantri"){
                if(!pm){
                    if(game==null) await Say(id,"Làng chưa mở bàn.");
                    else await Say(id,"Chủ phòng mở bảng quản lý trong tin riêng. Admin nhóm có thể tiếp quản khi cần.",Open("Mở quản lý","manage"+game.Guid));
                    return;
                }
                var owned=games.Values.Where(g=>g.Ui?.HostId==uid).ToArray();
                if(owned.Length==0) await Say(id,"Bạn chưa mở ván nào. Gõ /choi trong nhóm để mở bàn khi làng chưa có ván.");
                foreach(var room in owned) await room.Ui.RefreshAsync(openManager:true);
                return;
            }
            if(cmd=="luot"){
                if(!pm){await Say(id,"Mở lượt hành động trong tin riêng.",Open("Mở tin riêng","luot"));return;}
                await OpenTurn(id,Mine(uid));return;
            }
            if(cmd=="vai"){
                if(!pm){await Say(id,"Mở tin riêng để xem lá bài.",Open("Xem vai riêng","vai"));return;}
                game=Mine(uid);
                if(game==null || !game.IsRunning || game.IsInitializing){await Say(id,"Bạn chưa nhận vai trong ván đang chơi.");return;}
                var card=game.Snapshot().FirstOrDefault(x=>x.Id==uid);
                if(card==null){await Say(id,"Bạn chưa nhận vai trong ván đang chơi.");return;}
                await SendPlayerCard(game,card);
                if(!card.IsDead && !card.HasUsedAbility && (card.PlayerRole==IRole.Mayor || card.PlayerRole==IRole.Pacifist)){
                    bool mayor=card.PlayerRole==IRole.Mayor;
                    if(abilityPrompts.TryRemove(uid,out var previousPrompt))
                        await ClearButtons(uid,previousPrompt.MessageId);
                    var prompt = await Say(uid,mayor?"Công khai để phiếu của bạn tính thành hai?":"Hòa giải để dừng bỏ phiếu hôm nay?",
                        InlineKeyboardButton.WithCallbackData(mayor?"Công khai thân phận":"Hòa giải","ability|"+game.Guid+"|"+(mayor?"mayor":"peace")));
                    abilityPrompts[uid]=(game.Guid,prompt.MessageId,false);
                }
                return;
            }
            if(cmd=="sovai"){if(pm) await Book(id);else await Say(id,"Tra cứu riêng để giữ kín suy luận của bạn.",Open("Mở Sổ vai","sovai"));return;}
            if(cmd=="luat"){
                if(!pm){await Say(id,"Mở tin riêng để đọc luật và giữ kín vai của bạn.",Open("Đọc luật riêng","help"));return;}
                await SendHowToPlay(id,Mine(uid));return;
            }
            if(cmd=="welcome" || cmd=="choi"){
                var mine=games.Values.FirstOrDefault(g=>g.Snapshot().Any(p=>p.Id==uid));
                var rows=new List<InlineKeyboardButton[]>();
                rows.Add(new[]{
                    InlineKeyboardButton.WithCallbackData("📖 Cách chơi","helpme"),
                    InlineKeyboardButton.WithCallbackData("📜 Sổ vai","book")});
                if(mine!=null)
                    rows.Add(new[]{InlineKeyboardButton.WithCallbackData("📋 Lá bài của bạn","mycard")});
                if(mine!=null && mine.Ui?.HostId==uid)
                    rows.Add(new[]{InlineKeyboardButton.WithCallbackData("⚙️ Cài đặt bàn","mysettings")});
                await Bot.SendTextMessageAsync(uid,
                    "🏮 Quản trò chào bạn! Trong nhóm, gõ /choi rồi bấm Tham gia. Bạn nhận vai và dùng kỹ năng tại đây.",
                    disableWebPagePreview:true,replyMarkup:new InlineKeyboardMarkup(rows));
                foreach(var room in games.Values.Where(g=>g.Ui?.HostId==uid))
                    await room.Ui.RefreshAsync(openManager:true);
            }
        }

        internal static string RoleName(IRole role) => Card(role.ToString());

        internal static async Task ClearButtons(long chat, int message)
        {
            if(message == 0) return;
            await buttonCleanup.WaitAsync();
            try {
                await Bot.EditMessageReplyMarkupAsync(chat,message,replyMarkup:null);
                await Task.Delay(50);
            }
            catch(Telegram.Bot.Exceptions.ApiRequestException e) when(e.ErrorCode==429) {
                await Task.Delay(TimeSpan.FromSeconds(e.Parameters?.RetryAfter ?? 1));
                try { await Bot.EditMessageReplyMarkupAsync(chat,message,replyMarkup:null); }
                catch(Exception retryError) { Console.WriteLine("Chưa đóng được nút cũ: " + retryError.GetType().Name); }
            }
            catch(Exception e) { Console.WriteLine("Chưa đóng được nút cũ: " + e.GetType().Name); }
            finally { buttonCleanup.Release(); }
        }

        internal static void CloseAbility(long uid, string gameId)
        {
            if(abilityPrompts.TryGetValue(uid,out var prompt) && prompt.GameId==gameId
                && abilityPrompts.TryRemove(uid,out _))
                _ = ClearButtons(uid,prompt.MessageId);
        }

        static async Task OpenTurn(long uid, Werewolf game)
        {
            var player=game?.Players?.FirstOrDefault(p=>p.Id==uid);
            if(player==null || !game.IsRunning || game.IsInitializing) {
                await Say(uid,"Bạn chưa có lượt trong ván này. Tham gia từ sảnh hiện tại của nhóm nhé."); return;
            }
            if(game.Paused){await Say(uid,"Ván đang tạm dừng. Chờ chủ phòng tiếp tục nhé.");return;}
            if(!player.CanAnswer){await Say(uid,"Bạn đã bị loại. Theo dõi phần chơi còn lại trong nhóm và giữ kín thông tin vai nhé.");return;}
            var pending=player.CurrentQuestion;
            if(pending?.Buttons==null) {
                await Say(uid,"Hiện bạn không có lựa chọn nào đang chờ. Theo dõi nhóm và tin nhắn tiếp theo của Quản trò.",
                    Open("Xem vai của tôi","vai")); return;
            }
            var copy=new QuestionAsked {
                QType=pending.QType, ValidAnswers=pending.ValidAnswers,
                Text=pending.Text, Buttons=pending.Buttons
            };
            var sent=await Send(copy.Text,uid,customMenu:new InlineKeyboardMarkup(copy.Buttons));
            copy.MessageId=sent.MessageId;
            if(!player.ReplaceQuestion(pending,copy))
                await ClearButtons(uid,sent.MessageId);
            else if(copy.QType == QuestionType.Lynch) player.BallotDelivered = true;
        }

        internal static void PublishResult(Werewolf game, ITeam team, string caption, bool tannerLynched = false)
        {

            var title = team switch
            {
                ITeam.Village => "Người Tốt chiến thắng",
                ITeam.Wolf => "Người Xấu chiến thắng",
                ITeam.Cult => "Cương Thi chiến thắng",
                ITeam.Lovers => "Cặp tình nhân chiến thắng",
                ITeam.Tanner => "Thằng chán đời chiến thắng",
                ITeam.SerialKiller => "Sát nhân đơn độc chiến thắng",
                ITeam.Arsonist => "Kẻ phóng hỏa chiến thắng",
                _ => "Ván kết thúc không có người thắng"
            };
            caption = $"<b>{title}</b>" + (string.IsNullOrWhiteSpace(caption) ? "" : "\n" + caption);
            Message result;
            try
            {
                var filename = (tannerLynched ? "Tanner" : team.ToString()) + ".jpg";
                result = SendArtwork(game.ChatId, "results", filename, caption).GetAwaiter().GetResult();
            }
            catch (Exception error)
            {
                Console.WriteLine("Ảnh kết quả chưa gửi được: " + error.GetType().Name);
                try
                {
                    result = Send(caption, game.ChatId).GetAwaiter().GetResult();
                }
                catch (Exception fallbackError)
                {
                    Console.WriteLine("Thông báo kết quả chưa gửi được: " + fallbackError.GetType().Name);
                    game.SendResultFallback(caption);
                    return;
                }
            }
            game.Ui.ResultMessageId = result.MessageId;
        }

        static async Task Board(Werewolf g)
        {
            await g.Ui.RefreshAsync();
            if(g.Ui.BoardMessageId!=0)
                await Bot.SendTextMessageAsync(g.ChatId,"Chạm vào tin nhắn được trích dẫn để mở bảng ván.",
                    replyToMessageId:g.Ui.BoardMessageId,allowSendingWithoutReply:true);
        }

        const int RolesPerPage = 8;
        static readonly IRole[] Roles = RoleConfigHelper.GetRoles().ToArray();
        static readonly string[] BookGroups = { "🏮 Người Tốt", "🌑 Người Xấu" };
        static readonly int[][] RoleGroups = Enumerable.Range(0, BookGroups.Length)
            .Select(group => Enumerable.Range(0, Roles.Length).Where(i => BookGroup(Roles[i]) == group)
                .OrderBy(i => Roles[i] is IRole.Villager or IRole.Seer or IRole.GuardianAngel or IRole.Wolf ? 0 : 1)
                .ToArray())
            .ToArray();

        static int BookGroup(IRole role) => GameBalancing.IsBad(role) ? 1 : 0;

        static void UpdateVietnameseRoleText(XDocument language)
        {
            const string name = "Gái điếm";
            const string villageVictory = "Bạn thắng nếu còn sống khi phe Dân thắng.";
            const string story = "Khi làng lên đèn, bạn xách đèn dầu đi gặp khách. Chọn đúng cửa, bạn có thể thoát một đêm Sói săn.";
            const string action = "Mỗi đêm, bạn có thể chọn một người để ghé trong tin riêng hoặc ở nhà. Nếu Sói đến nhà khi bạn đi vắng, chúng sẽ hụt mục tiêu.";
            const string danger = "Bạn có thể mất mạng nếu ghé nhà Sói, Sát nhân đơn độc, nạn nhân của chúng trong đêm đó hoặc một căn nhà đang cháy.";

            foreach (var entry in language.Descendants("string"))
            {
                foreach (var value in entry.Elements("value"))
                {
                    value.Value = (string)entry.Attribute("key") switch
                    {
                        "Harlot" => name + " 🌙",
                        "RoleInfoHarlot" => $"<b>{name} 🌙 · Phe Dân</b>\n<i>{story}</i>\n\n{action} {danger} {villageVictory}",
                        "BookHarlot" => $"<b>Người Tốt</b>\n<i>{story}</i>\n\n<b>Cách chơi</b>\n{action} {danger} Nếu chuyến đi an toàn, bạn nhận tin về lần ghé thăm. Đôi khi bạn có thể phát hiện người mình ghé thuộc Giáo phái.\n\n<b>Điều kiện thắng</b>\n{villageVictory}",
                        "RoleInfoTanner" => "<b>Thằng chán đời 🪢 · Người Xấu</b>\nNếu làng bỏ phiếu xử bạn, phe Người Xấu thắng ngay. Chỉ đồng đội còn sống mới được tính thắng và cộng điểm. Nếu bạn sống đến khi phe mình thắng, bạn cũng được tính thắng. Mở /sovai để xem chi tiết.",
                        _ => value.Value.Replace("Khách đêm", name)
                            .Replace("thắng cùng phe Dân", "thắng nếu còn sống khi phe Dân thắng")
                            .Replace("thắng cùng phe Sói", "thắng nếu còn sống khi phe Sói thắng")
                            .Replace("thắng cùng Người Tốt", "thắng nếu còn sống khi Người Tốt thắng")
                            .Replace("thắng cùng Người Xấu", "thắng nếu còn sống khi Người Xấu thắng")
                            .Replace("Bạn thắng khi Quản trò xử thắng cho phe Dân.", villageVictory)
                            .Replace("Mỗi người được tính thắng nếu thuộc phe thắng khi kết ván.", "Mỗi người được tính thắng nếu còn sống và thuộc phe thắng khi kết ván.")
                            .Replace("Bạn được tính thắng nếu thuộc phe thắng khi kết ván.", "Bạn được tính thắng nếu còn sống và thuộc phe thắng khi kết ván.")
                            .Replace("Bạn được tính thắng khi Người Tốt loại hết Người Xấu.", "Bạn được tính thắng nếu còn sống khi Người Tốt loại hết Người Xấu.")
                            .Replace("Bạn được tính thắng khi phe hiện tại thắng.", "Bạn được tính thắng nếu còn sống khi phe hiện tại thắng.")
                            .Replace("Mỗi thành viên phe thắng được cộng 1 điểm, kể cả người đã bị loại.", "Mỗi người còn sống thuộc phe thắng được cộng 1 điểm.")
                            .Replace("toàn bộ Người Xấu thắng ngay", "phe Người Xấu thắng ngay")
                    };
                }
            }
        }

        static string Card(string role,string prefix="") => Languages["Vietnamese"].Doc.Descendants("string").First(x=>(string)x.Attribute("key")==prefix+role).Element("value").Value;
        static InlineKeyboardButton BookButton(string title, int group, int page) =>
            InlineKeyboardButton.WithCallbackData(title, $"book|{group}|{page}");
        static InlineKeyboardButton RoleButton(string title, int index) =>
            InlineKeyboardButton.WithCallbackData(title, $"card|{index}");

        static Task<Message> Book(long id, int group = -1, int page = 0)
        {
            var rows = new List<InlineKeyboardButton[]>();
            string title;
            if (group == -1)
            {
                title = "📖 Sổ vai · Chọn phe để xem các vai";
                for (var i = 0; i < BookGroups.Length; i++)
                    rows.Add(new[] { BookButton($"{BookGroups[i]} · {RoleGroups[i].Length} vai", i, 0) });
            }
            else
            {
                var roles = RoleGroups[group];
                var pages = (roles.Length + RolesPerPage - 1) / RolesPerPage;
                title = $"📖 {BookGroups[group]} · {roles.Length} vai";
                if (pages > 1) title += $" · Trang {page + 1}/{pages}";
                foreach (var index in roles.Skip(page * RolesPerPage).Take(RolesPerPage))
                    rows.Add(new[] { RoleButton(RoleName(Roles[index]), index) });

                var nav = new List<InlineKeyboardButton>();
                if (page > 0) nav.Add(BookButton("‹ Trang trước", group, page - 1));
                if (page + 1 < pages) nav.Add(BookButton("Trang sau ›", group, page + 1));
                if (nav.Count > 0) rows.Add(nav.ToArray());
                if (page + 1 == pages && group + 1 < BookGroups.Length)
                    rows.Add(new[] { BookButton($"{BookGroups[group + 1]} ›", group + 1, 0) });
                rows.Add(new[] { BookButton("Về danh sách phe", -1, 0) });
            }

            return Bot.SendTextMessageAsync(id, title, replyMarkup: new InlineKeyboardMarkup(rows));
        }

        static Task<Message> BookCard(long id, int index)
        {
            var role = Roles[index];
            var group = BookGroup(role);
            var roles = RoleGroups[group];
            var position = Array.IndexOf(roles, index);
            var nav = new List<InlineKeyboardButton>();
            if (position > 0) nav.Add(RoleButton("‹ Vai trước", roles[position - 1]));
            if (position + 1 < roles.Length) nav.Add(RoleButton("Vai sau ›", roles[position + 1]));

            var rows = new List<InlineKeyboardButton[]>();
            if (nav.Count > 0) rows.Add(nav.ToArray());
            rows.Add(new[] { BookButton("Về danh sách vai", group, position / RolesPerPage),
                BookButton("Chọn phe", -1, 0) });
            var description = $"{BookGroups[group]} · Vai {position + 1}/{roles.Length}\n\n"
                + RoleName(role) + "\n" + Card(role.ToString(), "Book");
            return SendRoleCard(id, role, description, catalog: true, menu: new InlineKeyboardMarkup(rows));
        }

        static async Task Click(CallbackQuery q){
            if(q.Message==null || q.Data==null)return;
            var a=q.Data.Split('|'); var id=q.Message.Chat.Id; var uid=q.From.Id;
            if (id == uid && a.Length == 1 && (a[0] == "helpme" || a[0] == "mycard" || a[0] == "mysettings"))
            {
                if (a[0] == "helpme")
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await SendHowToPlay(uid, Mine(uid));
                    return;
                }
                if (a[0] == "mycard")
                {
                    var living = Mine(uid);
                    var self = living?.Snapshot().FirstOrDefault(x => x.Id == uid);
                    if (living == null || !living.IsRunning || living.IsInitializing || self == null)
                    {
                        await Bot.AnswerCallbackQueryAsync(q.Id, "Bạn chưa nhận vai trong ván đang chơi.");
                        return;
                    }
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await SendPlayerCard(living, self);
                    return;
                }
                var owned = games.Values.FirstOrDefault(g => g.Guid != null && g.Ui?.HostId == uid);
                if (owned == null)
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id, "Bạn đang không giữ bàn nào.");
                    return;
                }
                if (!owned.IsJoining || owned.KillTimer)
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id, "Ván đang chạy, đổi cài đặt không còn tác dụng.");
                    return;
                }
                await Bot.AnswerCallbackQueryAsync(q.Id);
                owned.Ui.ManagerView = "config";
                await owned.Ui.RefreshAsync(openManager: true);
                return;
            }
            if (id == uid && a.Length == 2 && a[0] == "leave")
            {
                var room = games.Values.FirstOrDefault(g => g.Guid == a[1]);
                bool removed = false;
                if (room != null)
                    lock (room.InputGate)
                        if (room.IsJoining && !room.KillTimer)
                            removed = room.Players.RemoveAll(p => p.Id == uid) != 0;
                await Bot.AnswerCallbackQueryAsync(q.Id, removed ? "Bạn đã rời sảnh." : "Nút rời sảnh đã hết hiệu lực.");
                await ClearButtons(uid, q.Message.MessageId);
                if (removed) await room.Ui.RefreshAsync();
                return;
            }
            if (id == uid && a.Length == 2 && a[0] == "take")
            {
                var room = games.Values.FirstOrDefault(g => g.Guid == a[1]);
                if (room == null || !await ChatModeration.IsAdmin(room.ChatId, uid))
                { await Bot.AnswerCallbackQueryAsync(q.Id,"Bạn cần là admin của bàn đang mở."); return; }
                await Bot.AnswerCallbackQueryAsync(q.Id);
                await room.Ui.Transfer(q.From);
                await Say(room.ChatId, "🏮 " + q.From.FirstName + " đã nhận quản lý bàn.");
                await ClearButtons(uid, q.Message.MessageId);
                return;
            }
            if(a.Length==2 && a[0]=="again" && id<0){
                await Bot.AnswerCallbackQueryAsync(q.Id);
                var notice = await OpenLobby(q.Message.Chat, q.From, a[1], q.Message.MessageId);
                if (notice != null) await Say(id, notice);
                return;
            }
            if(a.Length==3 && (a[0]=="ability" || a[0]=="use" || a[0]=="dismiss") && id==uid){
                var living=Mine(uid);
                var player=living?.Players?.FirstOrDefault(x=>x.Id==uid && !x.IsDead);
                bool mayor=a[2]=="mayor";
                if(!abilityPrompts.TryGetValue(uid,out var prompt) || prompt.GameId!=a[1]
                    || prompt.MessageId!=q.Message.MessageId || living?.Guid!=a[1] || !living.IsRunning
                    || living.Paused || player==null || player.HasUsedAbility
                    || player.PlayerRole!=(mayor?IRole.Mayor:IRole.Pacifist)){
                    await Bot.AnswerCallbackQueryAsync(q.Id,"Lựa chọn này đã hết hiệu lực. Mở lại /vai nhé.");return;
                }
                if(a[0]=="ability"){
                    abilityPrompts[uid]=(living.Guid,prompt.MessageId,true);
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await Bot.EditMessageTextAsync(id,prompt.MessageId,
                        mayor?"Công khai thân phận? Cả làng sẽ biết bạn là Trưởng làng và phiếu của bạn được tính thành hai."
                            :"Dùng Hòa giải? Bạn chỉ có một lần để hủy bỏ phiếu loại người trong ngày.",
                        replyMarkup:new InlineKeyboardMarkup(new[]{
                            InlineKeyboardButton.WithCallbackData("Dùng kỹ năng","use|"+living.Guid+"|"+a[2]),
                            InlineKeyboardButton.WithCallbackData("Quay lại","dismiss|"+living.Guid+"|"+a[2])}));
                    return;
                }
                if(a[0]=="dismiss"){
                    abilityPrompts[uid]=(living.Guid,prompt.MessageId,false);
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await Bot.EditMessageTextAsync(id,prompt.MessageId,"Bạn vẫn còn kỹ năng này.",
                        replyMarkup:new InlineKeyboardMarkup(
                            InlineKeyboardButton.WithCallbackData(mayor?"Công khai thân phận":"Hòa giải","ability|"+living.Guid+"|"+a[2])));
                    return;
                }
                if(!prompt.Confirming){await Bot.AnswerCallbackQueryAsync(q.Id,"Hãy chọn kỹ năng trước khi xác nhận.");return;}
                abilityPrompts.TryRemove(uid,out _);
                q.Data=$"vote|{ClientId}|{living.Guid}|{(int)(mayor?QuestionType.Mayor:QuestionType.Pacifist)}|{(mayor?"reveal":"peace")}";
                living.HandleReply(q);return;
            }
            if(id == uid && a[0] == "book")
            {
                if (a.Length == 1)
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await Book(id);
                    return;
                }

                if (a.Length == 3 && int.TryParse(a[1], out var group) && int.TryParse(a[2], out var page)
                    && page >= 0 && (group == -1 && page == 0 ||
                        group >= 0 && group < RoleGroups.Length && page <= (RoleGroups[group].Length - 1) / RolesPerPage))
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await Book(id, group, page);
                    return;
                }
            }
            if(id == uid && a.Length == 2 && a[0] == "card" && int.TryParse(a[1], out var index)
                && index >= 0 && index < Roles.Length)
            {
                await Bot.AnswerCallbackQueryAsync(q.Id);
                await BookCard(id, index);
                return;
            }
            if (a.Length == 2 && a[0] == "invite")
            {
                if (!games.TryGetValue(id, out var room) || room.Guid != a[1] ||
                    room.Ui.BoardMessageId != q.Message.MessageId || !room.IsJoining || room.KillTimer)
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id, "Bảng sảnh này đã hết hiệu lực.");
                    return;
                }
                if (room.Ui.HostId != uid)
                {
                    await Bot.AnswerCallbackQueryAsync(q.Id, "Chỉ trưởng phòng mới có thể gọi cả làng.");
                    return;
                }
                await Bot.AnswerCallbackQueryAsync(q.Id, "Đang gọi dân làng vào bàn.");
                await AnnounceLobby(id, q.From);
                return;
            }
            if(a.Length==2 && (a[0]=="begin" || a[0]=="extend")){
                string reply = games.TryGetValue(id,out var lobby) && lobby.Guid==a[1] && lobby.Ui.BoardMessageId==q.Message.MessageId
                    ? (a[0]=="extend" ? lobby.ExtendLobby(uid) : lobby.RequestStart(uid)) : "Bảng sảnh này đã hết hiệu lực.";
                await Bot.AnswerCallbackQueryAsync(q.Id,reply);
                if (a[0]=="extend" && lobby?.Guid==a[1] && lobby.Ui.HostId==uid) await lobby.Ui.RefreshAsync();
                return;
            }
            if(a.Length==3 && a[0]=="host"){
                var room=games.Values.FirstOrDefault(g=>g.Guid==a[1]);
                if(id!=uid || room?.Ui.HostId!=uid || q.Message.MessageId!=room.Ui.ManagerMessageId){
                    await Bot.AnswerCallbackQueryAsync(q.Id,"Bảng quản lý này không còn khả dụng cho bạn.");return;
                }
                var action=a[2];
                if(action=="extend"){
                    await Bot.AnswerCallbackQueryAsync(q.Id,room.ExtendLobby(uid));
                    await room.Ui.RefreshAsync(openManager:true);
                    return;
                }
                if(action=="begin"){
                    await Bot.AnswerCallbackQueryAsync(q.Id,room.RequestStart(uid));
                    return;
                }
                else if(action=="config" && room.IsJoining && !room.KillTimer) room.Ui.ManagerView="config";
                else if(action is "roles" or "pace" or "death" or "ballot"){
                    var notice = room.SaveLobbySetting(uid, action);
                    await Bot.AnswerCallbackQueryAsync(q.Id, notice);
                    await room.Ui.RefreshAsync(openManager:true);
                    return;
                }
                else if(action=="pause" && room.IsRunning && !room.Paused){
                    room.Paused=true; await Say(room.ChatId,"⏸ Chủ phòng đã tạm dừng ván.");
                }
                else if(action=="resume" && room.IsRunning && room.Paused){
                    room.Paused=false; await Say(room.ChatId,"▶️ Cả làng tiếp tục nhé.");
                }
                else if(action=="stop" && (room.IsRunning || room.IsJoining)){
                    room.Ui.StopWasJoining=room.IsJoining; room.Ui.ManagerView="stop";
                }
                else if(action=="back") room.Ui.ManagerView="main";
                else if(action=="help"){
                    await Bot.AnswerCallbackQueryAsync(q.Id);
                    await SendHowToPlay(uid, room);
                    return;
                }
                else if(action=="end" && (room.IsJoining || room.IsRunning) && room.Ui.ManagerView=="stop" && room.Ui.StopWasJoining==room.IsJoining){
                    await Bot.AnswerCallbackQueryAsync(q.Id,"Đã dừng ván."); room.Kill(); return;
                }
                else {
                    await Bot.AnswerCallbackQueryAsync(q.Id,"Lựa chọn này đã đổi. Mở lại /quantri nhé."); return;
                }
                await Bot.AnswerCallbackQueryAsync(q.Id,"Đã cập nhật.");
                await room.Ui.RefreshAsync(openManager:true); return;
            }
            if(a.Length==5 && (a[0]=="vote" || a[0]=="ok" || a[0]=="back") && a[1]==ClientId && id==uid){
                var game=games.Values.FirstOrDefault(x=>x.Guid==a[2] && x.IsRunning);
                var player=game?.Players?.FirstOrDefault(p=>p.Id==uid && p.CanAnswer);
                if(game?.Paused==true){await Bot.AnswerCallbackQueryAsync(q.Id,"Ván đang tạm dừng.");return;}
                var pending=player?.CurrentQuestion;
                string original="vote|"+string.Join("|",a.Skip(1));
                if(pending!=null && pending.MessageId==q.Message.MessageId && pending.ValidAnswers.Contains(original)){
                    bool confirm=a[4]=="reveal" || a[4]=="peace" || a[4]=="yes" || a[4]=="-2";
                    if(a[0]=="back"){
                        pending.Confirmation=null;
                        await Bot.AnswerCallbackQueryAsync(q.Id);
                        await Bot.EditMessageReplyMarkupAsync(id,q.Message.MessageId,new InlineKeyboardMarkup(pending.Buttons));
                        if(player.CurrentQuestion!=pending) await ClearButtons(id,q.Message.MessageId);
                        return;
                    }
                    if(a[0]=="ok" && pending.Confirmation!=original){
                        await Bot.AnswerCallbackQueryAsync(q.Id,"Xác nhận này đã hết hiệu lực.");return;
                    }
                    if(confirm && a[0]=="vote"){
                        pending.Confirmation=original;
                        await Bot.AnswerCallbackQueryAsync(q.Id);
                        await Bot.EditMessageReplyMarkupAsync(id,q.Message.MessageId,new InlineKeyboardMarkup(new[] { InlineKeyboardButton.WithCallbackData("Dùng kỹ năng","ok|"+string.Join("|",a.Skip(1))), InlineKeyboardButton.WithCallbackData("Quay lại","back|"+string.Join("|",a.Skip(1))) }));
                        if(player.CurrentQuestion!=pending) await ClearButtons(id,q.Message.MessageId);
                        return;
                    }
                    pending.Confirmation=null; q.Data=original;game.HandleReply(q);return;
                }
            }
            await Bot.AnswerCallbackQueryAsync(q.Id,"Nút này đã hết lượt.");
        }
    }
}
