using System;

namespace SpaceTrader.Sim
{
    public sealed class MarketEntry
    {
        public int ResourceId;
        public long BasePrice;
        public int Demand;               // stock "neutre" : prix = BasePrice quand Stock == Demand
        public int Stock;
        public int EquilibriumPermille;  // stock d'équilibre = Demand * EquilibriumPermille / 1000
        public int VolatilityPermille;
        public int DemandMultPermille = 1000; // modifié par les événements
        public int DepressionMultPermille = 1000; // baisse de la demande en cas de dépression économique
        public long[] History = new long[GameConfig.PriceHistoryLength];
        public int HistoryCount;
        public int HistoryHead;

        public int EffectiveDemand => Math.Max(1, (int)((long)Demand * DemandMultPermille / 1000 * DepressionMultPermille / 1000));
        public int Equilibrium => (int)((long)EffectiveDemand * EquilibriumPermille / 1000);

        /// <summary>Prix unitaire pour un stock donné : décroissant, borné à [Base/10, 3*Base].</summary>
        public long PriceAt(int stock)
        {
            long d = EffectiveDemand;
            long p = BasePrice * 2 * d / (d + stock);
            long min = BasePrice / 10, max = BasePrice * 3;
            return p < min ? min : (p > max ? max : p);
        }

        public long Price => PriceAt(Stock);

        public void PushHistory()
        {
            History[HistoryHead] = Price;
            HistoryHead = (HistoryHead + 1) % History.Length;
            if (HistoryCount < History.Length) HistoryCount++;
        }
    }

    public sealed class Market
    {
        public MarketEntry[] Entries;

        public Market(MarketEntry[] entries) { Entries = entries; }

        public long Price(int resourceId) => Entries[resourceId].Price;

        /// <summary>Vend qty unités au marché. Chaque unité est payée au prix du stock courant (glissement), moins les frais.</summary>
        public long Sell(int resourceId, int qty, int feeBp = GameConfig.FeeBasisPoints)
        {
            if (qty < 0) throw new ArgumentOutOfRangeException(nameof(qty));
            var e = Entries[resourceId];
            long proceeds = 0;
            for (int i = 0; i < qty; i++)
            {
                proceeds += e.PriceAt(e.Stock) * (10000 - feeBp) / 10000;
                e.Stock++;
            }
            return proceeds;
        }

        /// <summary>Vend jusqu'à maxQty unités tant que le prix unitaire reste supérieur ou égal à minPrice. Retourne le produit et la quantité vendue.</summary>
        public long SellUntil(int resourceId, int maxQty, long minPrice, out int sold, int feeBp = GameConfig.FeeBasisPoints)
        {
            var e = Entries[resourceId];
            long proceeds = 0;
            sold = 0;
            while (sold < maxQty && e.PriceAt(e.Stock) >= minPrice)
            {
                proceeds += e.PriceAt(e.Stock) * (10000 - feeBp) / 10000;
                e.Stock++;
                sold++;
            }
            return proceeds;
        }

        /// <summary>Produit net d'une vente de qty unités, sans modifier le stock.</summary>
        public long PreviewSell(int resourceId, int qty, int feeBp = GameConfig.FeeBasisPoints)
        {
            var e = Entries[resourceId]; long proceeds = 0;
            for (int i = 0; i < qty; i++) proceeds += e.PriceAt(e.Stock + i) * (10000 - feeBp) / 10000;
            return proceeds;
        }

        /// <summary>Coût d'un achat de qty unités, sans modifier le stock. -1 si le stock est insuffisant.</summary>
        public long PreviewBuy(int resourceId, int qty, int feeBp = GameConfig.FeeBasisPoints)
        {
            var e = Entries[resourceId];
            if (qty > e.Stock) return -1;
            long cost = 0;
            for (int i = 1; i <= qty; i++) cost += (e.PriceAt(e.Stock - i) * (10000 + feeBp) + 9999) / 10000;
            return cost;
        }

        /// <summary>Coût total pour acheter qty unités (arrondi au centime supérieur, frais inclus). Retourne -1 si stock insuffisant.</summary>
        public long Buy(int resourceId, int qty, int feeBp = GameConfig.FeeBasisPoints)
        {
            if (qty < 0) throw new ArgumentOutOfRangeException(nameof(qty));
            var e = Entries[resourceId];
            if (qty > e.Stock) return -1;
            long cost = 0;
            for (int i = 0; i < qty; i++)
            {
                e.Stock--;
                long p = e.PriceAt(e.Stock);
                cost += (p * (10000 + feeBp) + 9999) / 10000;
            }
            return cost;
        }

        /// <summary>Retour lent du stock vers l'équilibre local, plus un bruit tiré du flux marché.</summary>
        public void Tick(Rng rng, long tick)
        {
            foreach (var e in Entries)
            {
                if (e.ResourceId == ResourceCatalog.FuelId) { if (tick % GameConfig.PriceHistoryInterval == 0) e.PushHistory(); continue; } // le carburant suit la production, voir DailyFuel
                int delta = (e.Equilibrium - e.Stock) / GameConfig.MarketReversionDivisor;
                int n = (int)((long)e.EffectiveDemand * e.VolatilityPermille / 10000) + 1;
                delta += rng.NextInt(-n, n + 1);
                e.Stock = Math.Max(0, e.Stock + delta);
                if (tick % GameConfig.PriceHistoryInterval == 0) e.PushHistory();
            }
        }
    }
}
