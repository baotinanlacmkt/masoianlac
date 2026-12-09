using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Shared
{
    public static class GameBalancing
    {
        static void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = RandomNumberGenerator.GetInt32(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        public static readonly Random R = new Random();
        public static readonly IRole[] WolfRoles = { IRole.Wolf, IRole.AlphaWolf, IRole.WolfCub, IRole.Lycan };

        static readonly IRole[] FivePlayerAttackers = { IRole.Wolf, IRole.SerialKiller, IRole.Arsonist };

        public static List<IRole> BasicRoles(int playerCount)
        {
            var attacker = playerCount == 5 ? FivePlayerAttackers[RandomNumberGenerator.GetInt32(FivePlayerAttackers.Length)] : IRole.Wolf;
            bool hasJiangshi = playerCount is 6 or 7 && RandomNumberGenerator.GetInt32(4) == 0;
            var roles = new List<IRole> { attacker, IRole.Villager };
            if (hasJiangshi) roles.Add(IRole.Cultist);
            if (playerCount == 7 && !hasJiangshi) roles.Add(IRole.Wolf);

            roles.Add(RandomNumberGenerator.GetInt32(2) == 0 ? IRole.Seer : IRole.Detective);
            if (playerCount >= 6)
                roles.Add(RandomNumberGenerator.GetInt32(2) == 0 ? IRole.GuardianAngel : IRole.Blacksmith);

            var villageRoles = new List<IRole> { IRole.Villager, IRole.Mayor, IRole.Prince, IRole.Pacifist, IRole.Drunk };
            Shuffle(villageRoles);
            roles.AddRange(villageRoles.Take(playerCount - roles.Count));
            return roles;
        }

        static readonly IRole[] SoloKillers = { IRole.SerialKiller, IRole.Arsonist };
        static readonly IRole[] Independents = { IRole.SerialKiller, IRole.Arsonist, IRole.Cultist, IRole.Tanner };
        static readonly IRole[] WolfHelpers = { IRole.Sorcerer, IRole.Shaman, IRole.Medium };
        static readonly IRole[] InfoRoles = { IRole.Seer, IRole.ApprenticeSeer, IRole.Detective };
        static readonly IRole[] VillageShooters = { IRole.Gunner, IRole.Chemist, IRole.Spumpkin };

        /// <summary>Upper bound of evil seats (wolves + wolf helpers + independents).</summary>
        public static int BadSeats(int playerCount, bool chaos) =>
            chaos ? Math.Max(1, (playerCount + 1) / 3) : Math.Max(1, (playerCount + 2) / 4);

        public static int WolfSeats(int playerCount) =>
            playerCount < 7 ? 1 : playerCount < 12 ? 2 : playerCount < 17 ? 3 : playerCount < 23 ? 4 : 5;

        static int IndependentSlots(int playerCount, bool chaos) =>
            (playerCount < 6 ? 0 : playerCount < 18 ? 1 : 2) + (chaos ? 1 : 0);

        public static List<IRole> Balance(IRole roleflags, int playerCount, bool chaos, bool burningOverkill, out List<IRole> possibleRoles, bool validationMode = false)
        {
            var disabled = roleflags.HasFlag(IRole.VALID) || validationMode ? roleflags : IRole.None;
            possibleRoles = RoleConfigHelper.GetRoles().Where(r => !disabled.HasFlag(r) && (r != IRole.Cultist || playerCount >= 6) &&
                (r != IRole.Spumpkin || Enumerable.Range(28, 4).Any(day => IsDateAnywhere(day, 10)))).ToList();
            var good = possibleRoles.Where(r => !IsBad(r)).ToList();
            var bad = possibleRoles.Where(IsBad).ToList();
            Shuffle(good);
            Shuffle(bad);
            var core = bad.Where(WolfRoles.Contains).ToList();
            var smallAttackers = bad.Where(FivePlayerAttackers.Contains).ToList();
            bool soloAllowed = chaos || playerCount == 5;
            if (good.Count == 0 || (core.Count == 0 && !(soloAllowed && smallAttackers.Count > 0)))
                throw new IndexOutOfRangeException("Bộ vai cần có vai Xấu có thể tấn công và Người Tốt.");

            int badSeats = BadSeats(playerCount, chaos);
            var result = new List<IRole>();

            // 1. Kẻ tấn công chính. Bàn 5 người có thể là Sói, Sát nhân hoặc Phóng hỏa.
            IRole first = playerCount == 5 || core.Count == 0
                ? smallAttackers[RandomNumberGenerator.GetInt32(smallAttackers.Count)]
                : core[0];
            result.Add(first);
            bool hasWolf = WolfRoles.Contains(first);

            // 2. Bầy sói theo số người. Hỗn loạn có thể bớt một sói để nhường chỗ cho phe độc lập.
            int wolves = Math.Min(WolfSeats(playerCount), badSeats);
            if (chaos && wolves > 1 && RandomNumberGenerator.GetInt32(2) == 0) wolves--;
            if (hasWolf)
            {
                var wolfPool = bad.Where(r => (WolfRoles.Contains(r) || r == IRole.SnowWolf) && r != first).ToList();
                var plainWolf = possibleRoles.Contains(IRole.Wolf) ? IRole.Wolf : first;
                for (int i = 1; i < wolves; i++)
                {
                    bool special = wolfPool.Count > 0 && (chaos || RandomNumberGenerator.GetInt32(2) == 0);
                    if (special) { result.Add(wolfPool[0]); wolfPool.RemoveAt(0); }
                    else result.Add(plainWolf);
                }
            }

            // 3. Phe độc lập: mỗi slot có ~2/3 khả năng xuất hiện để mỗi ván một khác.
            int indieSlots = IndependentSlots(playerCount, chaos);
            int killers = SoloKillers.Contains(first) ? 1 : 0;
            int killerCap = (playerCount < 14 ? 1 : 2) + (chaos ? 1 : 0);
            foreach (var role in bad.Where(r => Independents.Contains(r) && r != first))
            {
                if (indieSlots == 0 || result.Count >= badSeats) break;
                // Ít phe hơn: Cương thi chỉ từ 10 người và không đi chung kẻ giết người độc lập.
                if (!chaos && role == IRole.Cultist && (playerCount < 10 || killers > 0)) continue;
                if (!chaos && SoloKillers.Contains(role) && result.Contains(IRole.Cultist)) continue;
                indieSlots--;
                if (!chaos && RandomNumberGenerator.GetInt32(3) == 0) continue;
                if (SoloKillers.Contains(role))
                {
                    if (killers >= killerCap) continue;
                    killers++;
                }
                result.Add(role);
            }

            // 4. Vai hỗ trợ sói chỉ có khi có sói và bàn đủ lớn.
            if (hasWolf && (chaos || playerCount >= 9))
                foreach (var role in bad.Where(WolfHelpers.Contains))
                {
                    if (result.Count >= badSeats) break;
                    if (!chaos && RandomNumberGenerator.GetInt32(2) == 0) continue;
                    result.Add(role);
                }

            // 5. Phe Làng.
            bool anyWolf = result.Any(WolfRoles.Contains);
            if (!anyWolf) { good.Remove(IRole.Traitor); good.Remove(IRole.Cursed); }
            if (!result.Contains(IRole.Cultist)) good.Remove(IRole.CultistHunter);

            void Reserve(params IRole[] options)
            {
                var index = good.FindIndex(role => options.Contains(role));
                if (index < 0 || result.Count >= playerCount) return;
                result.Add(good[index]);
                good.RemoveAt(index);
            }
            if (!chaos) Reserve(InfoRoles);
            if (!chaos && playerCount >= 6)
                Reserve(IRole.GuardianAngel, IRole.CultistHunter, IRole.Blacksmith, IRole.Sandman);
            if (result.Contains(IRole.Cultist)) Reserve(IRole.CultistHunter);

            int minVillagers = chaos || !possibleRoles.Contains(IRole.Villager) ? 0 : playerCount / 6;
            int specialLimit = playerCount - minVillagers;
            int shooterSlots = chaos ? playerCount : playerCount < 10 ? 1 : playerCount < 18 ? 2 : 3;
            foreach (var role in good)
            {
                if (result.Count >= specialLimit) break;
                if (role == IRole.Villager) continue;
                if (role == IRole.Mason)
                {
                    if (playerCount < 8 || specialLimit - result.Count < 2) continue;
                    result.Add(role);
                }
                if (VillageShooters.Contains(role))
                {
                    if (shooterSlots == 0) continue;
                    shooterSlots--;
                }
                if ((role == IRole.Beholder || role == IRole.ApprenticeSeer) && !result.Contains(IRole.Seer)) continue;
                result.Add(role);
            }
            var filler = possibleRoles.Contains(IRole.Villager) ? IRole.Villager :
                result.FirstOrDefault(role => !IsBad(role) && role != IRole.Mason);
            if (result.Count < playerCount && filler == IRole.None)
                throw new IndexOutOfRangeException("Thiếu vai Người Tốt có thể chia.");
            while (result.Count < playerCount) result.Add(filler);
            return result;
        }

        public static bool IsBad(IRole role) => role is IRole.Wolf or IRole.AlphaWolf or IRole.WolfCub or IRole.Lycan
            or IRole.Shaman or IRole.Medium or IRole.SnowWolf or IRole.Sorcerer or IRole.Cultist or IRole.Tanner or IRole.SerialKiller or IRole.Arsonist;

        public static bool TryBalance(IRole disabledRoles, int maxPlayers)
        {
            for (int playerCount = 5; playerCount <= maxPlayers; playerCount++)
            {
                try
                {
                    Balance(disabledRoles, playerCount, false, true, out _, true);
                }
                catch (IndexOutOfRangeException)
                {
                    return false;
                }
            }

            return true;
        }

        public static List<IRole> GetRoleList(int playerCount, List<IRole> disabledRoles)
        {
            var rolesToAssign = new List<IRole>();
            //need to set the max wolves so game doesn't end immediately - 25% max wolf population
            //25% was too much, max it at 5 wolves.
            var possiblewolves = new List<IRole>()
            { IRole.Wolf, IRole.AlphaWolf, IRole.WolfCub, IRole.Lycan, IRole.SnowWolf }
                .Where(x => !disabledRoles.Contains(x)).ToList();

            var wolftoadd = possiblewolves[R.Next(possiblewolves.Count())];
            for (int i = 0; i < Math.Min(Math.Max(playerCount / 5, 1), 5); i++)
            {
                rolesToAssign.Add(wolftoadd);
                if (wolftoadd != IRole.Wolf)
                    possiblewolves.Remove(wolftoadd);
                wolftoadd = possiblewolves[R.Next(possiblewolves.Count())];
            }

            if (rolesToAssign.Count == 1 && rolesToAssign[0] == IRole.SnowWolf) // avoid lone snow wolves
                rolesToAssign[0] = IRole.Wolf;

            //add remaining roles to 'card pile'
            foreach (var role in RoleConfigHelper.GetRoles())
            {
                switch (role)
                {
                    case IRole.Wolf:
                    case IRole.Lycan:
                    case IRole.WolfCub:
                    case IRole.AlphaWolf:
                    case IRole.SnowWolf:
                        break;
                    case IRole.CultistHunter:
                    case IRole.Cultist:
                        if (playerCount > 10)
                            rolesToAssign.Add(role);
                        break;
                    case IRole.Spumpkin:
                        // Available for almost a week around Halloween every year
                        if (IsDateAnywhere(28, 10) || IsDateAnywhere(29, 10) || IsDateAnywhere(30, 10) || IsDateAnywhere(31, 10))
                            rolesToAssign.Add(role);
                        break;
                    default:
                        rolesToAssign.Add(role);
                        break;
                }
            }

            //add a couple more masons
            rolesToAssign.Add(IRole.Mason);
            rolesToAssign.Add(IRole.Mason);
            //for smaller games, all roles will be available and chosen randomly.  For large games, it will be about the
            //same as it was before....


            if (rolesToAssign.Any(x => x == IRole.CultistHunter))
            {
                rolesToAssign.Add(IRole.Cultist);
                rolesToAssign.Add(IRole.Cultist);
            }
            //now fill rest of the slots with villagers (for large games)
            for (int i = 0; i < playerCount / 4; i++)
                rolesToAssign.Add(IRole.Villager);
            rolesToAssign = rolesToAssign.Where(x => !disabledRoles.Contains(x)).ToList();
            return rolesToAssign;
        }

        public static int GetStrength(this IRole role, List<IRole> allRoles)
        {
            IRole[] WolfRoles = { IRole.Wolf, IRole.WolfCub, IRole.AlphaWolf, IRole.Lycan };
            IRole[] nonConvertibleRoles = { IRole.Seer, IRole.GuardianAngel, IRole.Detective, IRole.Cursed, IRole.Harlot, IRole.Hunter, IRole.Doppelgänger, IRole.Wolf, IRole.AlphaWolf, IRole.WolfCub, IRole.SerialKiller, IRole.Lycan, IRole.Thief, IRole.SnowWolf };
            switch (role)
            {
                case IRole.Shaman: return 5;
                case IRole.Medium: return 9;
                case IRole.Villager:
                    return 1;
                case IRole.Drunk:
                    return 3;
                case IRole.Harlot:
                    return 6;
                case IRole.Seer:
                    return 7 - allRoles.Count(x => x == IRole.Lycan) - (allRoles.Count(x => x == IRole.WolfMan) * 2);
                case IRole.Traitor:
                    return 0;
                case IRole.GuardianAngel:
                    return 7 + (allRoles.Contains(IRole.Arsonist) ? 1 : 0);
                case IRole.Detective:
                    return 6;
                case IRole.Wolf:
                    return 10;
                case IRole.Cursed:
                    return 1 - allRoles.Count(x => WolfRoles.Contains(x) || x == IRole.SnowWolf) / 2; //vg, or worse
                case IRole.Gunner:
                    return 6;
                case IRole.Tanner:
                    return allRoles.Count / 2;
                case IRole.Fool:
                    return 3;
                case IRole.WildChild:
                    return 1;
                case IRole.Beholder:
                    return 1 + (allRoles.Any(x => x == IRole.Seer) ? 4 : 0) + (allRoles.Any(x => x == IRole.Fool) ? 1 : 0); //only good if seer is present!
                case IRole.ApprenticeSeer:
                    return 6;
                case IRole.Cultist:
                    return 10 + allRoles.Count(x => !nonConvertibleRoles.Contains(x));
                case IRole.CultistHunter:
                    return allRoles.Count(x => x == IRole.Cultist) == 0 ? 1 : 7;
                case IRole.Mason:
                    return allRoles.Count(x => x == IRole.Mason) <= 1 ? 1 : allRoles.Count(x => x == IRole.Mason) + 3; //strength in numbers
                case IRole.Doppelgänger:
                    return 2;
                case IRole.Cupid:
                    return 2;
                case IRole.Hunter:
                    return 6;
                case IRole.SerialKiller:
                    return 15;
                case IRole.Sorcerer:
                    return 2;
                case IRole.AlphaWolf:
                    return 12;
                case IRole.WolfCub:
                    return new[] { IRole.AlphaWolf, IRole.Wolf, IRole.Lycan, IRole.SnowWolf, IRole.WildChild,
                        IRole.Doppelgänger, IRole.Cursed, IRole.Traitor }
                        .Any(x => allRoles.Contains(x)) ? 12 : 10; // only count as 12 if there can be another wolf
                case IRole.Blacksmith:
                    return 5;
                case IRole.ClumsyGuy:
                    return -1;
                case IRole.Mayor:
                    return 4;
                case IRole.Prince:
                    return 3;
                case IRole.WolfMan:
                    return 1;
                case IRole.Augur:
                    return 5;
                case IRole.Pacifist:
                    return 3;
                case IRole.WiseElder:
                    return 3;
                case IRole.Oracle:
                    return 4;
                case IRole.Sandman:
                    return 3;
                case IRole.Lycan:
                    return 10;
                case IRole.Thief:
                    return 0; // Testing 0 instead of 4 since thief
                              // doesn't really seem to "harm" the village team a lot
                case IRole.Troublemaker:
                    return 5;
                case IRole.Chemist:
                    return 0;
                case IRole.SnowWolf:
                    return 15;
                case IRole.GraveDigger:
                    return 5;
                case IRole.Arsonist:
                    return 8;
                case IRole.Spumpkin:
                    return 2;
                case IRole.Chef:
                    return 3;
                case IRole.Barkeep:
                    return 1 + allRoles.Count(x => x == IRole.Villager);
                default:
                    throw new ArgumentOutOfRangeException(nameof(role), role, null);
            }
        }

        /// <summary>
        /// True if right now it's the specified date in any timezone on the world.
        /// </summary>
        public static bool IsDateAnywhere(int day, int month, int? year = null)
        {
            var dates = new[] { DateTime.UtcNow.AddHours(-11), DateTime.UtcNow, DateTime.UtcNow.AddHours(14) };
            return dates.Any(x => x.Day == day && x.Month == month && (!year.HasValue || x.Year == year.Value));
        }
    }
}
