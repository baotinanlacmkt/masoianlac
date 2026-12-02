using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Telegram.Bot;
using Telegram.Bot.Requests;
using Werewolf_Node.Models;

namespace Werewolf_Node
{
    internal static class ChatModeration
    {
        internal class ApiRequest<T> : RequestBase<T>
        {
            public ApiRequest(string method, long chat, long user) : base(method) { Chat = chat; User = user; }
            [JsonProperty("chat_id")] public long Chat;
            [JsonProperty("user_id")] public long User;
        }
        internal sealed class Restriction : ApiRequest<bool>
        {
            public Restriction(Record record, Dictionary<string,bool> permissions, long until)
                : base("restrictChatMember", record.Chat, record.User) { Permissions = permissions; Until = until; }
            [JsonProperty("permissions")] public Dictionary<string,bool> Permissions;
            [JsonProperty("until_date")] public long Until;
            [JsonProperty("use_independent_chat_permissions")] public bool Independent = true;
        }
        internal sealed class Record
        {
            public long Chat, User, Until;
            public string Game;
            public Dictionary<string,bool> Permissions;
        }
        static readonly SemaphoreSlim gate = new(1,1);
        static string DirectoryPath => Path.Combine(Environment.GetEnvironmentVariable("MASOI_DATA_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MaSoiHoiBan"),"chat-restrictions");
        internal static Task<JObject> Member(long chat,long user) =>
            Program.Bot.MakeRequestAsync(new ApiRequest<JObject>("getChatMember",chat,user));
        internal static async Task<bool> IsAdmin(long chat,long user) =>
            (string)(await Member(chat,user))["status"] is "creator" or "administrator";
        internal static Dictionary<string,bool> Permissions(JObject member,bool allowAll=false)
        {
            var names = new[]{"can_send_messages","can_send_audios","can_send_documents","can_send_photos",
                "can_send_videos","can_send_video_notes","can_send_voice_notes","can_send_polls",
                "can_send_other_messages","can_add_web_page_previews","can_change_info",
                "can_invite_users","can_pin_messages","can_manage_topics"};
            return names.ToDictionary(n=>n,n=>allowAll || (bool?)member?[n]==true);
        }
        internal static async Task<string> Readiness(long chat, Telegram.Bot.Types.Enums.ChatType type)
        {
            var member=await Member(chat,Program.Me.Id);
            return (string)member["status"]=="administrator" && (type == Telegram.Bot.Types.Enums.ChatType.Group || (bool?)member["can_delete_messages"] == true)
                ? null : "Hãy cấp cho bot quyền admin Xóa tin nhắn trước khi mở bàn.";
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<(long Chat,long User),DateTime> reminders = new();
        static readonly System.Collections.Concurrent.ConcurrentDictionary<long,DateTime> groupReminders = new();
        internal static void Forget(long chat)
        {
            groupReminders.TryRemove(chat,out _);
            foreach(var key in reminders.Keys.Where(k=>k.Chat==chat))
                reminders.TryRemove(key,out _);
        }
        internal static async Task<bool> HandleMessage(Werewolf game,Telegram.Bot.Types.Message message)
        {
            if(game==null || (!game.IsRunning && !game.PublishingResult) || game.IsJoining || game.IsInitializing ||
                message.Chat.Id!=game.ChatId || message.From==null || message.From.IsBot ||
                message.SenderChat!=null) return false;
            var player=game.Players?.FirstOrDefault(p=>p.Id==message.From.Id);
            if(player==null || !player.PubliclyDead)return false;
            var sent = message.EditDate ?? message.Date;
            if (sent != default && player.PublicDeathAt != default &&
                new DateTimeOffset(sent.ToUniversalTime()).ToUnixTimeSeconds() < player.PublicDeathAt.ToUnixTimeSeconds())
                return false;
            bool deleted=false;
            try
            {
                await Program.Bot.DeleteMessageAsync(game.ChatId,message.MessageId);
                deleted=true;
            }
            catch(Exception error){Console.WriteLine("Chưa xóa được tin người chết: "+error.GetType().Name);}
            if(!game.IsRunning && !game.PublishingResult)return true;
            var key=(game.ChatId,player.Id);
            var now=DateTime.UtcNow;
            if(reminders.TryGetValue(key,out var last) && now-last<TimeSpan.FromSeconds(60))return true;
            if(groupReminders.TryGetValue(game.ChatId,out var previous) && now-previous<TimeSpan.FromSeconds(15))return true;
            reminders[key]=now;
            groupReminders[game.ChatId]=now;
            var name=System.Net.WebUtility.HtmlEncode(player.Name ?? message.From.FirstName ?? "Bạn");
            try
            {
                await Program.Send("👻 "+name+" chết rồi mà vẫn cố bật mic à? Im lặng, đi uống canh Mạnh Bà đi! Đợi hết ván rồi về kể khổ."
                    +(deleted?"":"\nBot chưa xóa được tin. Admin kiểm tra quyền Xóa tin nhắn giúp nhé."),game.ChatId);
            }
            catch(Exception error){Console.WriteLine("Chưa gửi được lời nhắc: "+error.GetType().Name);}
            return true;
        }
        internal static async Task RestoreInactive()
        {
            await gate.WaitAsync();
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                foreach(var path in Directory.GetFiles(DirectoryPath,"*.json"))
                {
                    try
                    {
                        var record=JsonConvert.DeserializeObject<Record>(File.ReadAllText(path));
                        if(Program.IsGameActive(record.Game))continue;
                        var member=await Member(record.Chat,record.User);
                        if((string)member["status"] is not ("creator" or "administrator" or "left" or "kicked"))
                        {
                            var remaining=record.Until-DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                            if(record.Until>0 && remaining>0 && remaining<31)await Task.Delay(TimeSpan.FromSeconds(remaining+1));
                            var expired=record.Until>0 && record.Until<=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                            await Program.Bot.MakeRequestAsync(new Restriction(record,expired?Permissions(null,true):record.Permissions,expired?0:record.Until));
                        }
                        File.Delete(path);
                    }
                    catch(Exception error){Console.WriteLine("Chờ mở lại chat: "+error.GetType().Name);}
                }
            }
            finally{gate.Release();}
        }
        internal static async Task RecoveryLoop()
        {
            while(true)
            {
                await Task.Delay(30000);
                try{await RestoreInactive();}catch(Exception error){Console.WriteLine("Khôi phục chat: "+error.GetType().Name);}
            }
        }
    }
}
