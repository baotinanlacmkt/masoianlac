using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.IO;
using File = System.IO.File;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Database;
using Shared;
using Werewolf_Node;
using Werewolf_Node.Models;
using Werewolf_Node.Helpers;

sealed class MockTelegram : HttpMessageHandler
{
    public readonly ConcurrentQueue<(string Method, JObject Body)> Calls = new();
    public long DenyDelivery;
    public bool CanDelete = true;
    int nextId;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        string method = request.RequestUri.AbsolutePath.Split('/').Last();
        var body = new JObject();
        if (request.Content is MultipartFormDataContent parts)
        {
            foreach (var part in parts.Where(p => p.Headers.ContentDisposition?.FileName == null))
            {
                var key = part.Headers.ContentDisposition?.Name?.Trim('"');
                if (key != null) body[key] = await part.ReadAsStringAsync(token);
            }
        }
        else if (request.Content != null)
        {
            var raw = await request.Content.ReadAsStringAsync(token);
            if (raw.StartsWith("{")) body = JObject.Parse(raw);
        }
        Calls.Enqueue((method,body));
        long chat = (long?)body["chat_id"] ?? 1;
        long user = (long?)body["user_id"] ?? 1;
        if (DenyDelivery != 0 && chat == DenyDelivery && method == "sendMessage")
            return new(HttpStatusCode.Forbidden){Content=new StringContent("{\"ok\":false,\"error_code\":403,\"description\":\"Forbidden\"}")};
        object result = method switch
        {
            "getChatMember" => new {status=user is 99 or 90 or 91 ? "administrator":"member",
                user=new {id=user,is_bot=user==99,first_name="Test"},can_delete_messages=CanDelete},
            "getChatMemberCount" => 10,
            "sendPhoto" or "sendMessage" or "editMessageText" or "editMessageReplyMarkup" => new
            {
                message_id=Interlocked.Increment(ref nextId), date=1,
                chat=new{id=chat,type=chat<0?"supergroup":"private"},text="ok",
                photo=new[]{new{file_id="cached",file_unique_id="pic",width=10,height=10}}
            },
            _ => true
        };
        return new(HttpStatusCode.OK){Content=new StringContent(JsonConvert.SerializeObject(new{ok=true,result}))};
    }
}

class Tests
{
    const BindingFlags Instance = BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    const BindingFlags Static = BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly MockTelegram fake = new();
    static readonly string folder = Path.Combine(Path.GetTempPath(), "MaSoiTest-"+Guid.NewGuid().ToString("N"));
    static readonly List<string> passed = new();
    static ConcurrentDictionary<long,Werewolf> Games => (ConcurrentDictionary<long,Werewolf>)typeof(Program).GetField("games",Static).GetValue(null);
    static IPlayer Player(long id,IRole role) => new() {Id=id,Name="Lan"+id,TeleUser=User(id),PlayerRole=role,Team=Werewolf.StartingTeam(role)};
    static User User(long id) => new(){Id=id,FirstName="Lan"+id};
    static Chat Chat(long id) => new(){Id=id,Title=id<0?"Làng thử":null,Type=id<0?ChatType.Supergroup:ChatType.Private};
    static void Set(Werewolf g,string name,object value) => typeof(Werewolf).GetField(name,Instance).SetValue(g,value);
    static object Call(Werewolf g,string name,params object[] args) => typeof(Werewolf).GetMethod(name,Instance).Invoke(g,args);
    static async Task Command(long chat,long user,string text) =>
        await (Task)typeof(Program).GetMethod("Command",Static).Invoke(null,new object[]{new Message{Chat=Chat(chat),From=User(user),Text=text}});
    static async Task Click(long chat,long user,string data,int messageId) =>
        await (Task)typeof(Program).GetMethod("Click",Static).Invoke(null,new object[]{new CallbackQuery{Id="test"+Guid.NewGuid(),From=User(user),Data=data,Message=new Message{MessageId=messageId,Chat=Chat(chat)}}});
    static async Task Wait(Func<bool> predicate,int seconds=10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!predicate() && DateTime.UtcNow < deadline) await Task.Delay(20);
        if (!predicate()) throw new Exception("Timeout");
    }
    static void Check(bool condition,string label)
    {
        if (!condition) throw new Exception(label);
        passed.Add(label);Console.WriteLine("PASS "+label);
    }
    static Werewolf Room(long chat, params IPlayer[] players)
    {
        var g=(Werewolf)RuntimeHelpers.GetUninitializedObject(typeof(Werewolf));
        g.ChatId=chat;g.ChatGroup="Làng thử";g.Guid=Guid.NewGuid().ToString("N");g.IsRunning=true;g.GameDay=1;
        g.Players=players.ToList();g.DbGroup=new(){GroupId=chat,Name="Làng thử",DayTime=1,NightTime=1,LynchTime=1,ShowRolesEnd="All",Language="Vietnamese"};
        g.Language="Vietnamese";g.Locale=new(){Language="Vietnamese",File=Program.Languages["Vietnamese"].Doc};
        Set(g,"InputGate",new object());Set(g,"publicQueueGate",new object());Set(g,"publicQueue",Task.CompletedTask);
        Set(g,"WolfRoles",GameBalancing.WolfRoles);g.CustomWinMessages=new();g.Ui=new(g,User(90));
        using var db=new WWContext();
        db.Groups.Add(g.DbGroup);db.SaveChanges();
        var game=new Database.Game{GroupId=chat,GrpId=g.DbGroup.Id,GroupName="Làng thử",TimeStarted=DateTime.Now,Mode="Normal"};
        db.Games.Add(game);db.SaveChanges();g.GameId=game.Id;
        foreach(var p in players)
        {
            var row=new Database.Player{TelegramId=p.Id,Name=p.Name,Language="Vietnamese"};db.Players.Add(row);db.SaveChanges();
            db.GamePlayers.Add(new(){GameId=game.Id,PlayerId=row.Id,Role=p.PlayerRole.ToString(),Survived=!p.IsDead});
        }
        db.SaveChanges();Games[chat]=g;return g;
    }
    static async Task Ballot(Werewolf g, long target, params IPlayer[] eligible)
    {
        var work=Task.Run(()=>Call(g,"LynchCycle"));
        await Wait(()=>eligible.All(p=>p.CurrentQuestion?.QType==QuestionType.Lynch));
        foreach(var p in eligible)
        {
            var q=p.CurrentQuestion;
            var answer=q.ValidAnswers.First(x=>x.EndsWith("|"+target));
            await Click(p.Id,p.Id,answer,q.MessageId);
        }
        await work;
    }
    static void Deals()
    {
        foreach (int awakening in new[] { 2, 3 })
        {
            var sleeper = new IPlayer { DormantJiangshi = true, JiangshiAwakeningNight = awakening };
            Check(!Werewolf.ShouldAwaken(sleeper, awakening - 1) && Werewolf.ShouldAwaken(sleeper, awakening), "assigned awakening night");
            sleeper.IsDead = true;
            Check(!Werewolf.ShouldAwaken(sleeper, awakening), "dead sleeper stays dormant");
        }
        for (int size = 5; size <= 7; size++)
        {
            var seen = new HashSet<IRole>();
            for (int i = 0; i < 500; i++)
            {
                var deal = GameBalancing.BasicRoles(size);
                if (deal.Count != size || !deal.Contains(IRole.Villager) ||
                    deal.Count(r => r is IRole.Seer or IRole.Detective) != 1 ||
                    deal.Count(r => r is IRole.GuardianAngel or IRole.Blacksmith) != (size >= 6 ? 1 : 0))
                    throw new Exception("Invalid basic deal at " + size);
                seen.UnionWith(deal);
            }
            Check(new[] { IRole.Seer, IRole.Detective, IRole.Mayor, IRole.Prince, IRole.Pacifist, IRole.Drunk }.All(seen.Contains), "basic village variety at " + size);
        }
        int n=0;
        for(int size=5;size<=35;size++)
            for(int pass=0;pass<700;pass++)
            {
                bool chaos=pass%5==0;
                var roles=GameBalancing.Balance(IRole.None,size,chaos,true,out _);
                int badCount=roles.Count(GameBalancing.IsBad);
                bool wolf=roles.Any(r=>GameBalancing.WolfRoles.Contains(r));
                if(roles.Count!=size || badCount<1 || badCount>GameBalancing.BadSeats(size,chaos) || (size==5&&!chaos&&badCount!=1) ||
                    !roles.Any(r=>GameBalancing.WolfRoles.Contains(r) || ((chaos || size==5) && (r is IRole.SerialKiller or IRole.Arsonist))) || roles.Count(r=>r==IRole.Mason)==1 ||
                    (!chaos && !roles.Any(r=>r is IRole.Seer or IRole.ApprenticeSeer or IRole.Detective)) ||
                    (!chaos&&size>=6&&!roles.Any(r=>r is IRole.GuardianAngel or IRole.CultistHunter or IRole.Blacksmith or IRole.Sandman)) ||
                    (size<6&&roles.Contains(IRole.Cultist)) || (!chaos&&size<14&&roles.Count(r=>r is IRole.SerialKiller or IRole.Arsonist)>1) ||
                    (!wolf&&roles.Any(r=>r is IRole.Traitor or IRole.Cursed or IRole.Sorcerer or IRole.Shaman or IRole.Medium)) ||
                    (roles.Contains(IRole.CultistHunter)&&!roles.Contains(IRole.Cultist)) ||
                    (!chaos&&size>=6&&roles.Count(r=>r==IRole.Villager)<size/6) ||
                    (!chaos&&roles.Where(r=>r is IRole.SerialKiller or IRole.Arsonist or IRole.Cultist or IRole.Tanner).Distinct().Count()>(size<18?1:2)) ||
                    (!chaos&&roles.Contains(IRole.Cultist)&&(size<10||roles.Any(r=>r is IRole.SerialKiller or IRole.Arsonist))))
                    throw new Exception("Invalid deal at "+size+(chaos?" (chaos): ":": ")+string.Join(",",roles));
                n++;
            }
        Check(n==21700,"21700 deals, 5-35 seats, regular and chaos, verify pack / information / defense / pairs / attack limits");
    }
    static async Task Main(string[] args)
    {
        Environment.SetEnvironmentVariable("MASOI_BEAT_SCALE","0");
        if (args.Length == 2)
        {
            Environment.SetEnvironmentVariable("MASOI_DATA_DIR",args[1]);
            Setup();
            const long chat=-901, host=801;
            await Command(chat,host,"/choi");
            var room=Games[chat];
            if(args[0]=="save"){
                await Click(host,host,"host|"+room.Guid+"|config",room.Ui.ManagerMessageId);
                foreach(var action in new[]{"roles","pace","death","ballot","roles"})
                    await Click(host,host,"host|"+room.Guid+"|"+action,room.Ui.ManagerMessageId);
                Check(room.GameMode==Shared.GameMode.Chaos,"all settings saved");
            } else {
                Check(room.GameMode==Shared.GameMode.Chaos && room.NightSeconds==45 && room.DaySeconds==90 &&
                    room.VoteSeconds==40 && !room.SecretLynch && room.ShowRolesOnDeath,"all four settings restored after process restart");
                await Command(chat-1,host+2,"/choi");
                var other=Games[chat-1];
                Check(other.GameMode==Shared.GameMode.Normal && !other.AdvancedRoles && other.NightSeconds==30 &&
                    other.SecretLynch && !other.ShowRolesOnDeath,"another group keeps its own defaults");
                other.Kill();
                await Click(host,host,"host|"+room.Guid+"|config",room.Ui.ManagerMessageId);
                for(int i=0;i<2;i++) await Click(host,host,"host|"+room.Guid+"|roles",room.Ui.ManagerMessageId);
                room.Kill();
                await Wait(()=>!Games.ContainsKey(chat));
                await Command(chat,host+1,"/choi");
                room=Games[chat];
                Check(room.AdvancedRoles && room.GameMode==Shared.GameMode.Normal,"new host inherits latest advanced deck after cancelled lobby");
            }
            room.Kill();
            await Wait(()=>!Games.ContainsKey(chat));
            return;
        }
        Environment.SetEnvironmentVariable("MASOI_DATA_DIR",folder);
        try { await Run(); }
        finally
        {
            try { if(Directory.Exists(folder))Directory.Delete(folder,true); }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
    }
    static void Setup()
    {
        WWContext.Initialize();
        Program.Bot=new TelegramBotClient("123456:abcdefghijklmnopqrstuvwxyzABCDE",new HttpClient(fake));
        Program.Me=new(){Id=99,FirstName="Bot",IsBot=true,Username="TestBot"};
        foreach(var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"Languages"),"*.xml"))
            Program.Languages[Path.GetFileNameWithoutExtension(path)]=new LangFile(path);
        Program.English=Program.Languages["English"].Doc;
    }
    static void Content()
    {
        var doc = Program.Languages["Vietnamese"].Doc;
        var books = doc.Descendants("string")
            .Where(x => ((string)x.Attribute("key") ?? "").StartsWith("Book"))
            .ToList();
        Check(books.Count == 47, "47 role cards");
        foreach (var entry in books)
        {
            var key = (string)entry.Attribute("key");
            var text = entry.Element("value")?.Value ?? "";
            Check(!string.IsNullOrWhiteSpace(text), key + " has text");
            Check(text.Length <= 1024, key + " fits photo caption");
            Check(text.Contains("<b>Thắng</b>") || text.Contains("<b>Thắng ngay</b>"), key + " states win condition");
            Check(!text.Contains("thắng cùng phe"), key + " has no legacy team-win phrase");
            Check(!text.Contains("kể cả người đã bị loại"), key + " has no dead-player scoring phrase");
            Check(!text.Contains("· Phe Dân") && !text.Contains("· Phe Sói") &&
                !text.Contains("phe Xấu") && !text.Contains("phe Dân"), key + " uses one faction vocabulary");
            Check(!text.Contains("Kẻ Cầu Cơ"), key + " uses the new Medium name");
        }
        var medium = doc.Descendants("string").First(x => (string)x.Attribute("key") == "Medium").Element("value").Value;
        Check(medium.Contains("Kẻ chiêu hồn"), "Medium uses the new name");
    }
    static async Task Run()
    {
        Setup();
        Content();
        fake.CanDelete=false;
        Check(await ChatModeration.Readiness(-100,ChatType.Group)==null && await ChatModeration.Readiness(-100,ChatType.Supergroup)!=null,
            "basic-group admin and supergroup delete permission");
        fake.CanDelete=true;
        Deals();
        var oldDead=Player(9001,IRole.Villager);oldDead.IsDead=true;
        var fresh=Player(9002,IRole.Villager);fresh.IsDead=true;
        var living=Player(9003,IRole.Wolf);living.Name="A & B";
        var dawn=Room(-9000,oldDead,fresh,living);
        foreach (bool quiet in new[]{false,true})
        {
            Call(dawn,"SendDawnRoster",quiet ? new HashSet<long>{9003} : new HashSet<long>{9002,9003});
            dawn.FlushPublic();
            var report=(string)fake.Calls.Last(c=>(long?)c.Body["chat_id"]==-9000 && c.Method=="sendMessage").Body["text"];
            Check(report.Contains(quiet ? "Vừa mất trong đêm (0): Không có" : "Vừa mất trong đêm (1): Lan9002")
                && report.Contains("Đã tắt thở từ đầu ván (2): Lan9001, Lan9002") && report.Contains("Còn sống (1): A &amp; B"),"dawn roster quiet="+quiet);
        }

        var h=Player(1,IRole.Hunter);h.IsDead=true;
        var hunter=Room(-101,h,Player(2,IRole.Wolf),Player(3,IRole.Villager),Player(4,IRole.Villager));
        var work=Task.Run(()=>hunter.HunterFinalShot(h,KillMthd.Lynch));
        await Wait(()=>h.CurrentQuestion?.QType==QuestionType.HunterKill);
        var msg=new Message{Chat=Chat(-101),From=h.TeleUser,MessageId=123,Text="xin chào"};
        Check(h.IsDead && await ChatModeration.HandleMessage(hunter,msg),"dead hunter moderated during final shot");
        var q=h.CurrentQuestion;
        await Click(h.Id,h.Id,q.ValidAnswers.First(data=>data.EndsWith("|2")),q.MessageId);
        await work;
        Check(h.IsDead && hunter.Players[1].IsDead && hunter.Players[1].DeathCause==KillMthd.HunterShot,"final arrow delivered by private callback");
        h.HiddenDeath=true;
        Check(!await ChatModeration.HandleMessage(hunter,msg) && !h.PubliclyDead,"unpublished death hidden from group and board");
        h.HiddenDeath=false; hunter.Players[1].DeathCause=KillMthd.SerialKilled;
        Check(Werewolf.PrivateRoleDeathStory(hunter.Players[1]).Contains("Sát nhân"),"hidden victim role retains killer cause");
        var warns=fake.Calls.Count(c=>c.Method=="sendMessage" && c.Body.ToString().Contains("Mạnh Bà"));
        await ChatModeration.HandleMessage(hunter,new Message{Chat=Chat(-101),From=User(2),MessageId=125});
        Check(fake.Calls.Count(c=>c.Method=="sendMessage"&&c.Body.ToString().Contains("Mạnh Bà"))==warns,"room reminder cooldown does not suppress deletion");

        var good=Player(11,IRole.Villager);var tanner=Player(15,IRole.Tanner);tanner.NonVote=1;
        var vote=Room(-102,good,Player(12,IRole.Villager),Player(13,IRole.Villager),Player(14,IRole.Wolf),tanner);
        await Ballot(vote,15,vote.Players.Take(4).ToArray());
        using(var db=new WWContext())
        {
            var kills=db.GameKills.Where(k=>k.GameId==vote.GameId&&k.VictimId==tanner.DBPlayerId).Select(k=>k.KillMethodId).ToArray();
            Check(kills.SequenceEqual(new[]{(int)KillMthd.Idle}) && !tanner.FulfilledTannerObjective && vote.IsRunning,"AFK Tanner dies once, no false Bad victory");
        }
        var legal=Room(-103,Player(21,IRole.Villager),Player(22,IRole.Villager),Player(23,IRole.Villager),Player(24,IRole.Wolf),Player(25,IRole.Tanner));
        await Ballot(legal,25,legal.Players.Take(4).ToArray());
        Check(!legal.IsRunning && legal.Players[^1].Won && !legal.Players[3].Won && !legal.Players[0].Won,"legitimate Tanner verdict: Tanner wins alone");
        IPlayer[] Alive(params IRole[] roles) => roles.Select((r,i)=>Player(900+i,r)).ToArray();
        var couple=Alive(IRole.Wolf,IRole.Villager);couple[0].InLove=couple[1].InLove=true;couple[0].LoverId=couple[1].Id;couple[1].LoverId=couple[0].Id;
        Check(Werewolf.WinningTeam(Alive(IRole.SerialKiller,IRole.Villager))==ITeam.SerialKiller &&
            Werewolf.WinningTeam(Alive(IRole.SerialKiller,IRole.Wolf))==ITeam.SerialKiller &&
            Werewolf.WinningTeam(Alive(IRole.SerialKiller,IRole.Villager,IRole.Villager))==null &&
            Werewolf.WinningTeam(Alive(IRole.Arsonist,IRole.Villager))==ITeam.Arsonist &&
            Werewolf.WinningTeam(Alive(IRole.Arsonist,IRole.Wolf))==null &&
            Werewolf.WinningTeam(Alive(IRole.Wolf,IRole.Villager))==ITeam.Wolf &&
            Werewolf.WinningTeam(Alive(IRole.Wolf,IRole.Villager,IRole.Villager))==null &&
            Werewolf.WinningTeam(Alive(IRole.Cultist,IRole.Villager))==ITeam.Cult &&
            Werewolf.WinningTeam(Alive(IRole.Cultist,IRole.Wolf))==null &&
            Werewolf.WinningTeam(Alive(IRole.Villager,IRole.Tanner))==ITeam.Village &&
            Werewolf.WinningTeam(couple)==ITeam.Lovers &&
            Werewolf.WinningTeam(Array.Empty<IPlayer>())==ITeam.NoOne,"faction win conditions");
        var missing=Room(-104,Player(31,IRole.Villager),Player(32,IRole.Villager),Player(33,IRole.Villager),Player(34,IRole.Wolf),Player(35,IRole.Tanner));
        fake.DenyDelivery=35;missing.Players[^1].NonVote=1;
        await Ballot(missing,34,missing.Players.Take(3).ToArray());
        fake.DenyDelivery=0;
        Check(!missing.Players[^1].IsDead && missing.Players[^1].NonVote==1,"undelivered ballot incurs no AFK penalty");

        foreach(bool secret in new[]{false,true})
        {
            long first=secret?210:200;
            var members=Enumerable.Range(0,5).Select(i=>Player(first+i,i==4?IRole.Wolf:i==2&&secret?IRole.Mayor:IRole.Villager)).ToArray();
            var table=Room(-first,members);
            table.SecretLynch=secret;
            members[2].HasUsedAbility=secret;
            table.DbGroup.LynchTime=4;
            var voting=Task.Run(()=>Call(table,"LynchCycle"));
            await Wait(()=>members.All(p=>p.CurrentQuestion?.QType==QuestionType.Lynch));
            foreach(var voter in members)
            {
                var menu=voter.CurrentQuestion;
                long targetId=voter==members[0]||voter==members[4]?first+1:first;
                await Click(voter.Id,voter.Id,menu.ValidAnswers.Single(x=>x.EndsWith("|"+targetId)),menu.MessageId);
            }
            await voting;table.FlushPublic();
            var tally=fake.Calls.Where(c=>c.Method=="sendMessage"&&(long?)c.Body["chat_id"]==table.ChatId)
                .Select(c=>(string)c.Body["text"]).Single(t=>t.Contains("Kết quả bỏ phiếu"));
            var lines=tally.Split('\n');
            Check(lines.Length==3 && lines[1].Contains("Lan"+first+"</a> · "+(secret?"4 phiếu (3 người bầu)":"3 phiếu")) &&
                lines[2].Contains("Lan"+(first+1)+"</a> · 2 phiếu"),"ranked tally from five actual ballots, secret="+secret);
        }

        var bitten=Player(41,IRole.Villager);bitten.Bitten=true;var alpha=Player(42,IRole.AlphaWolf);alpha.IsDead=true;
        var pending=Room(-105,bitten,alpha,Player(43,IRole.Villager),Player(44,IRole.Villager));
        Check(!(bool)Call(pending,"CheckForGameEnd") && pending.IsRunning,"pending alpha bite defers verdict");
        pending.GameDay=2;pending.DbGroup.NightTime=1;
        Call(pending,"NightCycle");
        Check(bitten.PlayerRole==IRole.Wolf && bitten.Team==ITeam.Wolf && !bitten.Bitten && pending.IsRunning,"next night converts last pending wolf before verdict");
        var guard=Player(51,IRole.GuardianAngel);var jiangshi=Player(52,IRole.Cultist);var target=Player(53,IRole.Villager);
        var protectedGame=Room(-106,guard,jiangshi,target,Player(54,IRole.Wolf),Player(55,IRole.Villager));
        guard.IsDead=true;guard.Choice=53;jiangshi.Choice=53;
        Call(protectedGame,"ResolveJiangshiBite",guard);
        Check(target.WasSavedLastNight&&!target.IsDead&&target.Team==ITeam.Village,"previously committed protection blocks Jiangshi even after guard dies");
        Check(Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Village},ITeam.Village) &&
            Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Village,IsDead=true,SuccessfulHeroSacrifice=true},ITeam.Village) &&
            Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Village,IsDead=true},ITeam.Village) &&
            Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Wolf,IsDead=true},ITeam.Wolf) &&
            !Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Wolf},ITeam.Village) &&
            !Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Village},ITeam.NoOne) &&
            !Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Village,IsDead=true,DiedByFleeOrIdle=true},ITeam.Village) &&
            !Werewolf.HasPersonalVictory(new IPlayer{Team=ITeam.Village,IsDead=true,Fled=true},ITeam.Village),"dead players on the winning team win; fleed and idle players do not");
        await PeaceOrder(-107,110,true);
        await PeaceOrder(-108,120,false);
        await Lifecycle();
        Console.WriteLine(passed.Count+" checks passed");
    }
    static async Task PeaceOrder(long chat,long firstId,bool peaceFirst)
    {
        var pacifist=Player(firstId,IRole.Pacifist);
        var trouble=Player(firstId+1,IRole.Troublemaker);
        var room=Room(chat,pacifist,trouble,Player(firstId+2,IRole.Wolf),Player(firstId+3,IRole.Villager),Player(firstId+4,IRole.Villager));
        room.Time=Werewolf.GameTime.Day;room.AcceptPeace=true;
        Call(room,"SendDayActions");
        async Task Use(IPlayer player,string value)
        {
            var menu=player.CurrentQuestion;
            var data=menu.ValidAnswers.Single(v=>v.EndsWith("|"+value));
            await Click(player.Id,player.Id,data,menu.MessageId);
            await Click(player.Id,player.Id,"ok|"+data.Substring(5),menu.MessageId);
        }
        if(peaceFirst){await Use(pacifist,"peace");await Use(trouble,"yes");}
        else{await Use(trouble,"yes");await Use(pacifist,"peace");}
        var before=fake.Calls.Count(c=>c.Method=="sendMessage"&&c.Body.ToString().Contains("Bạn nghi ai nhất"));
        Call(room,"LynchCycle");
        var after=fake.Calls.Count(c=>c.Method=="sendMessage"&&c.Body.ToString().Contains("Bạn nghi ai nhất"));
        Check(pacifist.HasUsedAbility && trouble.HasUsedAbility!=peaceFirst && before==after &&
            room.Snapshot().All(p=>!p.IsDead),"peace cancels remaining ballots, peace first="+peaceFirst);
    }

    static async Task Lifecycle()
    {
        const long chat=-201;
        await Task.WhenAll(new long[]{67,68}.Select(id=>Task.Run(()=>Command(chat,id,"/choi"))));
        var room=Games[chat];
        long host=room.Ui.HostId, guest=host==67?68:67;
        Check((host==67||host==68) && fake.Calls.Count(c=>c.Method=="sendMessage" &&
            (long?)c.Body["chat_id"]==chat && ((string)c.Body["text"]??"").Contains("Nhóm đã có bàn do Lan"+host))==1,
            "concurrent ordinary openers elect one host and tell the other who owns the table");
        await Command(host,host,"/start manage"+room.Guid);
        await Click(guest,guest,"host|"+room.Guid+"|config",room.Ui.ManagerMessageId);
        Check(room.Ui.ManagerView=="main","another member cannot configure the table");
        await Click(host,host,"host|"+room.Guid+"|config",room.Ui.ManagerMessageId);
        var originalPace=room.NightSeconds;
        await Click(host,host,"host|"+room.Guid+"|pace",room.Ui.ManagerMessageId);
        using(var saved=new WWContext()) Check(room.NightSeconds!=originalPace &&
            saved.Groups.Single(x=>x.GroupId==chat).NightTime==room.NightSeconds,"host settings committed immediately");
        var beforeExtension=room.LobbySeconds;
        await Click(chat,guest,"extend|"+room.Guid,room.Ui.BoardMessageId);
        Check(room.LobbySeconds<=beforeExtension,"guest cannot extend");
        await Click(chat,host,"extend|"+room.Guid,room.Ui.BoardMessageId);
        await Click(host,host,"host|"+room.Guid+"|extend",room.Ui.ManagerMessageId);
        Check(room.LobbySeconds>=beforeExtension+117,"two host extensions add two minutes");
        Check(room.Snapshot().Single().Id==host,"host automatically joins");
        await Click(host,host,"leave|"+room.Guid,1);Check(room.Snapshot().Length==0,"join and leave lobby in PM");
        await Click(guest,guest,"take|"+room.Guid,1);Check(room.Ui.HostId==host,"ordinary member cannot take over");
        foreach(long id in new long[]{61,62,63,64})await Command(id,id,"/start join"+Program.ClientId+room.Guid);
        string start="begin|"+room.Guid;
        bool Visible() => fake.Calls.Last(c=>(long?)c.Body["chat_id"]==chat &&
            c.Body["reply_markup"]?["inline_keyboard"]!=null).Body["reply_markup"].ToString().Contains(start);
        Check(!Visible(),"quick start hidden with four players");
        await Click(chat,host,start,room.Ui.BoardMessageId);
        Check(!room.KillTimer,"cannot start below minimum");
        await Command(65,65,"/start join"+Program.ClientId+room.Guid);
        Check(Visible(),"fifth join shows quick start on group board");
        await Click(65,65,"leave|"+room.Guid,1);
        Check(!Visible(),"quick start disappears when fifth player leaves");
        await Command(65,65,"/start join"+Program.ClientId+room.Guid);
        await Click(chat,guest,start,room.Ui.BoardMessageId);
        await Click(chat,host,start,room.Ui.BoardMessageId+1);
        Check(!room.KillTimer,"guest and outdated board cannot start");
        room.DbGroup.NightTime=1;room.DbGroup.DayTime=1;room.DbGroup.LynchTime=3;
        await Click(chat,host,start,room.Ui.BoardMessageId);
        await Click(chat,host,start,room.Ui.BoardMessageId);
        Check(room.KillTimer,"host locks lobby immediately from group");
        await Wait(()=>room.IsRunning && !room.IsInitializing && room.GameDay==1);
        // Bàn 5 người: kẻ tấn công duy nhất có thể là Sói, Sát nhân hoặc Phóng hỏa (mỗi vai một phe).
        var wolf=room.Snapshot().Single(p=>p.Team is ITeam.Wolf or ITeam.SerialKiller or ITeam.Arsonist);
        var victim=room.Snapshot().First(p=>p.PlayerRole==IRole.Villager);
        var action = wolf.PlayerRole switch { IRole.SerialKiller => QuestionType.SerialKill, IRole.Arsonist => QuestionType.Douse, _ => QuestionType.Kill };
        await Wait(()=>wolf.CurrentQuestion?.QType==action);
        var night=wolf.CurrentQuestion;await Click(wolf.Id,wolf.Id,night.ValidAnswers.First(x=>x.EndsWith("|"+victim.Id)),night.MessageId);
        await Wait(()=>room.Time==Werewolf.GameTime.Lynch&&room.Snapshot().Where(x=>!x.IsDead).All(p=>p.CurrentQuestion?.QType==QuestionType.Lynch),35);
        Check(action==QuestionType.Douse ? victim.Doused && !victim.PubliclyDead : victim.PubliclyDead,"first night attack or dousing");
        foreach(var voter in room.Snapshot().Where(p=>!p.IsDead&&p.Id!=wolf.Id))
        {
            var ballot=voter.CurrentQuestion;
            await Click(voter.Id,voter.Id,ballot.ValidAnswers.First(x=>x.EndsWith("|"+wolf.Id)),ballot.MessageId);
        }
        await Wait(()=>!Games.ContainsKey(chat) && fake.Calls.Any(c=>c.Method=="editMessageReplyMarkup"&&c.Body.ToString().Contains("again|"+room.Guid)));
        Check(room.Snapshot().Where(p=>p.Team==ITeam.Village&&!p.IsDead).All(p=>p.Won)&&victim.Won,"game from opening through dawn, voting and individual results, dead victors included");
        var events=fake.Calls.ToArray();
        var verdict=Array.FindIndex(events,c=>((string)c.Body["caption"]??"").Contains("Người Tốt chiến thắng"));
        var death=Array.FindIndex(events,c=>((string)c.Body["text"]??"").Contains("lĩnh trọn cú ngoạm"));
        Check(verdict>=0 && (action!=QuestionType.Kill || (death>=0 && verdict>death)),"dawn narration precedes result");
        await Click(chat,guest,"again|"+room.Guid,room.Ui.ReplayMessageId);
        var next=Games[chat];
        await Click(chat,host,"again|"+room.Guid,room.Ui.ReplayMessageId);
        Check(next==Games[chat]&&next.Ui.HostId==guest&&next.IsJoining&&next.Snapshot().Single().Id==guest &&
            next.NightSeconds==45,"ordinary member reopens a fresh lobby and duplicate replay preserves it");
        await Click(91,91,"take|"+next.Guid,1);Check(next.Ui.HostId==91,"verified group admin can recover management");
        Games[chat].Kill();
        await Wait(()=>!Games.ContainsKey(chat));
        var stale=Room(-202,Player(71,IRole.Villager));
        var entry=new RoomJournal.Entry(stale.ChatId,stale.Guid,stale.GameId,915,90,916);
        File.WriteAllText(Path.Combine(folder,"active-rooms",stale.Guid+".json"),System.Text.Json.JsonSerializer.Serialize(entry));
        Games.TryRemove(stale.ChatId,out _);
        await RoomJournal.Recover();
        using var db=new WWContext();
        Check(db.Games.Find(stale.GameId).Winner=="Interrupted"&&!File.Exists(Path.Combine(folder,"active-rooms",stale.Guid+".json")),"restart closes stale board, records interruption");
    }
}
