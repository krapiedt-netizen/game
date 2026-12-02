using System;

namespace SpaceTrader.Sim
{
    public sealed partial class GameState
    {
        /// <summary>
        /// Vie des capitales : alerte quand la garnison faiblit, chute si la planète change de main ou est détruite,
        /// puis désignation d'une nouvelle capitale (et d'une nouvelle bourse) après un délai.
        /// </summary>
        private void DailyCapitals()
        {
            for (int x = 1; x < Exchanges.Count; x++)
            {
                var a = Alliances[x - 1];
                int cp = ExchangePlanets[x];
                if (cp >= 0)
                {
                    var pl = Universe.Planets[cp];
                    if (pl.Destroyed || pl.OwnerId != a.Id) { CapitalFalls(x, pl); continue; }
                    bool weak = pl.Garrison * 100 < MaxGarrison(pl) * GameConfig.CapitalAlertPercent;
                    if (weak && !a.CapitalAlerted) AddLog($"ALERTE : la capitale de {a.Name}, {pl.Name}, est sur le point de tomber");
                    a.CapitalAlerted = weak;
                }
                else if (a.CapitalVacantSince >= 0 && Tick - a.CapitalVacantSince >= (long)GameConfig.CapitalRelocationDays * GameConfig.TicksPerDay)
                    RelocateCapital(x);
            }
        }

        private void CapitalFalls(int x, Planet pl)
        {
            var a = Alliances[x - 1];
            ExchangePlanets[x] = -1;
            a.CapitalPlanetId = -1;
            a.CapitalVacantSince = Tick;
            a.CapitalAlerted = false;
            long lost = 0;
            var inv = Inventories[x];
            for (int r = 0; r < inv.Length; r++)
            {
                long l = inv[r] * GameConfig.CapitalFallStockLossPercent / 100;
                inv[r] -= l; lost += l;
            }
            TotalDestroyed += lost;
            foreach (var s in Ships)
                if (s.State == ShipState.Docked && s.LocationPlanetId == pl.Id) s.LocationPlanetId = CapitalId;
            AddLog($"{pl.Name}, capitale de {a.Name}, tombe : sa bourse ferme" + (lost > 0 ? $" ({lost} unités de votre stock perdues)" : ""));
        }

        private void RelocateCapital(int x)
        {
            var a = Alliances[x - 1];
            Planet best = null;
            foreach (var p in Universe.Planets)
                if (p.OwnerId == a.Id && !p.Destroyed && p.Id != CapitalId && (best == null || p.Garrison > best.Garrison)) best = p;
            if (best == null) return; // alliance sans planète : reste sans capitale
            a.CapitalPlanetId = best.Id;
            a.CapitalVacantSince = -1;
            ExchangePlanets[x] = best.Id;
            Exchanges[x] = BuildMarket(x, "@" + (Tick / GameConfig.TicksPerDay));
            AddLog($"{a.Name} installe sa nouvelle capitale sur {best.Name}");
        }
    }
}
