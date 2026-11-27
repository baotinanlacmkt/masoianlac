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
        internal static int MessagesSent;
        static readonly ConcurrentDictionary<long,Werewolf> games = new ConcurrentDictionary<long,Werewolf>();
        static readonly ConcurrentDictionary<long,long> hosts = new ConcurrentDictionary<long,long>();
        static readonly ConcurrentDictionary<long,GameUi> lastFinished = new ConcurrentDictionary<long,GameUi>();
        static readonly ConcurrentDictionary<long,(string GameId, int MessageId, bool Confirming)> abilityPrompts = new();
        static readonly SemaphoreSlim buttonCleanup = new SemaphoreSlim(1, 1);
        static readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string[] commands = {"choi","lang","vai","luot","sovai","luat","quantri"};
        static readonly string[] hints = {"Mở hoặc tìm ván của nhóm","Xem bảng trạng thái ván","Xem riêng lá bài của bạn","Mở lượt hành động của bạn","Tra cứu 45 vai","Xem luật của ván","Quản lý ván trong tin riêng"};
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
            English = Languages["English"].Doc;
            WWContext.Initialize();
            Bot = new TelegramBotClient(Environment.GetEnvironmentVariable("MASOI_TOKEN"));
            Me = await Bot.GetMeAsync();
            await Bot.SetMyCommandsAsync(commands.Select((c,i)=>new BotCommand {Command=c,Description=hints[i]}));
            Console.WriteLine("Bot đang chạy: @" + Me.Username);
            int offset=0;
            while(true)
            {
                Update[] updates;
                try { updates=await Bot.GetUpdatesAsync(offset:offset,timeout:20,allowedUpdates:new[]{UpdateType.Message,UpdateType.CallbackQuery}); }
                catch(Telegram.Bot.Exceptions.ApiRequestException e) when(e.ErrorCode==409 || e.ErrorCode==401) { throw; }
                catch(Exception e) {Console.WriteLine("Chờ kết nối: "+e.GetType().Name); await Task.Delay(3000); continue;}
                foreach(var u in updates)
                {
                    try { if(u.CallbackQuery!=null) await Click(u.CallbackQuery); else if(u.Message?.From!=null) await Command(u.Message); }
                    catch(Exception e) {Console.WriteLine("Lỗi xử lý: "+SafeMessage(e));}
                    offset=u.Id+1;
                }
            }
        }

        internal static void RemoveGame(Werewolf g)
        {
            if(g==null) return;
            ((ICollection<KeyValuePair<long,Werewolf>>)games).Remove(new KeyValuePair<long,Werewolf>(g.ChatId,g));
            g.IsRunning=false; g.IsJoining=false; g.MessageQueueing=false;
            foreach (var player in g.Players?.ToArray() ?? Array.Empty<Models.IPlayer>()) {
                player.CurrentQuestion = null;
                CloseAbility(player.Id,g.Guid);
            }
            g.Ui?.Finish();
        }

        internal static async Task<Message> Send(string message,long id,bool clearKeyboard=false,InlineKeyboardMarkup customMenu=null,Werewolf game=null,bool notify=false,bool preview=false)
        {
            if(id==ErrorGroup) {Console.Error.WriteLine(message);return null;}
            IReplyMarkup markup=clearKeyboard ? (IReplyMarkup)new ReplyKeyboardRemove() : customMenu;
            return await Bot.SendTextMessageAsync(id,message,parseMode:ParseMode.Html,replyMarkup:markup,disableWebPagePreview:!preview,disableNotification:notify);
        }

        internal static async Task SendPlayerCard(Werewolf game, IPlayer player, ITeam? previousTeam = null)
        {
            await SendRoleCard(player.Id,player.PlayerRole,game.GetRoleInfo(player.PlayerRole));
            await Send(RoleGuidance.Describe(player,previousTeam),player.Id);
        }

        internal static async Task<Message> SendRoleCard(long id, IRole role, string description,
            bool catalog = false, InlineKeyboardMarkup menu = null)
        {
            var visibleRole = !catalog && role == IRole.Fool ? IRole.Seer : role;
            var filename = visibleRole == IRole.Mayor ? "Mayor.png" : visibleRole + ".jpg";
            var path = Path.Combine(root, "media", "roles", filename);
            try
            {
                using var image = System.IO.File.OpenRead(path);
                bool fits = description.Length <= 1024;
                var photo = await Bot.SendPhotoAsync(id, new InputFile(image, filename.Replace("ä", "a")),
                    caption: fits ? description : null, parseMode: ParseMode.Html, replyMarkup: fits ? menu : null);
                if (fits) return photo;
            }
            catch (Exception error)
            {
                Console.WriteLine("Ảnh vai chưa gửi được: " + error.GetType().Name);
            }
            return await Send(description, id, customMenu: menu);
        }

        static Task<Message> Say(long id,string text,params InlineKeyboardButton[] keys) =>
            Bot.SendTextMessageAsync(id,text,replyMarkup:keys.Length==0?null:new InlineKeyboardMarkup(keys));
        static InlineKeyboardButton Open(string title,string cmd) =>
            InlineKeyboardButton.WithUrl(title,"https://t.me/"+Me.Username+"?start="+cmd);
        static Werewolf Mine(long uid) => games.Values.FirstOrDefault(g=>g.Players?.Any(p=>p.Id==uid)==true);
        internal static string Rules(Werewolf g) => g==null ? "Mỗi người nhận vai riêng. Đêm dùng kỹ năng, ngày bàn luận rồi bỏ phiếu. Điều kiện thắng tùy phe và vai. Gõ /choi trong nhóm để mở ván." :
            $"Luật ván • {g.ChatGroup}\nĐêm đầu {g.NightSeconds+15}s · Đêm sau {g.NightSeconds}s · Thảo luận {g.DaySeconds}s · Bỏ phiếu tối đa {g.VoteSeconds}s.\nPhiếu {(g.SecretLynch?"kín":"công khai")}. Khi bị loại: {(g.ShowRolesOnDeath?"lật vai":"giữ kín vai")}. Hết ván lật toàn bộ vai. Hai lượt không bầu liên tiếp có thể bị loại.";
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
                    if(already!=null){await Say(id,already==target?"Bạn đã vào làng.":"Bạn đang ở một ván khác.");return;}
                    var member=await Bot.GetChatMemberAsync(target.ChatId,uid);
                    if(member.Status==ChatMemberStatus.Left || member.Status==ChatMemberStatus.Kicked){await Say(id,"Bạn cần vào nhóm đang mở ván.");return;}
                    target.AddPlayer(m.From);
                    await target.Ui.RefreshAsync(uid==target.Ui.HostId); return;
                }
                if (arg.StartsWith("turn")) {
                    await OpenTurn(id, games.Values.FirstOrDefault(g => g.Guid == arg.Substring(4)));
                    return;
                }
                if (arg.StartsWith("help")) {
                    var room = games.Values.FirstOrDefault(g => g.Guid == arg.Substring(4));
                    await Say(id, "Cách chơi\nTham gia trong nhóm rồi nhận vai ở đây. Ban đêm dùng kỹ năng khi bot hỏi, ban ngày thảo luận trong nhóm. Đến lượt bỏ phiếu, chọn người trong tin riêng.\n\n" + Rules(room));
                    return;
                }
                cmd=arg=="vai" || arg=="sovai" || arg=="luot" || arg=="quantri" ? arg : "welcome";
            }
            if(cmd=="choi" && !pm){
                if(game!=null){await Board(game);return;}
                using(var db=new WWContext()){
                    if(!db.Groups.Any(x=>x.GroupId==id)){
                        var grp=new Group{GroupId=id,Name=m.Chat.Title,Language="Vietnamese",BotInGroup=true,MaxPlayers=35,DayTime=60,NightTime=30,LynchTime=30,ShowRolesEnd="All",Flags=(long)(GroupDefaults.LoadDefaults() & ~GroupConfig.Update)};
                        grp.AddFlag(GroupConfig.AllowArsonist);grp.AddFlag(GroupConfig.EnableSecretLynch);grp.RemoveFlag(GroupConfig.ShowRolesDeath);
                        db.Groups.Add(grp);db.SaveChanges();
                    }
                }
                if (lastFinished.TryRemove(id,out var oldBoard)) await oldBoard.CloseReplay();
                hosts[id]=uid;
                game=new Werewolf(id,m.From,m.Chat.Title,GameMode.Normal);
                if(game.MessageQueueing) { games[id]=game; await game.Ui.RefreshAsync(openManager:true); }
                return;
            }
            if(cmd=="lang" && !pm){if(game==null)await Say(id,"Làng chưa có ván. Gõ /choi để mở.");else await Board(game);return;}
            if(cmd=="quantri"){
                if(!pm){await Say(id,"Chủ phòng quản lý ván trong tin riêng.",Open("Mở quản lý","quantri"));return;}
                var owned=games.Values.Where(g=>g.Ui?.HostId==uid).ToArray();
                if(owned.Length==0) await Say(id,"Bạn chưa mở ván nào. Gõ /choi trong nhóm để làm chủ phòng.");
                foreach(var room in owned) await room.Ui.RefreshAsync(openManager:true);
                return;
            }
            if(cmd=="luot"){
                if(!pm){await Say(id,"Mở lượt hành động trong tin riêng.",Open("Mở tin riêng","luot"));return;}
                await OpenTurn(id,Mine(uid));return;
            }
            if(cmd=="vai"){
                if(!pm){await Say(id,"Mở tin riêng để xem lá bài.",Open("Xem vai riêng","vai"));return;}
                game=Mine(uid);var p=game?.Players?.FirstOrDefault(x=>x.Id==uid);
                if(p==null || !game.IsRunning || game.IsInitializing){await Say(id,"Bạn chưa nhận vai trong ván đang chơi.");return;}
                await SendPlayerCard(game,p);
                if(!p.IsDead && !p.HasUsedAbility && (p.PlayerRole==IRole.Mayor || p.PlayerRole==IRole.Pacifist)){
                    bool mayor=p.PlayerRole==IRole.Mayor;
                    if(abilityPrompts.TryRemove(uid,out var previousPrompt))
                        await ClearButtons(uid,previousPrompt.MessageId);
                    var prompt = await Say(uid,mayor?"Công khai để phiếu của bạn tính thành hai?":"Hòa giải để dừng bỏ phiếu hôm nay?",
                        InlineKeyboardButton.WithCallbackData(mayor?"Công khai thân phận":"Hòa giải","ability|"+game.Guid+"|"+(mayor?"mayor":"peace")));
                    abilityPrompts[uid]=(game.Guid,prompt.MessageId,false);
                }
                return;
            }
            if(cmd=="sovai"){if(pm) await Book(id,0);else await Say(id,"Tra cứu riêng để giữ kín suy luận của bạn.",Open("Mở Sổ vai","sovai"));return;}
            if(cmd=="luat"){await Say(id,Rules(pm?Mine(uid):game));return;}
            if(cmd=="welcome" || cmd=="choi"){
                await Say(id,"🏮 Chào bạn! Trong nhóm, gõ /choi rồi bấm Tham gia. Nhận vai và dùng kỹ năng ở đây. Chủ phòng dùng /quantri để quản lý ván.");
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
            if(player.IsDead){await Say(uid,"Bạn đã rời ván. Hãy theo dõi phần chơi còn lại trong nhóm.");return;}
            var pending=player.CurrentQuestion;
            if(pending?.Buttons==null) {
                await Say(uid,"Hiện bạn không có lựa chọn nào đang chờ. Theo dõi nhóm và tin nhắn tiếp theo của bot.",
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
        }

        internal static void Replay(Werewolf g)
        {
            if(games.ContainsKey(g.ChatId)) return;
            lastFinished[g.ChatId]=g.Ui;
            g.Ui.Finish(allowReplay:true);
        }

        static async Task Board(Werewolf g)
        {
            await g.Ui.RefreshAsync();
            if(g.Ui.BoardMessageId!=0)
                await Bot.SendTextMessageAsync(g.ChatId,"Chạm vào tin nhắn được trích dẫn để mở bảng ván.",
                    replyToMessageId:g.Ui.BoardMessageId,allowSendingWithoutReply:true);
        }

        static IRole[] Roles => RoleConfigHelper.GetRoles().ToArray();
        static string Card(string role,string prefix="") => Languages["Vietnamese"].Doc.Descendants("string").First(x=>(string)x.Attribute("key")==prefix+role).Element("value").Value;
        static Task<Message> Book(long id,int page){
            var roles=Roles; var rows=new List<InlineKeyboardButton[]>();
            for(int i=page*9;i<Math.Min(roles.Length,page*9+9);i++)
                rows.Add(new[]{InlineKeyboardButton.WithCallbackData(Card(roles[i].ToString()),"card|"+i)});
            var nav=new List<InlineKeyboardButton>();
            if(page>0) nav.Add(InlineKeyboardButton.WithCallbackData("‹ Trước","book|"+(page-1)));
            if(page<4) nav.Add(InlineKeyboardButton.WithCallbackData("Sau ›","book|"+(page+1)));
            rows.Add(nav.ToArray());
            return Bot.SendTextMessageAsync(id,$"Sổ vai · Trang {page+1}/5",replyMarkup:new InlineKeyboardMarkup(rows));
        }
        static async Task Click(CallbackQuery q){
            if(q.Message==null || q.Data==null)return;
            var a=q.Data.Split('|'); var id=q.Message.Chat.Id; var uid=q.From.Id;
            if(a.Length==2 && a[0]=="again" && id<0 && lastFinished.TryGetValue(id,out var previous) && previous.BoardMessageId==q.Message.MessageId && a[1]==previous.GameId){
                await Bot.AnswerCallbackQueryAsync(q.Id);
                if(games.ContainsKey(id)){await Say(id,"Ván đang khép lại hoặc làng đã mở ván mới. Gõ /choi để xem.");return;}
                await Command(new Message{From=q.From,Chat=q.Message.Chat,Text="/choi"});return;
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
            if(id==uid && a.Length==2 && int.TryParse(a[1],out var index)){
                if(a[0]=="book" && index>=0 && index<5){await Bot.AnswerCallbackQueryAsync(q.Id);await Book(id,index);return;}
                if(a[0]=="card" && index>=0 && index<Roles.Length){var r=Roles[index].ToString();await Bot.AnswerCallbackQueryAsync(q.Id);await SendRoleCard(id,Roles[index],Card(r)+"\n"+Card(r,"Book"),catalog:true,menu:new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("Về danh sách","book|"+index/9)));return;}
            }
            if(a.Length==3 && a[0]=="host"){
                var room=games.Values.FirstOrDefault(g=>g.Guid==a[1]);
                if(id!=uid || room?.Ui.HostId!=uid || q.Message.MessageId!=room.Ui.ManagerMessageId){
                    await Bot.AnswerCallbackQueryAsync(q.Id,"Bảng quản lý này không còn khả dụng cho bạn.");return;
                }
                var action=a[2];
                if(action=="begin"){
                    if(!room.IsJoining || room.KillTimer || room.Players.Count<Settings.MinPlayers){
                        await Bot.AnswerCallbackQueryAsync(q.Id,"Chưa thể bắt đầu. Kiểm tra số người trong sảnh.");return;
                    }
                    room.ForceStart();
                }
                else if(action=="config" && room.IsJoining && !room.KillTimer) room.Ui.ManagerView="config";
                else if(action=="pace" && room.IsJoining && !room.KillTimer && room.Ui.ManagerView=="config"){
                    var relaxed = room.NightSeconds == 45 && room.DaySeconds == 90 && room.VoteSeconds == 40;
                    using var db = new WWContext();
                    var group = db.Groups.Single(x => x.GroupId == room.ChatId);
                    group.NightTime = relaxed ? 30 : 45;
                    group.DayTime = relaxed ? 60 : 90;
                    group.LynchTime = relaxed ? 30 : 40;
                    db.SaveChanges();
                    room.DbGroup.NightTime = group.NightTime;
                    room.DbGroup.DayTime = group.DayTime;
                    room.DbGroup.LynchTime = group.LynchTime;
                }
                else if((action=="death" || action=="ballot") && room.IsJoining && !room.KillTimer && room.Ui.ManagerView=="config"){
                    var flag=action=="death"?GroupConfig.ShowRolesDeath:GroupConfig.EnableSecretLynch;
                    using(var db=new WWContext()){
                        var grp=db.Groups.Single(x=>x.GroupId==room.ChatId);
                        if(grp.HasFlag(flag))grp.RemoveFlag(flag);else grp.AddFlag(flag);
                        db.SaveChanges();room.DbGroup.Flags=grp.Flags;
                        room.SecretLynch=grp.HasFlag(GroupConfig.EnableSecretLynch);
                        room.ShowRolesOnDeath=grp.HasFlag(GroupConfig.ShowRolesDeath);
                    }
                }
                else if(action=="pause" && room.IsRunning && !room.Paused){
                    room.Paused=true; await Say(room.ChatId,"⏸ Chủ phòng đã tạm dừng ván.");
                }
                else if(action=="resume" && room.IsRunning && room.Paused){
                    room.Paused=false; await Say(room.ChatId,"▶️ Cả làng tiếp tục nhé.");
                }
                else if(action=="stop"){
                    room.Ui.StopWasJoining=room.IsJoining; room.Ui.ManagerView="stop";
                }
                else if(action=="back") room.Ui.ManagerView="main";
                else if(action=="end" && room.Ui.ManagerView=="stop" && room.Ui.StopWasJoining==room.IsJoining){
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
                var player=game?.Players?.FirstOrDefault(p=>p.Id==uid && !p.IsDead);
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
