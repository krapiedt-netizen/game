using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    public enum PlanetType { Rocky, Icy, Gas, Volcanic, Barren }

    public sealed class Deposit
    {
        public int ResourceId;
        public long Remaining;
        public int MaxExtractPerTick;
        public int UsedThisTick; // réinitialisé à chaque tick
        public bool Premium;     // gisement riche (réserves doublées, rendement accru) ; sur une planète d'alliance, réservé aux amis
    }

    public sealed class Planet
    {
        public int Id;
        public int SystemId;
        public string Name;
        public PlanetType Type;
        public List<Deposit> Deposits = new List<Deposit>();
        public int OwnerId = -1; // -1 : neutre, sinon id d'alliance
        public int Garrison;
        public bool Destroyed;
        public long QuarantineUntil; // tick de fin de quarantaine (maladie)
        public long LastAttackedTick = -1;
        public int BaseDangerPpm; // risque de raid pirate par tick (parties par million)
    }

    public sealed class StarSystem
    {
        public int Id;
        public string Name;
        public int X, Y;
        public List<int> PlanetIds = new List<int>();
    }

    public sealed class Universe
    {
        public ulong Seed;
        public List<StarSystem> Systems = new List<StarSystem>();
        public List<Planet> Planets = new List<Planet>();

        private static readonly string[] Syl1 = { "Ar", "Vel", "Kor", "Zen", "Ith", "Mor", "Sol", "Tau", "Nar", "Cae", "Dra", "Eri" };
        private static readonly string[] Syl2 = { "an", "or", "is", "ex", "ul", "ar", "en", "ix" };
        private static readonly string[] Syl3 = { "a", "us", "on", "is", "ia", "um" };

        private static readonly int[][] TypeAffinity =
        {
            new[] { 0, 3, 4 },    // Rocky : fer, cuivre, titane
            new[] { 1, 2 },       // Icy : glace, silicium
            new[] { 1, 5 },       // Gas : glace, platine
            new[] { 0, 4, 5 },    // Volcanic : fer, titane, platine
            new[] { 0, 2, 3 },    // Barren : fer, silicium, cuivre
        };

        public static Universe Generate(ulong seed, int systemCount = 8)
        {
            var rng = Rng.Derive(seed, "universe");
            var u = new Universe { Seed = seed };
            var usedNames = new HashSet<string>();

            for (int s = 0; s < systemCount; s++)
            {
                var sys = new StarSystem { Id = s, Name = UniqueName(rng, usedNames), X = rng.NextInt(0, 200), Y = rng.NextInt(0, 200) };
                u.Systems.Add(sys);
                int planetCount = rng.NextInt(2, 6);
                for (int p = 0; p < planetCount; p++)
                {
                    var planet = new Planet
                    {
                        Id = u.Planets.Count,
                        SystemId = s,
                        Name = sys.Name + " " + Roman(p + 1),
                        Type = (PlanetType)rng.NextInt(0, 5),
                    };
                    GenerateDeposits(rng, planet);
                    u.Planets.Add(planet);
                    sys.PlanetIds.Add(planet.Id);
                }
            }
            return u;
        }

        private static void GenerateDeposits(Rng rng, Planet planet)
        {
            int count = rng.NextInt(1, 4);
            var chosen = new HashSet<int>();
            int[] pref = TypeAffinity[(int)planet.Type];
            int guard = 0;
            while (chosen.Count < count && guard++ < 50)
            {
                int res = rng.Chance(700) ? pref[rng.NextInt(0, pref.Length)] : rng.NextInt(0, ResourceCatalog.All.Length);
                if (!chosen.Add(res)) continue;
                long baseRichness = rng.NextInt(20000, 120000);
                planet.Deposits.Add(new Deposit
                {
                    ResourceId = res,
                    Remaining = baseRichness * ResourceCatalog.All[res].RarityPermille / 1000,
                    MaxExtractPerTick = rng.NextInt(5, 21),
                });
                if (rng.Chance(GameConfig.PremiumChancePermille))
                {
                    var dep = planet.Deposits[planet.Deposits.Count - 1];
                    dep.Premium = true;
                    dep.Remaining *= 2;
                }
            }
        }

        private static string UniqueName(Rng rng, HashSet<string> used)
        {
            for (int i = 0; i < 100; i++)
            {
                string n = Syl1[rng.NextInt(0, Syl1.Length)] + Syl2[rng.NextInt(0, Syl2.Length)] + Syl3[rng.NextInt(0, Syl3.Length)];
                if (used.Add(n)) return n;
            }
            string fallback = "Sys" + used.Count;
            used.Add(fallback);
            return fallback;
        }

        private static string Roman(int n) => new[] { "", "I", "II", "III", "IV", "V", "VI" }[n];

        public static int ISqrt(long v)
        {
            if (v <= 0) return 0;
            long x = (long)Math.Sqrt(v);
            while (x * x > v) x--;
            while ((x + 1) * (x + 1) <= v) x++;
            return (int)x;
        }

        public int Distance(int planetA, int planetB)
        {
            if (planetA == planetB) return 0;
            var a = Systems[Planets[planetA].SystemId];
            var b = Systems[Planets[planetB].SystemId];
            if (a.Id == b.Id) return GameConfig.InSystemDistance;
            long dx = a.X - b.X, dy = a.Y - b.Y;
            return Math.Max(1, ISqrt(dx * dx + dy * dy));
        }

        public int TravelTicks(int planetA, int planetB, int speed)
        {
            long t = ((long)Distance(planetA, planetB) * GameConfig.TravelTicksPerDistance + speed - 1) / speed;
            return (int)Math.Max(1, t);
        }

        /// <summary>Empreinte stable (FNV-1a 64 bits) de l'état de l'univers, pour les tests de reproductibilité.</summary>
        public ulong StableHash()
        {
            ulong h = 14695981039346656037UL;
            void Add(long v)
            {
                for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; }
            }
            foreach (var s in Systems) { Add(s.X); Add(s.Y); Add(s.PlanetIds.Count); foreach (char c in s.Name) Add(c); }
            foreach (var p in Planets)
            {
                Add((int)p.Type);
                foreach (var d in p.Deposits) { Add(d.ResourceId); Add(d.Remaining); Add(d.MaxExtractPerTick); Add(d.Premium ? 1 : 0); }
            }
            return h;
        }
    }
}
