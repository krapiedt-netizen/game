using System;

namespace SpaceTrader.Sim
{
    /// <summary>
    /// Générateur pseudo-aléatoire déterministe (xoshiro256**), identique sur toutes les plateformes.
    /// À utiliser à la place de System.Random et UnityEngine.Random.
    /// </summary>
    public sealed class Rng
    {
        private ulong s0, s1, s2, s3;

        public Rng(ulong seed)
        {
            ulong x = seed;
            s0 = SplitMix(ref x);
            s1 = SplitMix(ref x);
            s2 = SplitMix(ref x);
            s3 = SplitMix(ref x);
        }

        /// <summary>Crée un flux indépendant à partir de la seed maître et d'un nom de flux.</summary>
        public static Rng Derive(ulong masterSeed, string stream)
        {
            ulong h = 14695981039346656037UL;
            foreach (char c in stream)
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            ulong x = masterSeed ^ h;
            return new Rng(SplitMix(ref x));
        }

        private static ulong SplitMix(ref ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            ulong z = x;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static ulong Rotl(ulong v, int k) => (v << k) | (v >> (64 - k));

        public ulong NextULong()
        {
            ulong result = Rotl(s1 * 5, 7) * 9;
            ulong t = s1 << 17;
            s2 ^= s0;
            s3 ^= s1;
            s1 ^= s2;
            s0 ^= s3;
            s2 ^= t;
            s3 = Rotl(s3, 45);
            return result;
        }

        /// <summary>Entier dans [minInclusive, maxExclusive[ (rejet pour éviter le biais).</summary>
        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
                throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            ulong range = (ulong)((long)maxExclusive - minInclusive);
            ulong limit = ulong.MaxValue - (ulong.MaxValue % range);
            ulong r;
            do { r = NextULong(); } while (r >= limit);
            return (int)((long)(r % range) + minInclusive);
        }

        /// <summary>Vrai avec une probabilité de permille/1000.</summary>
        public bool Chance(int permille) => NextInt(0, 1000) < permille;

        public ulong[] GetState() => new[] { s0, s1, s2, s3 };

        public void SetState(ulong[] s)
        {
            if (s == null || s.Length != 4) throw new ArgumentException("state");
            s0 = s[0]; s1 = s[1]; s2 = s[2]; s3 = s[3];
        }
    }
}
