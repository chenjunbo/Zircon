using System.Collections.Generic;
using Library;
using Library.SystemModels;

namespace Server.Envir
{
    /// <summary>
    /// What the web admin's running activities (ServerCore/WebAdmin/Activities.cs) add to the game: rate bonuses, which go
    /// into every player's server buff (PlayerObject.ApplyServerBuff, the buff icon players see), and extra monster drops
    /// (MonsterObject.Drop). Set on the game thread; nothing while no activity runs.
    /// </summary>
    public static class ActivityState
    {
        public static Stats Bonus { get; set; } = new Stats();
        public static IReadOnlyList<ActivityDrop> Drops { get; set; } = new List<ActivityDrop>();
    }

    /// <summary>An extra drop while an activity runs: 1 in <see cref="Chance"/> per kill (raised by the killer's drop rate, shared
    /// in a group like other drops), on any monster unless <see cref="Monster"/>, <see cref="Map"/> or <see cref="BossOnly"/> narrow it.</summary>
    public sealed class ActivityDrop
    {
        public ItemInfo Item { get; init; }
        public int Chance { get; init; }
        public int Amount { get; init; } = 1;
        public MonsterInfo Monster { get; init; }
        public MapInfo Map { get; init; }
        public bool BossOnly { get; init; }
    }
}
