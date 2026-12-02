using System;

namespace SpaceTrader.Sim
{
    /// <summary>
    /// Pirates : risque économique pur, sans combat pour le joueur. Un raid vole une part de la cargaison
    /// d'un vaisseau ou de l'entrepôt d'une mine. Le joueur réduit le risque en payant une escorte ou une sécurité
    /// (coût et entretien) et en se rapprochant d'alliances puissantes qui patrouillent leurs planètes.
    /// Le risque croît avec la fortune du joueur, ce qui sert de contrepoids à la richesse.
    /// </summary>
    public sealed partial class GameState
    {
        private void InitPirates()
        {
            foreach (var p in Universe.Planets)
                p.BaseDangerPpm = PirateRng.NextInt(GameConfig.DangerMinPpm, GameConfig.DangerMaxPpm + 1);
        }

        /// <summary>Probabilité de raid par tick (ppm) au niveau de sécurité donné.</summary>
        public int DangerPpm(int planetId, int securityLevel)
        {
            var p = Universe.Planets[planetId];
            long d = (long)p.BaseDangerPpm * GameConfig.TypeDangerPercent[(int)p.Type] / 100;

            long wealthPct = Math.Min(GameConfig.WealthDangerMaxPercent, Math.Max(0, Credits) / 100 / GameConfig.WealthDangerStepCredits);
            d = d * (100 + wealthPct) / 100;

            if (IsContested(p)) d = d * (100 + GameConfig.WarDangerPercent) / 100;

            if (p.OwnerId >= 0)
            {
                int patrol = Math.Min(40, Universe.ISqrt(Alliances[p.OwnerId].Power) / 10);
                var tier = TierFor(planetId);
                if (tier == RepTier.Friendly) patrol += 10;
                else if (tier == RepTier.Allied) patrol += 20;
                d = d * (100 - Math.Min(60, patrol)) / 100;
            }

            int lvl = Math.Min(securityLevel, GameConfig.MaxSecurityLevel);
            d = d * (100 - lvl * GameConfig.SecurityReductionPercent) / 100;
            return (int)d;
        }

        private void CheckShipRaid(Ship s)
        {
            if (s.State == ShipState.Docked) return;
            int planet = s.TargetPlanetId; // les raids ont lieu près du site d'extraction
            int ppm = DangerPpm(planet, s.EscortLevel);
            if (PirateRng.NextInt(0, 1_000_000) >= ppm) return;

            int pct = Math.Max(10, PirateRng.NextInt(25, 76) - 10 * s.EscortLevel);
            if (s.CargoQty > 0)
            {
                int stolen = Math.Max(1, s.CargoQty * pct / 100);
                s.CargoQty -= stolen;
                TotalStolen += stolen;
                AddLog($"Pirates : {s.Name} perd {stolen} unités près de {Universe.Planets[planet].Name}");
            }
            else
            {
                int delay = PirateRng.NextInt(30, 91);
                s.TicksRemaining += delay;
                AddLog($"Pirates : {s.Name} retardé de {delay} ticks près de {Universe.Planets[planet].Name}");
            }
        }

        private void DailyMineRaids()
        {
            foreach (var m in Mines)
            {
                if (!m.IsBuilt || m.Warehouse == 0) continue;
                int permille = DangerPpm(m.PlanetId, m.SecurityLevel) / GameConfig.MineRaidDivisor;
                if (!PirateRng.Chance(permille)) continue;
                int pct = Math.Max(10, PirateRng.NextInt(20, 61) - 10 * m.SecurityLevel);
                int stolen = Math.Max(1, m.Warehouse * pct / 100);
                m.Warehouse -= stolen;
                TotalStolen += stolen;
                AddLog($"Pirates : la mine de {Universe.Planets[m.PlanetId].Name} perd {stolen} unités");
            }
        }

        public long SecurityCost(int currentLevel) => GameConfig.SecurityBaseCost * (currentLevel + 1);

        public string BuyEscort(int shipId)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var s = Ships[shipId];
            if (s.State != ShipState.Docked) return "Vaisseau indisponible";
            if (s.EscortLevel >= GameConfig.MaxSecurityLevel) return "Niveau maximal";
            long cost = SecurityCost(s.EscortLevel);
            if (Credits < cost) return "Crédits insuffisants";
            Credits -= cost;
            s.EscortLevel++;
            return null;
        }

        public string BuySecurity(int mineId)
        {
            if (mineId < 0 || mineId >= Mines.Count) return "Mine inconnue";
            var m = Mines[mineId];
            if (m.SecurityLevel >= GameConfig.MaxSecurityLevel) return "Niveau maximal";
            long cost = SecurityCost(m.SecurityLevel);
            if (Credits < cost) return "Crédits insuffisants";
            Credits -= cost;
            m.SecurityLevel++;
            return null;
        }
    }
}
