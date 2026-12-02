using System;
using System.Collections.Generic;
using System.Linq;
using SpaceTrader.Sim;

namespace SpaceTrader.Web.Services
{
    public sealed class AdviceAction
    {
        public string Label;
        public Func<string> Run; // renvoie une erreur éventuelle
    }

    public sealed class Advice
    {
        public string Title, Text;
        public bool Urgent;            // demande une décision : le jeu se met en pause
        public string Key;             // identifie le conseil pour ne l'annoncer qu'une fois
        public List<AdviceAction> Actions = new List<AdviceAction>();
    }

    /// <summary>
    /// Conseiller : lit l'état de la partie et dit au joueur quoi faire maintenant et pourquoi,
    /// avec une action en un geste. Mêmes estimations que les bots (BotTools).
    /// </summary>
    public static class Advisor
    {
        public sealed class Option { public int Planet, Deposit; public long CostCents, PerDayCents; public double PaybackDays; public int Resource; }

        /// <summary>Gisements où un vaisseau libre rapporte le plus, après coût du carburant.</summary>
        public static List<Option> FreeMiningOptions(GameState g, Ship ship, int max)
        {
            var list = new List<Option>();
            foreach (var p in g.Universe.Planets)
            {
                if (g.AccessError(p.Id) != null || p.Destroyed) continue;
                for (int i = 0; i < p.Deposits.Count; i++)
                {
                    if (p.Deposits[i].Remaining < ship.CargoCapacity) continue;
                    if (g.FreeMiners(p.Id, i, ship.Id) >= GameConfig.MaxFreeMinersPerDeposit) continue;
                    long gross = BotTools.FreeMiningIncomePerDay(g, ship, p.Id, i);
                    long fuel = FuelPerDay(g, ship, p.Id, i);
                    long net = gross - fuel;
                    if (net > 0) list.Add(new Option { Planet = p.Id, Deposit = i, PerDayCents = net, Resource = p.Deposits[i].ResourceId });
                }
            }
            return list.OrderByDescending(o => o.PerDayCents).Take(max).ToList();
        }

        private static long FuelPerDay(GameState g, Ship s, int planet, int dep)
        {
            var d = g.Universe.Planets[planet].Deposits[dep];
            int rate = Math.Max(1, BotTools.Rate(GameConfig.ShipMiningRateMilli, d.ResourceId));
            long mining = (long)s.CargoCapacity * 1000 / rate;
            int travel = g.Universe.TravelTicks(GameState.CapitalId, planet, s.Speed);
            long trip = mining + 2L * travel;
            long fuelCost = g.FuelNeeded(s, 2 * travel) * g.Exchange.Price(ResourceCatalog.FuelId);
            return fuelCost * GameConfig.TicksPerDay / Math.Max(1, trip);
        }

        /// <summary>Mines abordables, classées par délai de remboursement.</summary>
        public static List<Option> MineOptions(GameState g, long budgetCents, int max)
        {
            var list = new List<Option>();
            foreach (var p in g.Universe.Planets)
            {
                if (g.AccessError(p.Id) != null || p.Destroyed) continue;
                for (int i = 0; i < p.Deposits.Count; i++)
                {
                    if (g.Mines.Exists(m => m.PlanetId == p.Id && m.DepositIndex == i)) continue;
                    if (g.ConcessionError(p.Id, i) != null) continue;
                    long cost = BotTools.NewMineCost(g, p.Id, i);
                    long perDay = BotTools.MineLevelIncome(g, p.Id, i);
                    if (perDay <= 0) continue;
                    list.Add(new Option { Planet = p.Id, Deposit = i, CostCents = cost, PerDayCents = perDay, PaybackDays = (double)cost / perDay, Resource = p.Deposits[i].ResourceId });
                }
            }
            return list.Where(o => o.CostCents <= budgetCents).OrderBy(o => o.PaybackDays).Take(max).ToList();
        }

        public static string Where(GameState g, Option o) => g.Universe.Planets[o.Planet].Name + ", " + ResourceCatalog.All[o.Resource].Name;

        public static List<Advice> Compute(GameHost host)
        {
            var g = host.G; var list = new List<Advice>();
            if (g == null || g.Outcome != GameOutcome.Ongoing) return list;

            // 1. Vaisseau sans mission
            var idle = g.Ships.Find(s => s.State == ShipState.Docked && s.Auto == AutoMode.None);
            if (idle != null)
            {
                var a = new Advice { Key = "idle", Urgent = true, Title = idle.Name + " attend une mission",
                    Text = "Un vaisseau au dock ne rapporte rien. Il extrait lui-même un minerai, le rapporte au port franc et vous le vendez. Voici les meilleurs gisements (revenu net estimé, carburant déduit) :" };
                foreach (var o in FreeMiningOptions(g, idle, 3))
                {
                    var op = o; int sid = idle.Id;
                    a.Actions.Add(new AdviceAction { Label = $"{Where(g, op)} : ~{Fmt.Money(op.PerDayCents)} par jour", Run = () => g.SetAutoMine(sid, op.Planet, op.Deposit) });
                }
                if (a.Actions.Count > 0) list.Add(a);
            }

            // 2. Marchandises en stock non vendues
            long stockValue = g.InventoryValue();
            if (stockValue > 0 && !host.AutoSell)
            {
                var a = new Advice { Key = "sell", Title = "Marchandises à vendre : " + Fmt.Money(stockValue),
                    Text = "Votre cargaison livrée attend au port. Vous la vendez au prix du marché, qui baisse à chaque unité vendue. Patienter peut donner un meilleur prix." };
                a.Actions.Add(new AdviceAction { Label = "Tout vendre", Run = () => { BotTools.SellAll(g); return null; } });
                list.Add(a);
            }

            // 3. Première mine / nouvelle mine abordable
            long reserve = BotTools.FuelReserve(g);
            var mines = MineOptions(g, g.Credits - reserve, 2);
            if (mines.Count > 0 && (g.Mines.Count == 0 || g.Credits > 2 * mines[0].CostCents))
            {
                var best = mines[0];
                var a = new Advice { Key = "mine" + g.Mines.Count, Urgent = g.Mines.Count == 0, Title = g.Mines.Count == 0 ? "Votre première mine" : "Une nouvelle mine est abordable",
                    Text = "Une mine produit toute seule dans un entrepôt, mais il faut un vaisseau transporteur pour amener sa production à la bourse. Rentabilisée en " + Fmt.Dec(best.PaybackDays) + " jours." };
                foreach (var o in mines)
                {
                    var op = o;
                    a.Actions.Add(new AdviceAction { Label = $"{Where(g, op)} : {Fmt.Money(op.CostCents)} (~{Fmt.Money(op.PerDayCents)} par jour)", Run = () => { string e = g.BuyConcession(op.Planet, op.Deposit); return e ?? g.UpgradeMine(g.Mines.Count - 1); } });
                }
                list.Add(a);
            }

            // 4. Mine sans transporteur
            var orphan = g.Mines.Find(m => m.IsBuilt && !g.Ships.Exists(s => s.Auto == AutoMode.Haul && s.AutoMineId == m.Id));
            if (orphan != null)
            {
                var p = g.Universe.Planets[orphan.PlanetId];
                var free = g.Ships.Find(s => s.Auto == AutoMode.None && s.State == ShipState.Docked) ?? g.Ships.Find(s => s.Auto == AutoMode.Mine);
                var a = new Advice { Key = "haul" + orphan.Id, Title = "Mine de " + p.Name + " sans transporteur",
                    Text = $"Son entrepôt contient {orphan.Warehouse} unités et se remplit. Sans transporteur, la production s'arrête quand il est plein." };
                if (free != null) { int sid = free.Id, mid = orphan.Id; a.Actions.Add(new AdviceAction { Label = "Affecter " + free.Name + " comme transporteur", Run = () => g.SetAutoHaul(sid, mid) }); }
                if (g.Credits >= GameConfig.ShipPrice + reserve) { int mid = orphan.Id; a.Actions.Add(new AdviceAction { Label = "Acheter un vaisseau transporteur : " + Fmt.Money(GameConfig.ShipPrice), Run = () => { string e = g.BuyShip(); return e ?? g.SetAutoHaul(g.Ships.Count - 1, mid); } }); }
                if (a.Actions.Count > 0) list.Add(a);
            }

            // 5. Carburant
            if (g.FuelPricePercent() > 150 || g.IsRationed(0))
                list.Add(new Advice { Key = "fuel", Title = g.IsRationed(0) ? "Rationnement du carburant" : "Carburant cher",
                    Text = $"Le carburant coûte {g.FuelPricePercent()} % de son prix de base. Chaque départ en consomme : agrandir la flotte devient moins rentable, les améliorations de vitesse économisent du carburant." });

            // 6. Automatisation, une fois le principe compris
            if (g.Day >= 12 && (!host.AutoSell || !host.AutoLogistics) && g.Ships.Count >= 2)
            {
                var a = new Advice { Key = "auto", Title = "Automatiser pour aller plus vite",
                    Text = "Vous maîtrisez la boucle. Les assistants vendent à un prix plancher et réaffectent les vaisseaux chaque jour, ce qui permet d'accélérer le temps." };
                if (!host.AutoSell) a.Actions.Add(new AdviceAction { Label = "Activer la vente automatique", Run = () => { host.AutoSell = true; host.AutoSellOrders(); return null; } });
                if (!host.AutoLogistics) a.Actions.Add(new AdviceAction { Label = "Activer la logistique automatique", Run = () => { host.AutoLogistics = true; BotTools.AssignOneToOne(g); return null; } });
                list.Add(a);
            }

            // 7. Menace
            if (g.ScenarioEnabled)
            {
                long left = g.ThreatArrivalDay - g.Day;
                if (!g.ThreatArrived && left <= 45 && g.FundedCoalition < BotTools.CoalitionTarget / 2)
                    list.Add(new Advice { Key = "threat", Urgent = left <= 20, Title = $"Menace dans {Math.Max(0, left)} jours",
                        Text = "Pour gagner, la coalition des alliances doit être financée avant l'arrivée de la menace. Visez environ " + Fmt.Money(BotTools.CoalitionTarget) + ", onglet Plus.",
                        Actions = { new AdviceAction { Label = "Financer 100 k cr", Run = () => g.FundCoalition(10_000_000) } } });
            }

            if (list.Count == 0)
                list.Add(new Advice { Key = "wait", Title = "Rien d'urgent", Text = "Vos vaisseaux travaillent. Accélérez le temps, ou regardez Alliances : investir donne des remises, des redevances plus basses et de la protection." });
            return list;
        }
    }
}
