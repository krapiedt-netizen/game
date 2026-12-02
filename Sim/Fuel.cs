using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    public sealed partial class GameState
    {
        public List<long> FuelQuota = new List<long>(); // unités vendables au joueur aujourd'hui par bourse, -1 hors rationnement
        public int FuelProdMultPermille = 1000;          // dérive lente de la production mondiale
        public int DepressionLevel;                      // 0 à DepressionMaxLevel
        public long TotalFuelUnits;
        public long TotalFuelCost;

        /// <summary>Production mondiale du jour : planètes productives (contestée : moitié, menace, détruite ou en quarantaine : zéro).</summary>
        public long FuelProductionPerDay()
        {
            long w = 0;
            foreach (var p in Universe.Planets)
            {
                if (p.Destroyed || p.OwnerId == GameConfig.ThreatOwnerId || Tick < p.QuarantineUntil) continue;
                w += IsContested(p) ? 50 : 100;
            }
            return w * GameConfig.FuelProductionPerPlanet * FuelProdMultPermille / 100_000;
        }

        /// <summary>Remplissage du stock de carburant d'une bourse par rapport à son équilibre, en millièmes.</summary>
        public int FuelFillPermille(int x)
        {
            var e = Exchanges[x].Entries[ResourceCatalog.FuelId];
            return (int)(e.Stock * 1000L / Math.Max(1, e.Equilibrium));
        }

        public bool IsRationed(int x) => FuelQuota[x] >= 0;

        private int ExchangeWeight(int x) => x == 0 ? 100 : GameConfig.AllianceExchangeDepthPercent;

        /// <summary>Entrée carburant d'une nouvelle bourse : profondeur de FuelBufferDays jours de la production initiale.</summary>
        private MarketEntry BuildFuelEntry(int x)
        {
            long totalDepth = (long)Universe.Planets.Count * GameConfig.FuelProductionPerPlanet * GameConfig.FuelBufferDays;
            long wsum = 100 + (long)GameConfig.AllianceExchangeDepthPercent * GameConfig.AllianceCount;
            var def = ResourceCatalog.Fuel;
            var e = new MarketEntry
            {
                ResourceId = def.Id, BasePrice = def.BasePrice, Demand = (int)Math.Max(100, totalDepth * ExchangeWeight(x) / wsum),
                EquilibriumPermille = 1000, VolatilityPermille = 0,
            };
            e.Stock = e.Equilibrium;
            e.PushHistory();
            return e;
        }

        /// <summary>
        /// Chaque jour : la production se répartit entre les bourses ouvertes, les autres flottes consomment une part
        /// du stock (plus il est bas, moins elles en prennent), puis rationnement et dépression selon le remplissage.
        /// </summary>
        private void DailyFuel()
        {
            // dérive lente de la production (régression vers 1000 et bruit)
            FuelProdMultPermille += (1000 - FuelProdMultPermille) / 10 + MarketRng.NextInt(-40, 41);
            FuelProdMultPermille = Math.Max(GameConfig.FuelProdMinPermille, Math.Min(GameConfig.FuelProdMaxPermille, FuelProdMultPermille));

            long prod = FuelProductionPerDay();
            long wOpen = 0;
            for (int x = 0; x < Exchanges.Count; x++) if (ExchangePlanets[x] >= 0) wOpen += ExchangeWeight(x);
            long fillNum = 0, fillDen = 0;
            for (int x = 0; x < Exchanges.Count; x++)
            {
                if (ExchangePlanets[x] < 0) { FuelQuota[x] = -1; continue; }
                var e = Exchanges[x].Entries[ResourceCatalog.FuelId];
                long share = prod * ExchangeWeight(x) / Math.Max(1, wOpen);
                long ratio = Math.Min(2000, e.Stock * 1000L / Math.Max(1, e.Equilibrium));
                long bg = share * GameConfig.FuelBackgroundPercent / 100 * ratio / 1000;
                e.Stock = (int)Math.Max(0, Math.Min((long)e.Equilibrium * 2, e.Stock + share - bg));
                int fill = FuelFillPermille(x);
                fillNum += (long)fill * ExchangeWeight(x); fillDen += ExchangeWeight(x);
                if (fill * 100 < GameConfig.FuelRationingPercent * 1000) FuelQuota[x] = e.Stock * FuelQuotaPercent(x) / 100;
                else FuelQuota[x] = -1;
            }
            int avg = fillDen == 0 ? 1000 : (int)(fillNum / fillDen);
            if (avg * 100 < GameConfig.FuelDepressionPercent * 1000) DepressionLevel = Math.Min(GameConfig.DepressionMaxLevel, DepressionLevel + 1);
            else DepressionLevel = Math.Max(0, DepressionLevel - 1);
            int mult = 1000 - DepressionLevel * GameConfig.DepressionStepPermille;
            foreach (var ex in Exchanges)
                foreach (var en in ex.Entries) if (en.ResourceId != ResourceCatalog.FuelId) en.DepressionMultPermille = mult;
        }

        /// <summary>Part du stock quotidien accordée au joueur en cas de rationnement, selon son palier auprès du propriétaire de la capitale.</summary>
        private int FuelQuotaPercent(int x)
        {
            if (x == 0) return 40;
            switch (TierOf(Alliances[x - 1]))
            {
                case RepTier.Allied: return 100;
                case RepTier.Friendly: return 70;
                case RepTier.Neutral: return 40;
                case RepTier.Wary: return 20;
                default: return 0;
            }
        }

        /// <summary>Unités de carburant pour un aller-retour de ticksTravel ticks, proportionnelles à la soute du vaisseau.</summary>
        public int FuelNeeded(Ship s, int ticksTravel)
            => (int)Math.Max(1, ((long)ticksTravel * s.CargoCapacity / GameConfig.ShipBaseCargo + GameConfig.FuelTicksPerUnit - 1) / GameConfig.FuelTicksPerUnit);

        /// <summary>Prix actuel d'une unité de carburant au dock du vaisseau, en pourcentage du prix de base.</summary>
        public int FuelPricePercent(int x = 0) => (int)(Exchanges[x].Price(ResourceCatalog.FuelId) * 100 / ResourceCatalog.Fuel.BasePrice);

        /// <summary>Achète le carburant d'un trajet à la bourse où le vaisseau est docké. Erreur si pénurie, rationnement ou fonds insuffisants.</summary>
        private string ChargeFuel(Ship s, int legToSite, int legBack)
        {
            int x = ExchangePlanets.IndexOf(s.LocationPlanetId);
            if (x < 0) x = 0;
            int n = FuelNeeded(s, legToSite + legBack);
            if (FuelQuota[x] >= 0 && n > FuelQuota[x]) return "Rationnement du carburant";
            var e = Exchanges[x].Entries[ResourceCatalog.FuelId];
            if (n > e.Stock) return "Pénurie de carburant";
            // coût estimé sans muter pour ne pas débiter un stock si les fonds manquent
            long cost = 0; int st = e.Stock; int fee = ExchangeFeeBp(x);
            for (int i = 0; i < n; i++) { st--; cost += (e.PriceAt(st) * (10000 + fee) + 9999) / 10000; }
            if (cost > Credits) return "Fonds insuffisants pour le carburant";
            Exchanges[x].Buy(ResourceCatalog.FuelId, n, fee);
            Credits -= cost;
            if (FuelQuota[x] >= 0) FuelQuota[x] -= n;
            TotalFuelUnits += n; TotalFuelCost += cost;
            return null;
        }
    }
}
