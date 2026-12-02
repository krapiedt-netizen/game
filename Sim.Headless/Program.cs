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
        int n = args.Length > 1 ? int.Parse(args[1]) : 20;
        Compare(n);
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
