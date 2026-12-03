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

        public static long MineTotalCost(GameState g, int planet, int dep) => BotTools.NewMineCost(g, planet, dep) + GameConfig.ShipPrice;

        public static List<Advice> Compute(GameHost host)
        {
            var g = host.G; var list = new List<Advice>();
            if (g == null || g.Outcome != GameOutcome.Ongoing) return list;

            // 1. Cargo au dock : meilleures occasions d'arbitrage
            foreach (var idle in g.Ships.Where(s => s.Role == ShipRole.Trade && s.State == ShipState.Docked && s.DockCooldown == 0))
            {
                var ops = TradeTools.Opportunities(g, idle.Id).Take(3).ToList();
                bool first = g.TradeTrips == 0 && g.Day <= 2;
                var a = new Advice { Key = "idle" + idle.Id, Urgent = first, Title = idle.Name + " est au dock",
                    Text = "Achetez ici une ressource bon marché, à hauteur de votre soute, et vendez-la sur la bourse où elle est plus chère. Estimation nette de frais, glissement et carburant :" };
                foreach (var o in ops)
                {
                    var op = o; int sid = idle.Id;
                    a.Actions.Add(new AdviceAction { Label = $"{ResourceCatalog.All[op.ResourceId].Name} {op.Qty} u. vers {Names.ExchangeName(g, op.ToX)} : +{Fmt.Money(op.Net)}", Run = () => g.BuyAndSend(sid, op.ResourceId, op.Qty, op.ToX) });
                }
                if (a.Actions.Count == 0) { a.Text = "Aucun écart rentable depuis cette bourse pour le moment. Les cours évoluent : patientez, ou déplacez le cargo à vide vers une autre bourse."; a.Title = idle.Name + " : pas d'occasion ici"; }
                list.Add(a);
                break;
            }

            // 2. Mine abordable (avec son transporteur automatique)
            long reserve = BotTools.FuelReserve(g);
            var mines = MineOptions(g, g.Credits - reserve - GameConfig.ShipPrice, 2);
            if (mines.Count > 0 && g.Credits > 2 * (mines[0].CostCents + GameConfig.ShipPrice))
            {
                var best = mines[0];
                var a = new Advice { Key = "mine" + g.Mines.Count, Title = "Investir dans une mine",
                    Text = "Une mine produit en continu, un transporteur automatique en écoule la production et elle est vendue à la bourse. Rentabilité estimée : " + Fmt.Dec(best.PaybackDays) + " jours, hors transporteur (" + Fmt.Money(GameConfig.ShipPrice) + ")." };
                foreach (var o in mines)
                {
                    var op = o;
                    a.Actions.Add(new AdviceAction { Label = $"{Where(g, op)} : {Fmt.Money(op.CostCents + GameConfig.ShipPrice)} (~{Fmt.Money(op.PerDayCents)} par jour)", Run = () => BuyMine(g, op.Planet, op.Deposit) });
                }
                list.Add(a);
            }

            // 3. Carburant
            if (g.FuelPricePercent() > 150 || g.IsRationed(0))
                list.Add(new Advice { Key = "fuel", Title = g.IsRationed(0) ? "Rationnement du carburant" : "Carburant cher",
                    Text = $"Le carburant coûte {g.FuelPricePercent()} % de son prix de base et il est déduit de chaque trajet : les marges des petits écarts disparaissent." });

            // 4. Menace
            if (g.ScenarioEnabled)
            {
                long left = g.ThreatArrivalDay - g.Day;
                if (!g.ThreatArrived && left <= 45 && g.FundedCoalition < BotTools.CoalitionTarget / 2)
                    list.Add(new Advice { Key = "threat", Urgent = left <= 20, Title = $"Menace dans {Math.Max(0, left)} jours",
                        Text = "Pour gagner, la coalition des alliances doit être financée avant l'arrivée de la menace. Visez environ " + Fmt.Money(BotTools.CoalitionTarget) + ", onglet Plus.",
                        Actions = { new AdviceAction { Label = "Financer 100 k cr", Run = () => g.FundCoalition(10_000_000) } } });
            }
            return list;
        }

        /// <summary>Concession, construction niveau 1 et transporteur automatique, en un achat.</summary>
        public static string BuyMine(GameState g, int planet, int dep)
        {
            long need = BotTools.NewMineCost(g, planet, dep) + GameConfig.ShipPrice;
            if (g.Credits < need) return "Crédits insuffisants : " + Fmt.Money(need) + " requis (mine + transporteur)";
            string e = g.BuyConcession(planet, dep);
            if (e == null) e = g.UpgradeMine(g.Mines.Count - 1);
            if (e != null) return e;
            e = g.BuyShip(ShipRole.Logistics);
            BotTools.AssignOneToOne(g);
            return e;
        }
    }
}
