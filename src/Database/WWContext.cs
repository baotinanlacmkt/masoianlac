using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Database
{
    public sealed class VillageMember
    {
        public long ChatId { get; set; }
        public long UserId { get; set; }
        public string Label { get; set; }
    }
    public sealed class WWContext : DbContext
    {
        internal static string UserDirectory => Environment.GetEnvironmentVariable("MASOI_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MaSoiHoiBan");
        protected override void OnConfiguring(DbContextOptionsBuilder options) =>
            options.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=Path.Combine(UserDirectory,"lang.db")}.ToString());
        protected override void OnModelCreating(ModelBuilder m)
        {
            m.Entity<VillageMember>().HasKey(x=>new { x.ChatId, x.UserId });
            m.Entity<Player>().HasIndex(x=>x.TelegramId).IsUnique();
            m.Entity<Group>().HasIndex(x=>x.GroupId).IsUnique();
            m.Entity<Player>().HasMany(x=>x.GamePlayers).WithOne().HasForeignKey(x=>x.PlayerId);
            m.Entity<RefreshDate>().HasKey(x=>x.Lock);
            m.Entity<Group>().Ignore(x=>x.ShowRolesDeath).Ignore(x=>x.AllowFlee);
        }
        public DbSet<Group> Groups => Set<Group>();
        public DbSet<Player> Players => Set<Player>();
        public DbSet<Game> Games => Set<Game>();
        public DbSet<GameKill> GameKills => Set<GameKill>();
        public DbSet<GamePlayer> GamePlayers => Set<GamePlayer>();
        public DbSet<GroupRanking> GroupRanking => Set<GroupRanking>();
        public DbSet<RefreshDate> RefreshDate => Set<RefreshDate>();
        public DbSet<Language> Language => Set<Language>();
        public static void Initialize()
        {
            Directory.CreateDirectory(UserDirectory);
            Console.WriteLine("Cơ sở dữ liệu: " + Path.GetFullPath(Path.Combine(UserDirectory, "lang.db")));
            using var db=new WWContext();
            db.Database.EnsureCreated();
            db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS VillageMember (ChatId INTEGER NOT NULL, UserId INTEGER NOT NULL, Label TEXT, PRIMARY KEY(ChatId,UserId))");
            db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS VillageRosterSeed (Id INTEGER PRIMARY KEY)");
            using var migration = db.Database.BeginTransaction();
            if (db.Database.ExecuteSqlRaw("INSERT OR IGNORE INTO VillageRosterSeed VALUES (1)") == 1)
                db.Database.ExecuteSqlRaw("INSERT OR IGNORE INTO VillageMember SELECT DISTINCT g.GroupId,p.TelegramId,COALESCE('@' || NULLIF(p.UserName,''),p.Name) FROM Games g JOIN GamePlayers gp ON gp.GameId=g.Id JOIN Players p ON p.Id=gp.PlayerId");
            migration.Commit();
            if(!db.RefreshDate.Any()){db.RefreshDate.Add(new RefreshDate{Lock="X",Date=DateTime.Now});db.SaveChanges();}
        }
        int IdleCount(long uid,long? groupId)
        {
            var since=DateTime.Now.AddHours(-24);
            return (from kill in GameKills join p in Players on kill.VictimId equals p.Id join g in Games on kill.GameId equals g.Id
                where p.TelegramId==uid && kill.KillMethodId==16 && kill.TimeStamp>=since && (!groupId.HasValue || g.GroupId==groupId)
                select kill.Id).Count();
        }
        public IEnumerable<int?> GetIdleKills24Hours(long uid) => new int?[]{IdleCount(uid,null)};
        public IEnumerable<int?> GetGroupIdleKills24Hours(long uid,long group) => new int?[]{IdleCount(uid,group)};
    }
}
