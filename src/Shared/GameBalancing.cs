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
            using (RNGCryptoServiceProvider provider = new RNGCryptoServiceProvider())
            {
                int n = list.Count;
                while (n > 1)
                {
                    byte[] box = new byte[1];
                    do provider.GetBytes(box);
                    while (!(box[0] < n * (byte.MaxValue / n)));
                    int k = (box[0] % n);
                    n--;
                    T value = list[k];
                    list[k] = list[n];
                    list[n] = value;
                }
            }
        }

        public static readonly Random R = new Random();
        public static readonly IRole[] WolfRoles = { IRole.Wolf, IRole.AlphaWolf, IRole.WolfCub, IRole.Lycan };

        public static List<IRole> BasicRoles(int playerCount)
        {
            var roles = new List<IRole> { IRole.Wolf, IRole.Seer };
            if (playerCount >= 6) roles.Add(IRole.GuardianAngel);
            if (playerCount == 7) roles.Add(IRole.Wolf);
            while (roles.Count < playerCount) roles.Add(IRole.Villager);
            return roles;
        }

        public static List<IRole> Balance(IRole roleflags, int playerCount, bool chaos, bool burningOverkill, out List<IRole> possibleRoles, bool validationMode = false)
        {
            var disabled = roleflags.HasFlag(IRole.VALID) || validationMode ? roleflags : IRole.None;
            possibleRoles = RoleConfigHelper.GetRoles().Where(r => !disabled.HasFlag(r) && (r != IRole.Cultist || playerCount >= 10) &&
                (r != IRole.Spumpkin || Enumerable.Range(28, 4).Any(day => IsDateAnywhere(day, 10)))).ToList();
            var good = possibleRoles.Where(r => !IsBad(r)).ToList();
            var bad = possibleRoles.Where(IsBad).ToList();
            Shuffle(good);
            Shuffle(bad);
            var count = Math.Max(1, (playerCount + 1) / 4);
            var result = bad.Take(count).ToList();
            if (result.Count == 0 || good.Count == 0) throw new IndexOutOfRangeException("Thiếu vai cho một phe.");
            while (result.Count < count) result.Add(result[0]);
            if (good.Any(r => r is IRole.Thief or IRole.Doppelgänger))
            {
                var copyable = good.FindIndex(r => r is IRole.Hunter or IRole.Prince or IRole.WiseElder or IRole.WolfMan or IRole.ClumsyGuy);
                if (copyable >= 0) (good[0], good[copyable]) = (good[copyable], good[0]);
            }
            result.AddRange(good.Take(playerCount - count));
            while (result.Count < playerCount) result.Add(IRole.Villager);
            return result;
        }

        public static bool IsBad(IRole role) => role is IRole.Wolf or IRole.AlphaWolf or IRole.WolfCub or IRole.Lycan
            or IRole.SnowWolf or IRole.Sorcerer or IRole.Cultist or IRole.Tanner or IRole.SerialKiller or IRole.Arsonist;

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
