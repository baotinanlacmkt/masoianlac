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
        static readonly ConcurrentDictionary<long,string> lastFinished = new ConcurrentDictionary<long,string>();
        static readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string[] commands = {"choi","lang","vai","sovai","luat"};
        static readonly string[] hints = {"Mở hoặc tìm ván của nhóm","Xem tình hình trong làng","Xem riêng lá bài của bạn","Tra cứu 45 vai","Xem luật của ván"};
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
        }

        internal static async Task<Message> Send(string message,long id,bool clearKeyboard=false,InlineKeyboardMarkup customMenu=null,Werewolf game=null,bool notify=false,bool preview=false)
        {
            if(id==ErrorGroup) {Console.Error.WriteLine(message);return null;}
            IReplyMarkup markup=clearKeyboard ? (IReplyMarkup)new ReplyKeyboardRemove() : customMenu;
            return await Bot.SendTextMessageAsync(id,message,parseMode:ParseMode.Html,replyMarkup:markup,disableWebPagePreview:!preview,disableNotification:notify);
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
        static string Rules(Werewolf g) => g==null ? "Mỗi người nhận vai riêng. Đêm dùng kỹ năng, ngày bàn luận rồi bỏ phiếu. Điều kiện thắng tùy phe và vai. Gõ /choi trong nhóm để mở ván." :
            $"Luật ván • {g.ChatGroup}\nĐêm {g.DbGroup.NightTime}s · Thảo luận {g.DbGroup.DayTime}s · Bỏ phiếu {g.DbGroup.LynchTime}s.\nPhiếu {(g.SecretLynch?"kín":"công khai")}. Khi bị loại: {(g.ShowRolesOnDeath?"lật vai":"giữ kín vai")}. Hết ván lật toàn bộ vai. Hai lượt không bầu liên tiếp có thể bị loại.";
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
                if(arg.StartsWith("join"+ClientId)){
                    var target=games.Values.FirstOrDefault(g=>g.Guid==arg.Substring(4+ClientId.Length));
                    if(target==null || !target.IsJoining){await Say(id,"Sảnh đã đóng. Gõ /lang trong nhóm để xem ván.");return;}
                    var already=Mine(uid);
                    if(already!=null){await Say(id,already==target?"Bạn đã vào làng.":"Bạn đang ở một ván khác.");return;}
                    var member=await Bot.GetChatMemberAsync(target.ChatId,uid);
                    if(member.Status==ChatMemberStatus.Left || member.Status==ChatMemberStatus.Kicked){await Say(id,"Bạn cần vào nhóm đang mở ván.");return;}
                    target.AddPlayer(m.From);return;
                }
                cmd=arg=="vai" || arg=="sovai"?arg:"welcome";
            }
            if(cmd=="choi" && !pm){
                if(game!=null){await Board(game);return;}
                using(var db=new WWContext()){
                    if(!db.Groups.Any(x=>x.GroupId==id)){
                        var grp=new Group{GroupId=id,Name=m.Chat.Title,Language="Vietnamese",BotInGroup=true,MaxPlayers=35,DayTime=100,NightTime=60,LynchTime=45,ShowRolesEnd="All",Flags=(long)(GroupDefaults.LoadDefaults() & ~GroupConfig.Update)};
                        grp.AddFlag(GroupConfig.AllowArsonist);grp.AddFlag(GroupConfig.EnableSecretLynch);grp.RemoveFlag(GroupConfig.ShowRolesDeath);
                        db.Groups.Add(grp);db.SaveChanges();
                    }
                }
                hosts[id]=uid;
                game=new Werewolf(id,m.From,m.Chat.Title,GameMode.Normal);
                if(game.MessageQueueing) games[id]=game;
                return;
            }
            if(cmd=="lang" && !pm){if(game==null)await Say(id,"Làng chưa có ván. Gõ /choi để mở.");else await Board(game);return;}
            if(cmd=="vai"){
                if(!pm){await Say(id,"Mở tin riêng để xem lá bài.",Open("Xem vai riêng","vai"));return;}
                game=Mine(uid);var p=game?.Players?.FirstOrDefault(x=>x.Id==uid);
                if(p==null || !game.IsRunning || game.IsInitializing){await Say(id,"Bạn chưa nhận vai trong ván đang chơi.");return;}
                await SendRoleCard(uid,p.PlayerRole,game.GetRoleInfo(p.PlayerRole));
                if(!p.IsDead && !p.HasUsedAbility && (p.PlayerRole==IRole.Mayor || p.PlayerRole==IRole.Pacifist)){
                    bool mayor=p.PlayerRole==IRole.Mayor;
                    await Say(uid,mayor?"Công khai để phiếu của bạn tính thành hai?":"Hòa giải để dừng bỏ phiếu hôm nay?",
                        InlineKeyboardButton.WithCallbackData(mayor?"Công khai thân phận":"Hòa giải","ability|"+game.Guid+"|"+(mayor?"mayor":"peace")));
                }
                return;
            }
            if(cmd=="sovai"){if(pm) await Book(id,0);else await Say(id,"Tra cứu riêng để giữ kín suy luận của bạn.",Open("Mở Sổ vai","sovai"));return;}
            if(cmd=="luat"){await Say(id,Rules(pm?Mine(uid):game));return;}
            if(cmd=="welcome" || cmd=="choi")await Say(id,"🏮 Chào bạn! Thêm bot vào nhóm, gõ /choi rồi bấm Vào chơi. Khi đủ người, mình sẽ nhắn vai riêng.");
        }

        internal static void Replay(Werewolf g)
        {
            lastFinished[g.ChatId]=g.Guid;
            Say(g.ChatId,"Cả làng làm ván nữa nhé?",InlineKeyboardButton.WithCallbackData("Chơi ván nữa","again|"+g.Guid)).GetAwaiter().GetResult();
        }

        static Task<Message> Board(Werewolf g){
            if(g.IsJoining) return Say(g.ChatId,$"🏮 Sân đình đã có {g.Players.Count} người. Cần ít nhất {Settings.MinPlayers} người.",Open("Vào chơi","join"+ClientId+g.Guid),InlineKeyboardButton.WithCallbackData("Bắt đầu","begin|"+g.Guid),InlineKeyboardButton.WithCallbackData("Chỉnh luật","config|"+g.Guid));
            var alive=g.Players?.Where(p=>!p.IsDead).Select(p=>p.Name).ToArray()??new string[0];
            var phase=g.Time==Werewolf.GameTime.Night?"Ban đêm":g.Time==Werewolf.GameTime.Lynch?"Bỏ phiếu":"Thảo luận";
            return Say(g.ChatId,$"🏮 Lượt {g.GameDay} · {phase}\nCòn {alive.Length} người: "+string.Join(", ",alive),Open("Lá bài của tôi","vai"), InlineKeyboardButton.WithCallbackData(g.Paused?"Tiếp tục":"Tạm dừng","pause|"+g.Guid),InlineKeyboardButton.WithCallbackData("Kết thúc","stop|"+g.Guid));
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
            if(a.Length==2 && a[0]=="again" && id<0 && lastFinished.TryGetValue(id,out var previous) && previous==a[1]){
                await Bot.AnswerCallbackQueryAsync(q.Id);
                if(games.ContainsKey(id)){await Say(id,"Ván đang khép lại hoặc làng đã mở ván mới. Gõ /choi để xem.");return;}
                await Command(new Message{From=q.From,Chat=q.Message.Chat,Text="/choi"});return;
            }
            if(a.Length==3 && (a[0]=="ability" || a[0]=="use") && id==uid){
                var living=Mine(uid); var p=living?.Players?.FirstOrDefault(x=>x.Id==uid && !x.IsDead);
                bool mayor=a[2]=="mayor";
                if(living?.Guid!=a[1] || !living.IsRunning || living.Paused || p==null || p.HasUsedAbility || p.PlayerRole!=(mayor?IRole.Mayor:IRole.Pacifist)){await Bot.AnswerCallbackQueryAsync(q.Id,"Hiện không thể dùng kỹ năng.");return;}
                if(a[0]=="ability"){await Bot.AnswerCallbackQueryAsync(q.Id);await Say(id,mayor?"Cả làng sẽ biết bạn là Trưởng làng.":"Bạn chỉ được hòa giải một lần trong ván.",InlineKeyboardButton.WithCallbackData("Xác nhận","use|"+living.Guid+"|"+a[2]));return;}
                q.Data=$"vote|{ClientId}|{living.Guid}|{(int)(mayor?Models.QuestionType.Mayor:Models.QuestionType.Pacifist)}|{(mayor?"reveal":"peace")}";
                living.HandleReply(q);return;
            }
            if(id==uid && a.Length==2 && int.TryParse(a[1],out var index)){
                if(a[0]=="book" && index>=0 && index<5){await Bot.AnswerCallbackQueryAsync(q.Id);await Book(id,index);return;}
                if(a[0]=="card" && index>=0 && index<Roles.Length){var r=Roles[index].ToString();await Bot.AnswerCallbackQueryAsync(q.Id);await SendRoleCard(id,Roles[index],Card(r)+" · "+r+"\n"+Card(r,"Book"),catalog:true,menu:new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("Về danh sách","book|"+index/9)));return;}
            }
            if(a.Length==2 && games.TryGetValue(id,out var room) && room.Guid==a[1] && a[0]!="begin")
            {
                if(a[0]=="rules"){await Bot.AnswerCallbackQueryAsync(q.Id);await Say(id,Rules(room));return;}
                if(hosts[id]!=uid){await Bot.AnswerCallbackQueryAsync(q.Id,"Chỉ người mở ván được chỉnh.");return;}
                await Bot.AnswerCallbackQueryAsync(q.Id);
                if(room.IsJoining && (a[0]=="config" || a[0]=="death" || a[0]=="ballot")){
                    if(a[0]!="config"){
                        var flag=a[0]=="death"?GroupConfig.ShowRolesDeath:GroupConfig.EnableSecretLynch;
                        using(var db=new WWContext()){
                            var grp=db.Groups.Single(x=>x.GroupId==id);
                            if(grp.HasFlag(flag))grp.RemoveFlag(flag);else grp.AddFlag(flag);
                            db.SaveChanges();room.DbGroup.Flags=grp.Flags;
                            room.SecretLynch=grp.HasFlag(GroupConfig.EnableSecretLynch);
                            room.ShowRolesOnDeath=grp.HasFlag(GroupConfig.ShowRolesDeath);
                        }
                    }
                    await Say(id,Rules(room), InlineKeyboardButton.WithCallbackData("Đổi chế độ lật vai","death|"+room.Guid),InlineKeyboardButton.WithCallbackData("Đổi kiểu bỏ phiếu","ballot|"+room.Guid));return;
                }
                if(room.IsRunning && a[0]=="pause"){room.Paused=!room.Paused;await Say(id,room.Paused?"Ván tạm dừng.":"Cả làng chơi tiếp nhé.");await Board(room);return;}
                if(a[0]=="stop"){await Say(id,"Kết thúc ván này ngay?",InlineKeyboardButton.WithCallbackData("Xác nhận kết thúc","end|"+room.Guid));return;}
                if(a[0]=="end"){room.Kill();return;}
                return;
            }
            if(a.Length==2 && a[0]=="begin" && games.TryGetValue(id,out var g) && g.Guid==a[1] && g.IsJoining){
                string feedback;
                if(hosts[id]!=uid) feedback="Chỉ người mở ván được bắt đầu.";
                else if(g.Players.Count<Settings.MinPlayers) feedback="Cần ít nhất "+Settings.MinPlayers+" người.";
                else {g.ForceStart();feedback="Đang chia vai.";}
                await Bot.AnswerCallbackQueryAsync(q.Id,feedback);return;
            }
            if(a.Length==5 && (a[0]=="vote" || a[0]=="ok") && a[1]==ClientId && id==uid){
                var game=games.Values.FirstOrDefault(x=>x.Guid==a[2] && x.IsRunning);
                var player=game?.Players?.FirstOrDefault(p=>p.Id==uid && !p.IsDead);
                if(game?.Paused==true){await Bot.AnswerCallbackQueryAsync(q.Id,"Ván đang tạm dừng.");return;}
                var pending=player?.CurrentQuestion;
                string original="vote|"+string.Join("|",a.Skip(1));
                if(pending!=null && pending.MessageId==q.Message.MessageId && pending.ValidAnswers.Contains(original)){
                    bool confirm=a[4]=="reveal" || a[4]=="peace" || a[4]=="yes" || a[4]=="-2";
                    if(confirm && a[0]=="vote"){
                        await Bot.AnswerCallbackQueryAsync(q.Id);
                        await Bot.EditMessageReplyMarkupAsync(id,q.Message.MessageId,new InlineKeyboardMarkup(InlineKeyboardButton.WithCallbackData("Xác nhận dùng kỹ năng","ok|"+string.Join("|",a.Skip(1)))));
                        return;
                    }
                    q.Data=original;game.HandleReply(q);return;
                }
            }
            await Bot.AnswerCallbackQueryAsync(q.Id,"Nút này đã hết lượt.");
        }
    }
}
