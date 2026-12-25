using System;
using System.Collections.Generic;

namespace Library
{
    /// <summary>
    /// Animation frames of the monsters the fork (zircon-legend) added, MonsterImage 2000+.
    /// Kept apart from FrameSet so upstream changes to FrameSet merge cleanly.
    /// </summary>
    public static class ForkFrameSet
    {
        // FrameSet.LobsterSpawn is declared upstream but never filled; these are the frames of Mon-45 shape 2 (the
        // Lobster Lord's spawn): 7 standing, 4 walking, 10 attacking, 3 struck, 12 dying (directions 20 apart).
        public static readonly Dictionary<MirAnimation, Frame> LobsterSpawn = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 7, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Walking] = new Frame(80, 4, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 4, 10, TimeSpan.FromMilliseconds(50)) { Reversed = true, StaticSpeed = true },
            [MirAnimation.Combat1] = new Frame(160, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 12, 20, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(331, 1, 20, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> GardenSoldier = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 10, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(240, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(400, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(480, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(488, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> GardenDefender = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 9, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(240, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(320, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(400, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(409, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> RedBlossom = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 10, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Combat1] = new Frame(160, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(240, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(320, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(400, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(409, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> BlueBlossom = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 10, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Combat2] = new Frame(160, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100))
        };

        public static readonly Dictionary<MirAnimation, Frame> FireBird = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(320, 5, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(240, 5, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat4] = new Frame(400, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(480, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(560, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(569, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> Hehua = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Show] = new Frame(0, 10, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Standing] = new Frame(0, 10, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Walking] = new Frame(0, 10, 10, TimeSpan.FromMilliseconds(200))
        };

        public static readonly Dictionary<MirAnimation, Frame> SDMob27 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.StoneStanding] = new Frame(0, 1, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Show] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Walking] = new Frame(240, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat1] = new Frame(320, 9, 10, TimeSpan.FromMilliseconds(70)),
            [MirAnimation.Combat2] = new Frame(400, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(480, 3, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Struck] = new Frame(240, 4, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(560, 10, 20, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(713, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> SDMob28 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Die] = new Frame(480, 10, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Dead] = new Frame(560, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> SDMob29 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Show] = new Frame(0, 13, 20, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Hide] = new Frame(0, 13, 20, TimeSpan.FromMilliseconds(100))
            {
                Reversed = true
            },
            [MirAnimation.Standing] = new Frame(160, 4, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Walking] = new Frame(240, 6, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat1] = new Frame(320, 8, 10, TimeSpan.FromMilliseconds(70)),
            [MirAnimation.Pushed] = new Frame(400, 3, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Die] = new Frame(480, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(480, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> Xianjin = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 5, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Dead] = new Frame(5, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> Changmingdeng = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 1, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Die] = new Frame(80, 6, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(85, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> CrazedPrimate = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 6, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(400, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(327, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> HellBringer = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 6, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Walking] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat1] = new Frame(160, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(480, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(400, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat4] = new Frame(560, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 4, 10, TimeSpan.FromMilliseconds(100))
        };

        public static readonly Dictionary<MirAnimation, Frame> YurinMon0 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Combat1] = new Frame(160, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(328, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> YurinMon1 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Combat1] = new Frame(160, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(400, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100))
        };

        public static readonly Dictionary<MirAnimation, Frame> WhiteBeardedTiger = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 6, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(400, 6, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(328, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> HardenedRhino = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 6, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Walking] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(400, 6, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(480, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(326, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> Mammoth = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 6, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Walking] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat2] = new Frame(400, 6, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(480, 6, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100))
        };

        public static readonly Dictionary<MirAnimation, Frame> CursedSlave1 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Walking] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat3] = new Frame(400, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(328, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> CursedSlave2 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Walking] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat1] = new Frame(160, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(400, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(328, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> CursedSlave3 = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Walking] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Pushed] = new Frame(80, 8, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat1] = new Frame(160, 9, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Combat2] = new Frame(400, 8, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100))
        };

        public static readonly Dictionary<MirAnimation, Frame> PoisonousGolem = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Standing] = new Frame(0, 6, 10, TimeSpan.FromMilliseconds(500)),
            [MirAnimation.Walking] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(80)),
            [MirAnimation.Pushed] = new Frame(80, 10, 10, TimeSpan.FromMilliseconds(50))
            {
                Reversed = true,
                StaticSpeed = true
            },
            [MirAnimation.Combat3] = new Frame(400, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Struck] = new Frame(240, 3, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Die] = new Frame(320, 7, 10, TimeSpan.FromMilliseconds(100)),
            [MirAnimation.Dead] = new Frame(326, 1, 10, TimeSpan.FromMilliseconds(1000))
        };

        public static readonly Dictionary<MirAnimation, Frame> Yanhua = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Show] = new Frame(0, 8, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Standing] = new Frame(0, 8, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Walking] = new Frame(0, 8, 10, TimeSpan.FromMilliseconds(200))
        };

        public static readonly Dictionary<MirAnimation, Frame> Qitiandashen = new Dictionary<MirAnimation, Frame>()
        {
            [MirAnimation.Show] = new Frame(30000, 10, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Standing] = new Frame(30000, 10, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Walking] = new Frame(30080, 6, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Running] = new Frame(30160, 6, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Pushed] = new Frame(30240, 1, 10, TimeSpan.FromMilliseconds(200)),
            [MirAnimation.Combat1] = new Frame(30560, 5, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Struck] = new Frame(30720, 6, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Die] = new Frame(31920, 10, 10, TimeSpan.FromMilliseconds(150)),
            [MirAnimation.Dead] = new Frame(31929, 1, 10, TimeSpan.FromMilliseconds(1000)) // the fork had 31930: the next direction's first dying frame, and past the art facing north-west
        };
    }
}
