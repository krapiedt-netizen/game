using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    /// <summary>Opportunité d'arbitrage pour un cargo docké : acheter ici, vendre sur une autre bourse.</summary>
    public sealed class TradeOpportunity
    {
        public int ResourceId, FromX, ToX, Qty, Ticks;
        public long Cost, Proceeds, FuelCost;
        public long Net => Proceeds - Cost - FuelCost;
        public int ReturnPermille => Cost <= 0 ? 0 : (int)(Net * 1000 / Cost);
    }

    public static class TradeTools
    {
        /// <summary>Toutes les opportunités depuis la bourse du dock du vaisseau, triées par gain net décroissant. Limitées par la soute, le stock et les crédits.</summary>
        public static List<TradeOpportunity> Opportunities(GameState g, int shipId, bool onlyProfitable = true)
        {
            var list = new List<TradeOpportunity>();
            var s = g.Ships[shipId];
            int from = g.ShipExchange(s);
            if (from < 0) return list;
            for (int r = 0; r < ResourceCatalog.All.Length; r++)
            {
                if (r == ResourceCatalog.FuelId) continue;
                for (int to = 0; to < g.Exchanges.Count; to++)
                {
                    if (to == from || g.ExchangePlanets[to] < 0 || g.AccessError(g.ExchangePlanets[to]) != null) continue;
                    if (!g.TradeRouteOpen(from, to)) continue;
                    if (!g.QuoteTrade(shipId, r, from, to, out int qty, out long cost, out long proceeds, out long fuel)) continue;
                    // limite par les crédits : réduit la quantité proportionnellement
                    if (cost > g.Credits) { qty = g.MaxBuyable(shipId, r); if (qty <= 0) continue; cost = g.Exchanges[from].PreviewBuy(r, qty, g.ExchangeFeeBp(from)); proceeds = g.Exchanges[to].PreviewSell(r, qty, g.ExchangeFeeBp(to)); }
                    var o = new TradeOpportunity { ResourceId = r, FromX = from, ToX = to, Qty = qty, Cost = cost, Proceeds = proceeds, FuelCost = fuel, Ticks = g.Universe.TravelTicks(s.LocationPlanetId, g.ExchangePlanets[to], s.Speed) };
                    if (!onlyProfitable || o.Net > 0) list.Add(o);
                }
            }
            list.Sort((a, b) => (b.Net * 1000 / Math.Max(1, b.Ticks)).CompareTo(a.Net * 1000 / Math.Max(1, a.Ticks))); // gain par tick
            return list;
        }
    }
}
