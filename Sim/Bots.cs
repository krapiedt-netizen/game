using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    /// <summary>Joueur automatique, appelé une fois par jour de jeu. Sert à l'équilibrage et pourra servir d'assistant ou d'adversaire de référence.</summary>
    public interface IBot
    {
        string Name { get; }
        void Act(GameState g);
    }

    public static class BotTools
    {
        /// <summary>Trésorerie à conserver pour payer le carburant des départs (centimes).</summary>
        public static long FuelReserve(GameState g) => g.Ships.Count * 15_000L;
        /// <summary>Au-delà de ce prix du carburant (en % du prix de base), un bot avisé cesse d'agrandir sa flotte.</summary>
        public const int FuelStressPercent = 170;

        public static int Rate(int rateMilli, int res) => rateMilli * ResourceCatalog.All[res].HardnessPermille / 1000;

        /// <summary>Unités extraites par jour pour un débit en millièmes d'unité par tick, dureté comprise.</summary>
        public static long UnitsPerDay(int rateMilli, int res) => (long)Rate(rateMilli, res) * GameConfig.TicksPerDay / 1000;

        public static long CoalitionTarget => 100_000_000; // 1 000 000 de crédits : seuil de victoire quasi sûr mesuré contre la menace

        public static void SellAll(GameState g)
        {
            for (int x = 0; x < g.Exchanges.Count; x++)
                for (int r = 0; r < g.Inventory.Length; r++) g.SellInventory(r, 0, x);
        }

        public static int HaulUnitsPerDay(GameState g, int planetId, Ship s)
        {
            int round = 2 * g.Universe.TravelTicks(GameState.CapitalId, planetId, s.Speed) + 60;
            return (int)((long)s.CargoCapacity * GameConfig.TicksPerDay / round);
        }

        /// <summary>Revenu quotidien d'un vaisseau qui mine lui-même un gisement (soute, minage, aller-retour).</summary>
        public static long FreeMiningIncomePerDay(GameState g, Ship s, int planetId, int depIndex)
        {
            var d = g.Universe.Planets[planetId].Deposits[depIndex];
            int rate = Math.Max(1, Rate(GameConfig.ShipMiningRateMilli, d.ResourceId));
            long mining = (long)s.CargoCapacity * 1000 / rate;
            long trip = mining + 2 * g.Universe.TravelTicks(GameState.CapitalId, planetId, s.Speed);
            return s.CargoCapacity * g.Exchange.Price(d.ResourceId) * GameConfig.TicksPerDay / trip;
        }

        public static bool BestFreeDeposit(GameState g, Ship s, out int planet, out int dep)
        {
            planet = -1; dep = -1; long best = 0;
            foreach (var p in g.Universe.Planets)
            {
                if (g.AccessError(p.Id) != null) continue;
                for (int i = 0; i < p.Deposits.Count; i++)
                {
                    if (p.Deposits[i].Remaining < s.CargoCapacity) continue;
                    if (g.FreeMiners(p.Id, i, s.Id) >= GameConfig.MaxFreeMinersPerDeposit) continue;
                    long v = FreeMiningIncomePerDay(g, s, p.Id, i);
                    if (v > best) { best = v; planet = p.Id; dep = i; }
                }
            }
            return planet >= 0;
        }

        public static long NewMineCost(GameState g, int planetId, int depIndex)
            => g.ConcessionPrice(planetId, depIndex) + g.Discounted(g.MineCost(planetId, depIndex, 0), planetId);

        /// <summary>Revenu quotidien estimé d'un niveau de mine, après rendement, redevance et impact sur le prix.</summary>
        public static long MineLevelIncome(GameState g, int planetId, int depIndex)
        {
            int res = g.Universe.Planets[planetId].Deposits[depIndex].ResourceId;
            long units = UnitsPerDay(GameConfig.MineRateMilliPerLevel, res) * g.YieldPercent(planetId, depIndex) / 100;
            return units * g.Exchange.Price(res) * (100 - Perks.RoyaltyPercent(g.TierFor(planetId))) / 100 * 85 / 100;
        }

        /// <summary>Vaisseaux de transport nécessaires pour écouler une mine de ce niveau.</summary>
        public static int HaulersNeeded(GameState g, Mine m, Ship sample)
        {
            int res = g.Universe.Planets[m.PlanetId].Deposits[m.DepositIndex].ResourceId;
            long perDay = UnitsPerDay(GameConfig.MineRateMilliPerLevel * Math.Max(1, m.Level), res) * g.YieldPercent(m.PlanetId, m.DepositIndex) / 100;
            int cap = Math.Max(1, HaulUnitsPerDay(g, m.PlanetId, sample));
            return (int)Math.Max(1, (perDay + cap - 1) / cap);
        }

        /// <summary>Un transporteur par mine construite (ratio 1:1), les autres vaisseaux minent librement.</summary>
        public static void AssignOneToOne(GameState g)
        {
            var built = g.Mines.FindAll(m => m.IsBuilt && g.AccessError(m.PlanetId) == null);
            int k = 0;
            foreach (var ship in g.Ships)
            {
                if (ship.Role != ShipRole.Logistics) continue; // les cargos de négoce sont pilotés par le joueur
                if (k < built.Count) { if (ship.Auto != AutoMode.Haul || ship.AutoMineId != built[k].Id) g.SetAutoHaul(ship.Id, built[k].Id); }
                else AssignFree(g, ship);
                k++;
            }
        }

        public static void AssignFree(GameState g, Ship ship)
        {
            if (ship.Auto == AutoMode.Mine && g.AccessError(ship.AutoPlanetId) == null
                && g.Universe.Planets[ship.AutoPlanetId].Deposits[ship.AutoDepositIndex].Remaining > ship.CargoCapacity
                && g.FreeMiners(ship.AutoPlanetId, ship.AutoDepositIndex, ship.Id) < GameConfig.MaxFreeMinersPerDeposit) return;
            if (BestFreeDeposit(g, ship, out int p, out int d)) g.SetAutoMine(ship.Id, p, d);
        }

        /// <summary>Un jour sur cinq, une fois la menace annoncée proche, verse une part des crédits à la coalition jusqu'à la cible.</summary>
        public static void FundCoalition(GameState g, int leadDays, int percent, long target)
        {
            if (!g.ScenarioEnabled || g.Day < g.ThreatArrivalDay - leadDays || g.Day % 5 != 0) return;
            long left = target - g.FundedCoalition;
            if (left <= 0) return;
            long amount = Math.Min(left, g.Credits * percent / 100);
            if (amount > 100_000) g.FundCoalition(amount);
        }
    }

    /// <summary>Bot idiot : achète des vaisseaux, mine au hasard sans se soucier de la distance ni des prix, vend tout immédiatement, ignore la menace.</summary>
    public sealed class DumbBot : IBot
    {
        private readonly Rng rng;
        public DumbBot(ulong seed) { rng = new Rng(seed ^ 0xD00DUL); }
        public string Name => "Idiot";

        public void Act(GameState g)
        {
            BotTools.SellAll(g);
            if (g.Ships.Count < 4 && g.Credits - BotTools.FuelReserve(g) > GameConfig.ShipPrice + 200_000) g.BuyShip();
            foreach (var s in g.Ships)
            {
                if (s.Auto == AutoMode.Mine && g.AccessError(s.AutoPlanetId) == null && g.FreeMiners(s.AutoPlanetId, s.AutoDepositIndex, s.Id) < GameConfig.MaxFreeMinersPerDeposit) continue;
                for (int tries = 0; tries < 20; tries++)
                {
                    int p = rng.NextInt(0, g.Universe.Planets.Count);
                    if (g.AccessError(p) != null) continue;
                    int d = rng.NextInt(0, g.Universe.Planets[p].Deposits.Count);
                    if (g.FreeMiners(p, d, s.Id) >= GameConfig.MaxFreeMinersPerDeposit) continue;
                    g.SetAutoMine(s.Id, p, d);
                    break;
                }
            }
        }
    }

    /// <summary>Bot moyen : construit quelques mines sur les gisements les plus riches, un transporteur par mine, finance la coalition par règle fixe.</summary>
    public sealed class AverageBot : IBot
    {
        public string Name => "Moyen";

        public void Act(GameState g)
        {
            BotTools.SellAll(g);
            if (g.Mines.Count < 4)
            {
                int bp = -1, bd = -1; long bv = 0;
                foreach (var p in g.Universe.Planets)
                    for (int i = 0; i < p.Deposits.Count; i++)
                    {
                        if (g.ConcessionError(p.Id, i) != null) continue;
                        long v = p.Deposits[i].Remaining * g.Exchange.Price(p.Deposits[i].ResourceId) / (1 + g.Universe.Distance(GameState.CapitalId, p.Id));
                        if (BotTools.NewMineCost(g, p.Id, i) < g.Credits - BotTools.FuelReserve(g) && v > bv) { bv = v; bp = p.Id; bd = i; }
                    }
                if (bp >= 0 && g.BuyConcession(bp, bd) == null) { }
            }
            for (int i = 0; i < g.Mines.Count; i++)
            {
                var m = g.Mines[i];
                if (m.Level == 0 && g.AccessError(m.PlanetId) == null) g.UpgradeMine(i);
                else if (m.IsBuilt && m.Level < 2 && g.Credits - BotTools.FuelReserve(g) > 3 * g.UpgradeCostOf(m)) g.UpgradeMine(i);
            }
            int built = g.Mines.FindAll(m => m.IsBuilt).Count;
            if (g.Ships.Count < 1 + built && g.Credits - BotTools.FuelReserve(g) > 2 * GameConfig.ShipPrice) g.BuyShip();
            BotTools.AssignOneToOne(g);
            BotTools.FundCoalition(g, 10, 25, 30_000_000);
        }
    }

    /// <summary>
    /// Bot intelligent : chaque jour, compare le délai de remboursement de tous les investissements (nouvelle mine avec son transport,
    /// niveau de mine, vaisseau, soute) et prend le meilleur ; vend sur ordres limites pour éviter de saturer la bourse ;
    /// cesse d'investir quand le délai dépasse le temps restant ; préserve de quoi financer la coalition avant l'arrivée de la menace.
    /// </summary>
    public enum BotFocus { Economic, Political, Separatist }

    public sealed class SmartBot : IBot
    {
        private readonly BotFocus focus;
        private bool political => focus == BotFocus.Political;
        private int ally = -1;

        /// <param name="focus">Économique : aucune dépense politique. Politique : soutient une alliance jusqu'aux paliers Ami puis Allié. Séparatiste : finance les mouvements séparatistes dont le coût de victoire est raisonnable.</param>
        public SmartBot(BotFocus focus = BotFocus.Economic) { this.focus = focus; }

        public string Name => focus == BotFocus.Political ? "Intelligent politique" : focus == BotFocus.Separatist ? "Intelligent séparatiste" : "Intelligent";

        public void Act(GameState g)
        {
            long daysLeft = GameConfig.GameDays - g.Day;
            // Ventes : ordres limites à 92 % du prix de base, liquidation dans les derniers jours.
            if (daysLeft <= 6) BotTools.SellAll(g);
            else
                for (int r = 0; r < g.Inventory.Length; r++)
                    g.AddSellOrder(r, g.Exchange.Entries[r].BasePrice * 92 / 100, 0);

            // Coalition en priorité à l'approche de la menace.
            BotTools.FundCoalition(g, 25, 60, BotTools.CoalitionTarget);

            bool reserve = g.ScenarioEnabled && g.Day >= g.ThreatArrivalDay - 25 && g.FundedCoalition < BotTools.CoalitionTarget;
            if (!reserve)
            {
                if (political) Politics(g);
                if (focus == BotFocus.Separatist) Separatism(g);
                for (int i = 0; i < 6; i++) if (!InvestOnce(g, daysLeft)) break;
            }

            Assign(g);
        }

        /// <summary>Choisit l'alliance qui tient le plus de planètes, puis la soutient jusqu'au palier visé (Ami, puis Allié après le jour 100).</summary>
        private void Politics(GameState g)
        {
            if (ally < 0 || !g.Alliances[ally].Alive)
            {
                if (g.Day < 5) return;
                int best = -1, bestCount = -1;
                foreach (var a in g.Alliances)
                {
                    if (!a.Alive) continue;
                    int n = g.Universe.Planets.FindAll(p => p.OwnerId == a.Id).Count;
                    if (n > bestCount) { bestCount = n; best = a.Id; }
                }
                ally = best;
                if (ally < 0) return;
            }
            var al = g.Alliances[ally];
            int target = g.Day < 100 ? 260 : 620;
            if (al.Reputation >= target) return;
            long needed = (long)target * target * 100 - al.CumulativeInvested; // cumul de crédits (centimes) correspondant à la réputation visée
            long amount = Math.Min(needed, g.Credits * 35 / 100);
            if (g.Credits >= 3_000_000 && amount >= 200_000) g.Invest(ally, amount);
        }

        /// <summary>
        /// Finance un mouvement séparatiste si le montant nécessaire pour dépasser la garnison de 15 % reste sous 12 % des crédits,
        /// et si la planète vaut le coup (gisement premium ou revenu important).
        /// </summary>
        private void Separatism(GameState g)
        {
            foreach (var mv in g.Movements)
            {
                if (mv.Resolved) continue;
                var planet = g.Universe.Planets[mv.PlanetId];
                bool worth = planet.Deposits.Exists(d => d.Remaining > 20000 && (d.Premium || ResourceCatalog.All[d.ResourceId].BasePrice >= 2400));
                if (!worth) continue;
                long need = (long)(planet.Garrison * 115 / 100) - mv.Strength + 1;
                if (need <= 0) continue;
                long perRoot = (need + GameConfig.SeparatistFundFactor - 1) / GameConfig.SeparatistFundFactor;
                long needCents = perRoot * perRoot * 100;
                long already = mv.FundedCents;
                long amount = needCents - already;
                if (amount <= 0 || amount > g.Credits * 12 / 100) continue;
                g.FundSeparatists(mv.PlanetId, amount);
            }
        }

        private bool InvestOnce(GameState g, long daysLeft)
        {
            var sample = g.Ships[0];
            double bestPayback = double.MaxValue; int kind = -1, bp = -1, bd = -1, bm = -1;
            long bestCost = 0;
            long extraCostForHaul(int planet, long perDay) => perDay <= 0 ? 0 : GameConfig.ShipPrice * perDay / Math.Max(1, BotTools.HaulUnitsPerDay(g, planet, sample));

            foreach (var p in g.Universe.Planets)
            {
                for (int i = 0; i < p.Deposits.Count; i++)
                {
                    if (p.Deposits[i].Remaining < 3000 || g.ConcessionError(p.Id, i) != null) continue;
                    int res = p.Deposits[i].ResourceId;
                    long cost = BotTools.NewMineCost(g, p.Id, i) + extraCostForHaul(p.Id, BotTools.UnitsPerDay(GameConfig.MineRateMilliPerLevel, res) * g.YieldPercent(p.Id, i) / 100);
                    long income = BotTools.MineLevelIncome(g, p.Id, i);
                    if (income <= 0) continue;
                    double pay = (double)cost / income;
                    if (pay < bestPayback) { bestPayback = pay; kind = 0; bp = p.Id; bd = i; bestCost = cost; }
                }
            }
            for (int mi = 0; mi < g.Mines.Count; mi++)
            {
                var m = g.Mines[mi];
                if (m.Level == 0 && g.AccessError(m.PlanetId) == null)
                {
                    long cost = g.Discounted(g.UpgradeCostOf(m), m.PlanetId);
                    long income = BotTools.MineLevelIncome(g, m.PlanetId, m.DepositIndex);
                    double pay = (double)cost / Math.Max(1, income);
                    if (pay < bestPayback) { bestPayback = pay; kind = 1; bm = mi; bestCost = cost; }
                }
                else if (m.IsBuilt && m.Level < GameConfig.MineMaxLevel && g.AccessError(m.PlanetId) == null
                    && g.Universe.Planets[m.PlanetId].Deposits[m.DepositIndex].Remaining > 3000L * m.Level)
                {
                    long cost = g.Discounted(g.UpgradeCostOf(m), m.PlanetId)
                        + extraCostForHaul(m.PlanetId, BotTools.UnitsPerDay(GameConfig.MineRateMilliPerLevel, g.Universe.Planets[m.PlanetId].Deposits[m.DepositIndex].ResourceId) * g.YieldPercent(m.PlanetId, m.DepositIndex) / 100);
                    long income = BotTools.MineLevelIncome(g, m.PlanetId, m.DepositIndex);
                    double pay = (double)cost / Math.Max(1, income);
                    if (pay < bestPayback) { bestPayback = pay; kind = 1; bm = mi; bestCost = cost; }
                }
            }
            // Vaisseau de plus : seulement si la logistique est en retard, ou pour miner librement s'il n'y a pas mieux.
            int needed = 0;
            foreach (var m in g.Mines) if (m.IsBuilt || m.Level > 0) needed += BotTools.HaulersNeeded(g, m, sample);
            if (g.Ships.Count < needed && g.Credits - BotTools.FuelReserve(g) >= GameConfig.ShipPrice && g.FuelPricePercent() <= BotTools.FuelStressPercent)
            {
                // Livrer une mine existante rapporte son revenu entier : priorité forte.
                bestPayback = Math.Min(bestPayback, 1.0); kind = 2; bestCost = GameConfig.ShipPrice;
            }
            else if (g.FuelPricePercent() <= BotTools.FuelStressPercent && BotTools.BestFreeDeposit(g, sample, out int fp, out int fd))
            {
                long income = BotTools.FreeMiningIncomePerDay(g, sample, fp, fd);
                double pay = (double)GameConfig.ShipPrice / Math.Max(1, income);
                if (pay < bestPayback) { bestPayback = pay; kind = 2; bestCost = GameConfig.ShipPrice; }
            }

            if (kind < 0 || bestPayback > daysLeft * 0.5 || bestCost > g.Credits - BotTools.FuelReserve(g)) return false;
            switch (kind)
            {
                case 0: return g.BuyConcession(bp, bd) == null && g.UpgradeMine(g.Mines.Count - 1) == null;
                case 1: return g.UpgradeMine(bm) == null;
                default: return g.BuyShip() == null;
            }
        }

        private void Assign(GameState g)
        {
            var sample = g.Ships[0];
            var built = g.Mines.FindAll(m => m.IsBuilt && g.AccessError(m.PlanetId) == null);
            var assigned = new Dictionary<int, int>();
            foreach (var m in built) assigned[m.Id] = 0;
            foreach (var s in g.Ships)
                if (s.Auto == AutoMode.Haul && assigned.ContainsKey(s.AutoMineId)) assigned[s.AutoMineId]++;
            foreach (var s in g.Ships)
            {
                if (s.Auto == AutoMode.Haul && assigned.ContainsKey(s.AutoMineId)) continue;
                Mine target = null; int bestDeficit = 0;
                foreach (var m in built)
                {
                    int deficit = BotTools.HaulersNeeded(g, m, sample) - assigned[m.Id];
                    if (deficit > bestDeficit) { bestDeficit = deficit; target = m; }
                }
                if (target != null) { g.SetAutoHaul(s.Id, target.Id); assigned[target.Id]++; }
                else BotTools.AssignFree(g, s);
            }
        }
    }
}
