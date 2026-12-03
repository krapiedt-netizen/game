using System;
using System.Collections.Generic;
using System.Linq;
using SpaceTrader.Sim;

// Simulation sans interface pour l'équilibrage.
//   dotnet run --project Sim.Headless -- compare [nbSeeds]   : compare les trois bots
//   dotnet run --project Sim.Headless -- menace              : victoires selon le financement de la coalition
class Program
{
    static void Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "compare";
        if (mode == "menace") { Threat(); return; }
        if (mode == "arb") { Arb(args.Length > 1 ? int.Parse(args[1]) : 8, args.Length > 2 ? int.Parse(args[2]) : 1, args.Length > 3 ? int.Parse(args[3]) : 1440); return; }
        int n = args.Length > 1 ? int.Parse(args[1]) : 20;
        Compare(n);
    }

    // Négoce pur : un ou plusieurs cargos, le meilleur gain par tick, aucune mine. Mesure la rentabilité de l'arbitrage seul.
    static void Arb(int n, int ships, int stepTicks = 1440)
    {
        Console.WriteLine($"Négoce pur, {ships} cargo(s), 260 jours, capital initial");
        Console.WriteLine("seed | crédits J30 | J90 | J260 | trajets | gain moyen/trajet | meilleure opp. initiale (net / coût)");
        for (ulong seed = 1; seed <= (ulong)n; seed++)
        {
            var g = GameState.New(seed);
            for (int i = 1; i < ships; i++) { g.Credits += GameConfig.ShipPrice; g.BuyShip(ShipRole.Trade); }
            g.Ships[0].Role = ShipRole.Trade;
            var first = TradeTools.Opportunities(g, 0);
            string best = first.Count == 0 ? "aucune" : $"{first[0].Net / 100} / {first[0].Cost / 100} ({ResourceCatalog.All[first[0].ResourceId].Name})";
            long j30 = 0, j90 = 0;
            int per = 1440 / stepTicks;
            for (int day = 0; day < 260 && g.Outcome == GameOutcome.Ongoing; day++)
            for (int k = 0; k < per; k++)
            {
                foreach (var s in g.Ships)
                {
                    if (s.State != ShipState.Docked || s.Role != ShipRole.Trade || s.DockCooldown > 0) continue;
                    var ops = TradeTools.Opportunities(g, s.Id);
                    if (ops.Count == 0) continue;
                    var o = ops[0];
                    g.BuyAndSend(s.Id, o.ResourceId, o.Qty, o.ToX);
                }
                g.Run(stepTicks);
                if (k == per - 1) { if (day == 29) j30 = g.Credits; if (day == 89) j90 = g.Credits; }
            }
            Console.WriteLine($"{seed,4} | {j30 / 100,11} | {j90 / 100,7} | {g.Credits / 100,8} | {g.TradeTrips,7} | {(g.TradeTrips == 0 ? 0 : g.TotalTradeProfit / g.TradeTrips / 100),8} | {best}");
        }
    }

    static IBot Make(string name, ulong seed)
    {
        switch (name)
        {
            case "Idiot": return new DumbBot(seed);
            case "Moyen": return new AverageBot();
            case "Intelligent politique": return new SmartBot(BotFocus.Political);
            case "Intelligent séparatiste": return new SmartBot(BotFocus.Separatist);
            default: return new SmartBot();
        }
    }

    static void Compare(int n)
    {
        Console.WriteLine($"Comparaison des bots sur {n} seeds (240 jours maximum, 1 action par jour)");
        Console.WriteLine("bot                     | victoires | score moyen | score médian | jour de fin médian | revenus J60 | J120 | flotte | mines | volé | carb/revenu | prix carb J120 | dépr.max");
        foreach (var name in new[] { "Idiot", "Moyen", "Intelligent", "Intelligent politique", "Intelligent séparatiste" })
        {
            var scores = new List<long>(); var ends = new List<long>();
            long r60 = 0, r120 = 0, ships = 0, mines = 0, stolen = 0, fuelCost = 0, revenue = 0, fuelPrice = 0; int wins = 0, depr = 0;
            for (ulong seed = 1; seed <= (ulong)n; seed++)
            {
                var g = GameState.New(seed);
                var bot = Make(name, seed);
                while (g.Outcome == GameOutcome.Ongoing)
                {
                    g.Run(GameConfig.TicksPerDay);
                    bot.Act(g);
                    if (g.Day == 60) r60 += g.TotalRevenue / 100;
                    if (g.Day == 120) { r120 += g.TotalRevenue / 100; fuelPrice += g.FuelPricePercent(); }
                    depr = Math.Max(depr, g.DepressionLevel);
                    if (g.Day > GameConfig.GameDays + 2) break;
                }
                if (g.Day < 60) r60 += g.TotalRevenue / 100;
                if (g.Day < 120) r120 += g.TotalRevenue / 100;
                if (g.Outcome == GameOutcome.Victory) wins++;
                scores.Add(g.Score()); ends.Add(g.Day);
                fuelCost += g.TotalFuelCost; revenue += g.TotalRevenue; ships += g.Ships.Count; mines += g.Mines.Count; stolen += g.TotalStolen;
            }
            scores.Sort(); ends.Sort();
            Console.WriteLine($"{name,-23} | {wins,3}/{n,-3}   | {scores.Average(),11:N0} | {scores[n / 2],12:N0} | {ends[n / 2],18} | {r60 / n,11:N0} | {r120 / n,8:N0} | {ships / n,6} | {mines / n,5} | {stolen / n} | {100 * fuelCost / Math.Max(1, revenue)} % | {fuelPrice / n} % | {depr}");
        }
    }

    // Taux de victoire contre la menace finale selon le financement de la coalition (versé 10 jours avant l'arrivée).
    static void Threat()
    {
        Console.WriteLine("financement (crédits) | victoires / 20 seeds | jour médian de fin | alien/réplicateurs victoires");
        foreach (long credits in new long[] { 0, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000 })
        {
            int wins = 0, alienWins = 0, repWins = 0;
            var ends = new List<long>();
            for (ulong seed = 1; seed <= 20; seed++)
            {
                var g = GameState.New(seed);
                g.Credits = credits * 100 + 1_000_000;
                while (g.Outcome == GameOutcome.Ongoing && g.Day < GameConfig.GameDays + 5)
                {
                    g.Run(GameConfig.TicksPerDay);
                    if (g.Day == g.ThreatArrivalDay - 10 && credits > 0) g.FundCoalition(credits * 100);
                }
                ends.Add(g.Day);
                if (g.Outcome == GameOutcome.Victory) { wins++; if (g.ThreatType == ThreatKind.Alien) alienWins++; else repWins++; }
            }
            ends.Sort();
            Console.WriteLine($"{credits,12:N0} | {wins,2} / 20 | {ends[ends.Count / 2],4} | {alienWins}/{repWins}");
        }
    }
}
