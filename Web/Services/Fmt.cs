using System;
using System.Globalization;
using SpaceTrader.Sim;

namespace SpaceTrader.Web.Services
{
    public static class Fmt
    {
        private static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture).Replace('.', ',');

        /// <summary>Centimes vers crédits lisibles.</summary>
        public static string Money(long cents)
        {
            double c = cents / 100.0, a = Math.Abs(c);
            string s;
            if (a >= 1e9) s = N(c / 1e9, "0.##") + " G";
            else if (a >= 1e6) s = N(c / 1e6, "0.##") + " M";
            else if (a >= 1e4) s = N(c / 1e3, "0.#") + " k";
            else s = N(c, "0");
            return s + " cr";
        }

        public static string Price(long cents) => N(cents / 100.0, "0.00");
        public static string Num(long v) => v.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');
        public static string Dec(double v, string f = "0.#") => N(v, f);

        public static string Duration(long ticks)
        {
            long d = ticks / GameConfig.TicksPerDay;
            if (d >= 1) return d + " j";
            long h = ticks / 60;
            return h >= 1 ? h + " h" : ticks + " min";
        }
    }

    public static class Names
    {
        private static readonly string[] AllianceColors = { "#4a90f2", "#f2584c", "#59d96e", "#f2cc40", "#bf73f2" };

        public static string Owner(GameState g, int id)
            => id == GameConfig.ThreatOwnerId ? (g.ThreatType == ThreatKind.Replicators ? "Réplicateurs" : "Envahisseurs")
             : id < 0 ? "Neutre" : g.Alliances[id].Name;

        public static string OwnerColor(int id)
            => id == GameConfig.ThreatOwnerId ? "#d933d9" : id < 0 ? "#9a9aa6" : AllianceColors[id % AllianceColors.Length];

        public static string Tier(RepTier t)
        {
            switch (t)
            {
                case RepTier.Hostile: return "Hostile";
                case RepTier.Wary: return "Méfiant";
                case RepTier.Neutral: return "Neutre";
                case RepTier.Friendly: return "Ami";
                default: return "Allié";
            }
        }

        public static string ExchangeName(GameState g, int x)
            => x == 0 ? "Port franc" : g.ExchangePlanets[x] < 0 ? g.Alliances[x - 1].Name + " (sans capitale)" : g.Universe.Planets[g.ExchangePlanets[x]].Name;

        public static string Resource(int id) => id == ResourceCatalog.FuelId ? ResourceCatalog.Fuel.Name : ResourceCatalog.All[id].Name;
    }
}
