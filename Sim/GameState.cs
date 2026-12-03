using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    /// <summary>Ordre de vente permanent : vend le stock du joueur au-dessus de KeepQty tant que le prix est supérieur à MinPrice.</summary>
    public sealed class SellOrder
    {
        public int ExchangeId;  // 0 = port franc, puis une bourse par alliance
        public int ResourceId;
        public long MinPrice;   // centimes
        public int KeepQty;
    }

    public enum GameOutcome { Ongoing, Victory, Defeat }

    public sealed partial class GameState
    {
        public const int CapitalId = GameConfig.CapitalId;

        public ulong Seed;
        public long Tick;
        public long Credits;
        public Universe Universe;
        public List<Market> Exchanges = new List<Market>();   // 0 = port franc (capitale du joueur), puis une bourse par alliance (index = id d'alliance + 1)
        public List<int> ExchangePlanets = new List<int>();   // planète-capitale de chaque bourse
        public List<long[]> Inventories = new List<long[]>(); // stock du joueur dans chaque bourse, par ressource
        public Market Exchange => Exchanges[0];                // bourse du port franc
        public long[] Inventory => Inventories[0];             // stock du joueur au port franc
        public List<Ship> Ships = new List<Ship>();
        public List<Mine> Mines = new List<Mine>();
        public List<SellOrder> SellOrders = new List<SellOrder>();
        public List<Alliance> Alliances = new List<Alliance>();
        public List<string> Log = new List<string>();
        public int ConquestRounds;
        public bool ScenarioEnabled;
        public GameOutcome Outcome;
        public string OutcomeText;
        public long Day => Tick / GameConfig.TicksPerDay;

        // Compteurs de conservation : extrait = vendu + en stock + volé + redevances + détruit
        public long TotalExtracted;
        public long TotalSold;
        public long TotalBought;         // unités achetées à une bourse pour le négoce
        public long TotalTradeProfit;    // somme des profits nets de négoce (hors carburant)
        public int TradeTrips;
        public long TotalStolen;
        public long TotalTaxed;
        public long TotalDestroyed;
        public long TotalRevenue;        // produit cumulé des ventes à la bourse (centimes)
        public long FundedAlliances, FundedCoalition, FundedSeparatists;

        public Rng MarketRng;
        public Rng EventRng;
        public Rng AllianceRng;
        public Rng PirateRng;

        public static GameState New(ulong seed, int systemCount = 8, bool scenario = true)
        {
            var g = new GameState
            {
                Seed = seed,
                Universe = Universe.Generate(seed, systemCount),
                Credits = GameConfig.StartingCredits,
                MarketRng = Rng.Derive(seed, "market"),
                EventRng = Rng.Derive(seed, "events"),
                AllianceRng = Rng.Derive(seed, "alliances"),
                PirateRng = Rng.Derive(seed, "pirates"),
                ScenarioEnabled = scenario,
            };
            g.InitAlliances();
            g.InitExchanges();
            g.InitPirates();
            g.InitScenario();
            g.Ships.Add(new Ship { Id = 0, Name = "Pionnier", InvestedCents = GameConfig.ShipPrice });
            return g;
        }

        // ---------- Bourses ----------

        /// <summary>
        /// Une bourse au port franc (profondeur pleine, prix neutres) et une par capitale d'alliance. Chaque bourse
        /// d'alliance est plus étroite et spécialisée : deux ressources recherchées (stock d'équilibre bas, prix hauts)
        /// et deux en excédent (prix bas). Les écarts créent les flux entre bourses (voir DailyFlows).
        /// </summary>
        private void InitExchanges()
        {
            Exchanges.Clear(); ExchangePlanets.Clear(); Inventories.Clear(); FuelQuota.Clear();
            AddExchange(0, CapitalId);
            foreach (var a in Alliances) AddExchange(a.Id + 1, a.CapitalPlanetId);
        }

        /// <summary>Ajoute une alliance née en cours de partie (sécession) avec sa capitale et sa bourse.</summary>
        public void RegisterAlliance(Alliance a, int capitalPlanetId)
        {
            a.CapitalPlanetId = capitalPlanetId;
            Alliances.Add(a);
            AddExchange(a.Id + 1, capitalPlanetId);
        }

        private void AddExchange(int x, int planetId)
        {
            Exchanges.Add(BuildMarket(x, ""));
            FuelQuota.Add(-1);
            ExchangePlanets.Add(planetId);
            Inventories.Add(new long[ResourceCatalog.All.Length]);
        }

        /// <summary>Profil d'une bourse : tiré de la seed et d'un sel (le sel change quand une alliance déplace sa capitale).</summary>
        private Market BuildMarket(int x, string salt)
        {
            var rng = Rng.Derive(Seed, "exchange" + x + salt);
            int nRes = ResourceCatalog.All.Length;
            var entries = new MarketEntry[nRes];
            int[] mult = new int[nRes];
            for (int r = 0; r < nRes; r++) mult[r] = 1000;
            if (x > 0)
            {
                int need1 = rng.NextInt(0, nRes), need2 = rng.NextInt(0, nRes), glut1 = rng.NextInt(0, nRes), glut2 = rng.NextInt(0, nRes);
                mult[glut1] = GameConfig.ExchangeGlutPermille; mult[glut2] = GameConfig.ExchangeGlutPermille;
                mult[need1] = GameConfig.ExchangeNeedPermille; mult[need2] = GameConfig.ExchangeNeedPermille; // priorité aux besoins
            }
            for (int r = 0; r < nRes; r++)
            {
                var def = ResourceCatalog.All[r];
                int depth = def.RarityPermille * GameConfig.ExchangeDepthPerRarity;
                depth = depth * (900 + rng.NextInt(0, 201)) / 1000;
                if (x > 0) depth = depth * GameConfig.AllianceExchangeDepthPercent / 100;
                var e = new MarketEntry
                {
                    ResourceId = r, BasePrice = def.BasePrice, Demand = Math.Max(100, depth),
                    EquilibriumPermille = mult[r], VolatilityPermille = def.VolatilityPermille,
                };
                e.Stock = e.Equilibrium;
                e.PushHistory();
                entries[r] = e;
            }
            var all = new MarketEntry[nRes + 1];
            Array.Copy(entries, all, nRes);
            all[nRes] = BuildFuelEntry(x);
            return new Market(all);
        }

        /// <summary>
        /// Flux quotidiens entre bourses : le stock se déplace des bourses saturées vers les bourses en pénurie,
        /// sauf entre capitales d'alliances ennemies (embargo) ou si une capitale est détruite ou sous menace.
        /// </summary>
        private void DailyFlows()
        {
            int n = Exchanges.Count;
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    if (!FlowOpen(a, b)) continue;
                    for (int r = 0; r < Exchanges[a].Entries.Length; r++)
                    {
                        var ea = Exchanges[a].Entries[r]; var eb = Exchanges[b].Entries[r];
                        long qa = Math.Max(1, ea.Equilibrium), qb = Math.Max(1, eb.Equilibrium);
                        long ra = ea.Stock * 1000 / qa, rb = eb.Stock * 1000 / qb;
                        long diff = ra - rb;
                        if (Math.Abs(diff) < GameConfig.FlowThresholdPermille) continue;
                        // quantité exprimée en part du stock d'équilibre de la bourse la plus étroite
                        long small = Math.Min(qa, qb);
                        long q = small * (Math.Abs(diff) - GameConfig.FlowThresholdPermille) / 1000 / GameConfig.FlowDivisor;
                        if (q <= 0) continue;
                        var from = diff > 0 ? ea : eb; var to = diff > 0 ? eb : ea;
                        long qFrom = diff > 0 ? qa : qb, qTo = diff > 0 ? qb : qa;
                        q = Math.Min(q, from.Stock);
                        from.Stock -= (int)q;
                        to.Stock += (int)(q * qTo / qFrom);
                    }
                }
        }

        public bool TradeRouteOpen(int a, int b) => FlowOpen(a, b);

        private bool FlowOpen(int a, int b)
        {
            foreach (int x in new[] { a, b })
            {
                if (x == 0) continue;
                if (ExchangePlanets[x] < 0) return false;
                var pl = Universe.Planets[ExchangePlanets[x]];
                if (pl.Destroyed || pl.OwnerId == GameConfig.ThreatOwnerId) return false;
            }
            if (a == 0 || b == 0) return true;
            int oa = Universe.Planets[ExchangePlanets[a]].OwnerId, ob = Universe.Planets[ExchangePlanets[b]].OwnerId;
            if (oa < 0 || ob < 0 || oa == ob) return true;
            return !Alliances[oa].Enemies.Contains(ob);
        }

        // ---------- Bourse ----------

        public string SellInventory(int resourceId, int qty = 0, int exchangeId = 0)
        {
            if (exchangeId < 0 || exchangeId >= Exchanges.Count) return "Bourse inconnue";
            if (ExchangePlanets[exchangeId] < 0) return "Capitale tombée : bourse fermée";
            var err = AccessError(ExchangePlanets[exchangeId]);
            if (err != null) return err;
            var inv = Inventories[exchangeId];
            if (resourceId < 0 || resourceId >= inv.Length) return "Ressource inconnue";
            if (qty <= 0 || qty > inv[resourceId]) qty = (int)inv[resourceId];
            if (qty == 0) return "Stock vide";
            long proceeds = Exchanges[exchangeId].Sell(resourceId, qty, ExchangeFeeBp(exchangeId));
            Credits += proceeds;
            TotalRevenue += proceeds;
            inv[resourceId] -= qty;
            TotalSold += qty;
            return null;
        }

        public string AddSellOrder(int resourceId, long minPrice, int keepQty = 0, int exchangeId = 0)
        {
            if (exchangeId < 0 || exchangeId >= Exchanges.Count) return "Bourse inconnue";
            if (resourceId < 0 || resourceId >= Inventories[exchangeId].Length) return "Ressource inconnue";
            if (minPrice <= 0 || keepQty < 0) return "Paramètres invalides";
            SellOrders.RemoveAll(o => o.ResourceId == resourceId && o.ExchangeId == exchangeId); // un seul ordre par ressource et par bourse
            SellOrders.Add(new SellOrder { ExchangeId = exchangeId, ResourceId = resourceId, MinPrice = minPrice, KeepQty = keepQty });
            return null;
        }

        private void ProcessOrders()
        {
            foreach (var o in SellOrders)
            {
                if (o.ExchangeId >= Exchanges.Count || ExchangePlanets[o.ExchangeId] < 0 || AccessError(ExchangePlanets[o.ExchangeId]) != null) continue;
                var inv = Inventories[o.ExchangeId];
                long available = inv[o.ResourceId] - o.KeepQty;
                if (available <= 0) continue;
                long proceeds = Exchanges[o.ExchangeId].SellUntil(o.ResourceId, (int)available, o.MinPrice, out int sold, ExchangeFeeBp(o.ExchangeId));
                Credits += proceeds;
                TotalRevenue += proceeds;
                inv[o.ResourceId] -= sold;
                TotalSold += sold;
            }
        }


        // ---------- Négoce ----------

        /// <summary>Indice de la bourse où le vaisseau est docké, -1 si aucune n'est ouverte.</summary>
        public int ShipExchange(Ship s)
        {
            int x = ExchangePlanets.IndexOf(s.LocationPlanetId);
            if (x < 0 || AccessError(s.LocationPlanetId) != null) return -1;
            return x;
        }

        /// <summary>Quantité achetable : bornée par la soute libre, le stock de la bourse et les crédits.</summary>
        public int MaxBuyable(int shipId, int resourceId)
        {
            var s = Ships[shipId]; int x = ShipExchange(s);
            if (x < 0 || s.State != ShipState.Docked || s.DockCooldown > 0 || resourceId == ResourceCatalog.FuelId) return 0;
            int n = Math.Min(s.CargoCapacity - s.CargoQty, Exchanges[x].Entries[resourceId].Stock);
            int fee = ExchangeFeeBp(x);
            while (n > 0) { long c = Exchanges[x].PreviewBuy(resourceId, n, fee); if (c >= 0 && c <= Credits) break; n--; }
            return Math.Max(0, n);
        }

        /// <summary>Charge qty unités à la bourse du dock. La quantité est réduite à la soute libre, au stock et aux crédits.</summary>
        public string BuyCargo(int shipId, int resourceId, int qty, out int bought)
        {
            bought = 0;
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var s = Ships[shipId];
            if (s.State != ShipState.Docked) return "Vaisseau indisponible";
            if (resourceId < 0 || resourceId >= ResourceCatalog.All.Length || resourceId == ResourceCatalog.FuelId) return "Ressource inconnue";
            int x = ShipExchange(s);
            if (x < 0) return "Aucune bourse ouverte à ce dock";
            if (s.DockCooldown > 0) return "Chargement en cours : " + s.DockCooldown / 60 + " h restantes";
            if (s.CargoQty > 0 && s.CargoResourceId != resourceId) return "Soute occupée par une autre ressource";
            qty = Math.Min(qty, MaxBuyable(shipId, resourceId));
            if (qty <= 0) return "Rien à acheter (stock, soute ou crédits)";
            int fee = ExchangeFeeBp(x);
            long cost = Exchanges[x].Buy(resourceId, qty, fee);
            Credits -= cost;
            s.CargoResourceId = resourceId; s.CargoQty += qty; s.CargoCostCents += cost;
            TotalBought += qty;
            bought = qty;
            return null;
        }

        /// <summary>Envoie la cargaison vers la bourse destX. Elle y est vendue à l'arrivée. Le carburant est payé au départ.</summary>
        public string SendTrade(int shipId, int destExchange, bool empty = false)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var s = Ships[shipId];
            if (s.State != ShipState.Docked) return "Vaisseau indisponible";
            if (s.DockCooldown > 0 && s.CargoQty <= 0) return "Chargement en cours : " + s.DockCooldown / 60 + " h restantes";
            if (s.CargoQty <= 0 && !empty) return "Soute vide";
            if (empty && s.CargoQty > 0) return "Soute non vide";
            int from = ShipExchange(s);
            if (from < 0) return "Aucune bourse ouverte à ce dock";
            if (destExchange < 0 || destExchange >= Exchanges.Count || destExchange == from) return "Destination invalide";
            int dest = ExchangePlanets[destExchange];
            { var derr = DestinationError(dest); if (derr != null) return derr; }
            int ticks = Universe.TravelTicks(s.LocationPlanetId, dest, s.Speed);
            { var ferr = ChargeFuel(s, ticks, 0); if (ferr != null) return ferr; }
            s.Mission = ShipMission.Trade;
            s.DestPlanetId = dest;
            s.TargetPlanetId = s.LocationPlanetId; // zone de risque pirate : proche du départ
            s.TicksRemaining = ticks;
            s.State = ShipState.Returning;
            return null;
        }

        /// <summary>Déplace un cargo vide vers une autre bourse (carburant payé), pour y chercher de meilleures occasions.</summary>
        public string Reposition(int shipId, int destExchange) => SendTrade(shipId, destExchange, true);

        public string BuyAndSend(int shipId, int resourceId, int qty, int destExchange)
        {
            var e = Ships[shipId].CargoQty > 0 ? "Soute non vide" : null;
            if (e != null) return e;
            int fromX = ShipExchange(Ships[shipId]);
            string err = BuyCargo(shipId, resourceId, qty, out _);
            if (err != null) return err;
            err = SendTrade(shipId, destExchange);
            if (err != null) UndoCargo(shipId, fromX);
            return err;
        }

        /// <summary>Annule l'achat d'une cargaison non partie : remet les unités en bourse, et rend le prix payé (sans les frais de glissement perdus).</summary>
        private void UndoCargo(int shipId, int x)
        {
            var s = Ships[shipId];
            Exchanges[x].Entries[s.CargoResourceId].Stock += s.CargoQty;
            Credits += s.CargoCostCents;
            TotalBought -= s.CargoQty;
            s.CargoQty = 0; s.CargoCostCents = 0; s.CargoResourceId = -1;
        }

        /// <summary>Estimation nette d'un trajet de négoce : (coût d'achat, produit de vente, carburant estimé en crédits). Retourne false si impossible.</summary>
        public bool QuoteTrade(int shipId, int resourceId, int fromX, int toX, out int qty, out long cost, out long proceeds, out long fuelCost)
        {
            qty = 0; cost = proceeds = fuelCost = 0;
            var s = Ships[shipId];
            if (fromX == toX || fromX < 0 || toX < 0 || fromX >= Exchanges.Count || toX >= Exchanges.Count) return false;
            if (ExchangePlanets[fromX] < 0 || ExchangePlanets[toX] < 0) return false;
            if (!FlowOpen(fromX, toX)) return false;
            qty = Math.Min(s.CargoCapacity, Exchanges[fromX].Entries[resourceId].Stock);
            int feeA = ExchangeFeeBp(fromX), feeB = ExchangeFeeBp(toX);
            while (qty > 0) { long c = Exchanges[fromX].PreviewBuy(resourceId, qty, feeA); if (c >= 0) { cost = c; break; } qty--; }
            if (qty <= 0) return false;
            proceeds = Exchanges[toX].PreviewSell(resourceId, qty, feeB);
            int ticks = Universe.TravelTicks(ExchangePlanets[fromX], ExchangePlanets[toX], s.Speed);
            int fuel = FuelNeeded(s, ticks);
            fuelCost = fuel * Exchanges[fromX].Price(ResourceCatalog.FuelId);
            return true;
        }

        // ---------- Flotte ----------

        public string BuyShip(ShipRole role = ShipRole.Logistics)
        {
            if (Credits < GameConfig.ShipPrice) return "Crédits insuffisants";
            Credits -= GameConfig.ShipPrice;
            int id = Ships.Count;
            Ships.Add(new Ship { Id = id, Name = (role == ShipRole.Trade ? "Cargo " : "Vaisseau ") + (id + 1), InvestedCents = GameConfig.ShipPrice, Role = role, LocationPlanetId = CapitalId, DestPlanetId = CapitalId });
            return null;
        }

        public long ShipUpgradeCost(int level) => GameConfig.ShipUpgradeBaseCost << level;

        /// <summary>kind : "cargo" ou "vitesse".</summary>
        public string UpgradeShip(int shipId, string kind)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var s = Ships[shipId];
            if (s.State != ShipState.Docked) return "Vaisseau indisponible";
            int level = kind == "cargo" ? s.CargoLevel : kind == "vitesse" ? s.SpeedLevel : -1;
            if (level < 0) return "Amélioration inconnue";
            if (level >= GameConfig.ShipMaxLevel) return "Niveau maximal";
            long cost = ShipUpgradeCost(level);
            if (Credits < cost) return "Crédits insuffisants";
            Credits -= cost;
            if (kind == "cargo") s.CargoLevel++; else s.SpeedLevel++;
            s.InvestedCents += cost;
            return null;
        }

        /// <summary>Nombre de vaisseaux (hors exception) en mission de minage libre sur ce gisement ou affectés automatiquement à celui-ci.</summary>
        public int FreeMiners(int planetId, int depositIndex, int exceptShipId = -1)
        {
            int n = 0;
            foreach (var s in Ships)
            {
                if (s.Id == exceptShipId) continue;
                bool active = s.State != ShipState.Docked && s.Mission == ShipMission.Mine && s.TargetPlanetId == planetId && s.TargetDepositIndex == depositIndex;
                bool assigned = s.Auto == AutoMode.Mine && s.AutoPlanetId == planetId && s.AutoDepositIndex == depositIndex;
                if (active || assigned) n++;
            }
            return n;
        }

        /// <summary>Mission de minage libre : le vaisseau extrait lui-même sur un gisement (sauf alliance hostile).</summary>
        public string StartMission(int shipId, int planetId, int depositIndex, int destPlanetId = -1)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var ship = Ships[shipId];
            if (ship.State != ShipState.Docked) return "Vaisseau indisponible";
            if (planetId < 0 || planetId >= Universe.Planets.Count) return "Planète inconnue";
            var planet = Universe.Planets[planetId];
            if (depositIndex < 0 || depositIndex >= planet.Deposits.Count) return "Gisement inconnu";
            { var err = AccessError(planetId); if (err != null) return err; }
            if (FreeMiners(planetId, depositIndex, shipId) >= GameConfig.MaxFreeMinersPerDeposit) return "Gisement saturé";
            int dest = destPlanetId >= 0 ? destPlanetId : ship.AutoDestPlanetId;
            { var derr = DestinationError(dest); if (derr != null) return derr; }
            { var ferr = ChargeFuel(ship, Universe.TravelTicks(ship.LocationPlanetId, planetId, ship.Speed), Universe.TravelTicks(planetId, dest, ship.Speed)); if (ferr != null) return ferr; }
            ship.DestPlanetId = dest;
            ship.Mission = ShipMission.Mine;
            ship.TargetPlanetId = planetId;
            ship.TargetDepositIndex = depositIndex;
            ship.TargetMineId = -1;
            ship.PendingLoad = 0;
            ship.CargoResourceId = planet.Deposits[depositIndex].ResourceId;
            ship.CargoQty = 0;
            ship.MiningFrac = 0;
            ship.TicksRemaining = Universe.TravelTicks(ship.LocationPlanetId, planetId, ship.Speed);
            ship.State = ShipState.ToSite;
            return null;
        }

        /// <summary>Mission logistique : le vaisseau va chercher le contenu de l'entrepôt d'une mine et le ramène à la capitale.</summary>
        public string StartHaul(int shipId, int mineId, int destPlanetId = -1)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var ship = Ships[shipId];
            if (ship.State != ShipState.Docked) return "Vaisseau indisponible";
            if (mineId < 0 || mineId >= Mines.Count) return "Mine inconnue";
            var m = Mines[mineId];
            if (!m.IsBuilt) return "Mine non construite";
            if (m.Warehouse <= 0) return "Entrepôt vide";
            { var err = AccessError(m.PlanetId); if (err != null) return err; }
            int dest = destPlanetId >= 0 ? destPlanetId : ship.AutoDestPlanetId;
            { var derr = DestinationError(dest); if (derr != null) return derr; }
            { var ferr = ChargeFuel(ship, Universe.TravelTicks(ship.LocationPlanetId, m.PlanetId, ship.Speed), Universe.TravelTicks(m.PlanetId, dest, ship.Speed)); if (ferr != null) return ferr; }
            int take = Math.Min(ship.CargoCapacity, m.Warehouse);
            m.Warehouse -= take;
            ship.DestPlanetId = dest;
            ship.Mission = ShipMission.Haul;
            ship.TargetMineId = mineId;
            ship.TargetPlanetId = m.PlanetId;
            ship.PendingLoad = take;
            ship.CargoResourceId = Universe.Planets[m.PlanetId].Deposits[m.DepositIndex].ResourceId;
            ship.CargoQty = 0;
            ship.TicksRemaining = Universe.TravelTicks(ship.LocationPlanetId, m.PlanetId, ship.Speed);
            ship.State = ShipState.ToSite;
            return null;
        }

        public string SetAutoMine(int shipId, int planetId, int depositIndex, int destPlanetId = -1)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            if (planetId < 0 || planetId >= Universe.Planets.Count) return "Planète inconnue";
            if (depositIndex < 0 || depositIndex >= Universe.Planets[planetId].Deposits.Count) return "Gisement inconnu";
            var s = Ships[shipId];
            s.Auto = AutoMode.Mine; s.AutoPlanetId = planetId; s.AutoDepositIndex = depositIndex;
            if (destPlanetId >= 0) s.AutoDestPlanetId = destPlanetId;
            return null;
        }

        public string SetAutoHaul(int shipId, int mineId, int destPlanetId = -1)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            if (mineId < 0 || mineId >= Mines.Count) return "Mine inconnue";
            var s = Ships[shipId];
            s.Auto = AutoMode.Haul; s.AutoMineId = mineId;
            if (destPlanetId >= 0) s.AutoDestPlanetId = destPlanetId;
            return null;
        }

        /// <summary>Choisit la capitale où le vaisseau livrera désormais ses cargaisons en mode automatique.</summary>
        public string SetDestination(int shipId, int destPlanetId)
        {
            if (shipId < 0 || shipId >= Ships.Count) return "Vaisseau inconnu";
            var err = DestinationError(destPlanetId);
            if (err != null) return err;
            Ships[shipId].AutoDestPlanetId = destPlanetId;
            return null;
        }

        public string DestinationError(int destPlanetId)
        {
            if (!ExchangePlanets.Contains(destPlanetId)) return "Destination inconnue : ce n'est pas une capitale";
            return AccessError(destPlanetId) == null ? null : "Bourse de destination inaccessible : " + AccessError(destPlanetId);
        }

        public void ClearAuto(int shipId) { if (shipId >= 0 && shipId < Ships.Count) Ships[shipId].Auto = AutoMode.None; }

        // ---------- Concessions et mines ----------

        public long ConcessionPrice(int planetId, int depositIndex)
        {
            var d = Universe.Planets[planetId].Deposits[depositIndex];
            long value = d.Remaining * ResourceCatalog.All[d.ResourceId].BasePrice;
            return Discounted(Math.Max(1, value / GameConfig.ConcessionDivisor), planetId);
        }

        /// <summary>Raison pour laquelle une concession ne peut pas être achetée (hors crédits), ou null.</summary>
        public string ConcessionError(int planetId, int depositIndex)
        {
            if (planetId < 0 || planetId >= Universe.Planets.Count) return "Planète inconnue";
            var planet = Universe.Planets[planetId];
            if (depositIndex < 0 || depositIndex >= planet.Deposits.Count) return "Gisement inconnu";
            var dep = planet.Deposits[depositIndex];
            if (dep.Remaining <= 0) return "Gisement épuisé";
            { var err = AccessError(planetId); if (err != null) return err; }
            if (dep.Premium && planet.OwnerId >= 0 && TierOf(Alliances[planet.OwnerId]) < RepTier.Friendly)
                return "Gisement réservé aux amis de l'alliance";
            if (Mines.Exists(m => m.PlanetId == planetId && m.DepositIndex == depositIndex)) return "Concession déjà acquise";
            return null;
        }

        /// <summary>Achète le droit exclusif d'exploiter un gisement. La mine reste à construire (UpgradeMine).</summary>
        public string BuyConcession(int planetId, int depositIndex)
        {
            var err = ConcessionError(planetId, depositIndex);
            if (err != null) return err;
            long price = ConcessionPrice(planetId, depositIndex);
            if (Credits < price) return "Crédits insuffisants";
            Credits -= price;
            Mines.Add(new Mine { Id = Mines.Count, PlanetId = planetId, DepositIndex = depositIndex, InvestedCents = price });
            return null;
        }

        /// <summary>Rendement de la mine en pourcents : type de planète et gisement premium.</summary>
        public int YieldPercent(int planetId, int depositIndex)
        {
            var planet = Universe.Planets[planetId];
            int y = GameConfig.TypeYieldPercent[(int)planet.Type];
            if (planet.Deposits[depositIndex].Premium) y = y * GameConfig.PremiumYieldPercent / 100;
            return y;
        }

        /// <summary>Coût (centimes, avant remise d'alliance) du passage de level à level + 1, selon la ressource et le type de planète.</summary>
        public long MineCost(int planetId, int depositIndex, int level)
        {
            var planet = Universe.Planets[planetId];
            int res = planet.Deposits[depositIndex].ResourceId;
            return (long)GameConfig.MineCostFactor * ResourceCatalog.All[res].BasePrice * (level + 1) * GameConfig.TypeCostPercent[(int)planet.Type] / 100;
        }

        public long UpgradeCostOf(Mine m) => MineCost(m.PlanetId, m.DepositIndex, m.Level);

        /// <summary>Construit la mine (niveau 0 vers 1, avec délai) ou la fait monter de niveau.</summary>
        public string UpgradeMine(int mineId)
        {
            if (mineId < 0 || mineId >= Mines.Count) return "Mine inconnue";
            var m = Mines[mineId];
            if (m.Level >= 1 && !m.IsBuilt) return "Mine en construction";
            if (m.Level >= GameConfig.MineMaxLevel) return "Niveau maximal";
            { var err = AccessError(m.PlanetId); if (err != null) return err; }
            long cost = Discounted(UpgradeCostOf(m), m.PlanetId);
            if (Credits < cost) return "Crédits insuffisants";
            Credits -= cost;
            m.Level++;
            m.InvestedCents += cost;
            if (m.Level == 1) m.BuildTicksRemaining = GameConfig.MineBuildTicks;
            return null;
        }

        // ---------- Simulation ----------

        /// <summary>
        /// Ordre fixe par tick : quotas, mines (par id), vaisseaux (par id), ordres de vente, tâches quotidiennes
        /// (entretien, guerre, raids sur les mines), puis bourse. L'ordre garantit le déterminisme.
        /// </summary>
        public void Step()
        {
            if (Outcome != GameOutcome.Ongoing) return;
            Tick++;
            foreach (var p in Universe.Planets)
                foreach (var d in p.Deposits) d.UsedThisTick = 0;

            foreach (var m in Mines) StepMine(m);
            foreach (var s in Ships) { StepShip(s); CheckShipRaid(s); }

            if (Tick % GameConfig.OrderIntervalTicks == 0) ProcessOrders();
            if (Tick % GameConfig.TicksPerDay == 0)
            {
                PayUpkeep();
                DailyEvents();
                DailyWar();
                DailyThreat();
                DailyFlows();
                DailyFuel();
                DailyMineRaids();
                CheckOutcome();
            }

            foreach (var ex in Exchanges) ex.Tick(MarketRng, Tick);
        }

        public void Run(long ticks)
        {
            for (long i = 0; i < ticks; i++) Step();
        }

        private static int Accumulate(ref int frac, int rateMilli)
        {
            frac += rateMilli;
            int units = frac / 1000;
            frac -= units * 1000;
            return units;
        }

        private int Extract(Deposit d, int wanted)
        {
            long n = Math.Min(wanted, Math.Min(d.Remaining, d.MaxExtractPerTick - d.UsedThisTick));
            if (n <= 0) return 0;
            d.Remaining -= n;
            d.UsedThisTick += (int)n;
            TotalExtracted += n;
            return (int)n;
        }

        private void StepMine(Mine m)
        {
            if (m.Level >= 1 && m.BuildTicksRemaining > 0)
            {
                m.BuildTicksRemaining--;
                return;
            }
            if (!m.IsBuilt) return;
            if (Universe.Planets[m.PlanetId].Destroyed || IsQuarantined(m.PlanetId)) { m.Idle = true; return; }
            var d = Universe.Planets[m.PlanetId].Deposits[m.DepositIndex];
            int units = Accumulate(ref m.ProdFrac, (int)((long)m.RateMilli * ResourceCatalog.All[d.ResourceId].HardnessPermille / 1000 * YieldPercent(m.PlanetId, m.DepositIndex) / 100));
            int free = m.Capacity - m.Warehouse;
            int got = (units > 0 && free > 0) ? Extract(d, Math.Min(units, free)) : 0;
            if (got > 0)
            {
                // Redevance au propriétaire de la planète, en millièmes d'unité pour éviter la perte par arrondi.
                m.RoyaltyAcc += got * Perks.RoyaltyPercent(TierFor(m.PlanetId)) * 10;
                int tax = Math.Min(got, m.RoyaltyAcc / 1000);
                m.RoyaltyAcc -= tax * 1000;
                TotalTaxed += tax;
                m.Warehouse += got - tax;
            }
            m.Idle = got == 0 && (d.Remaining <= 0 || free <= 0);
        }

        private void StepShip(Ship s)
        {
            switch (s.State)
            {
                case ShipState.Docked:
                    if (s.DockCooldown > 0) s.DockCooldown--;
                    TryAuto(s);
                    break;
                case ShipState.ToSite:
                    if (--s.TicksRemaining > 0) break;
                    if (s.Mission == ShipMission.Mine)
                    {
                        s.State = ShipState.Mining;
                    }
                    else
                    {
                        if (Universe.Planets[s.TargetPlanetId].Destroyed)
                        {
                            TotalDestroyed += s.PendingLoad; // chargement réservé perdu avec la planète
                            s.PendingLoad = 0;
                        }
                        s.CargoQty = s.PendingLoad;
                        s.PendingLoad = 0;
                        s.State = ShipState.Returning;
                        s.TicksRemaining = Universe.TravelTicks(s.TargetPlanetId, s.DestPlanetId, s.Speed);
                    }
                    break;
                case ShipState.Mining:
                {
                    var d = Universe.Planets[s.TargetPlanetId].Deposits[s.TargetDepositIndex];
                    int free = s.CargoCapacity - s.CargoQty;
                    int units = Accumulate(ref s.MiningFrac, GameConfig.ShipMiningRateMilli * ResourceCatalog.All[d.ResourceId].HardnessPermille / 1000);
                    if (units > 0 && free > 0) s.CargoQty += Extract(d, Math.Min(units, free));
                    if (s.CargoQty >= s.CargoCapacity || d.Remaining <= 0)
                    {
                        s.State = ShipState.Returning;
                        s.TicksRemaining = Universe.TravelTicks(s.TargetPlanetId, s.DestPlanetId, s.Speed);
                    }
                    break;
                }
                case ShipState.Returning:
                    if (--s.TicksRemaining <= 0) Unload(s);
                    break;
            }
        }

        private void TryAuto(Ship s)
        {
            if (s.Auto == AutoMode.Mine)
            {
                StartMission(s.Id, s.AutoPlanetId, s.AutoDepositIndex);
            }
            else if (s.Auto == AutoMode.Haul && s.AutoMineId >= 0 && s.AutoMineId < Mines.Count)
            {
                // On n'envoie un vaisseau que si l'entrepôt peut remplir au moins la moitié de la soute.
                var m = Mines[s.AutoMineId];
                if (m.Warehouse >= Math.Min(s.CargoCapacity / 2, m.Capacity)) StartHaul(s.Id, s.AutoMineId);
            }
        }

        /// <summary>
        /// Livraison à la capitale visée. Si sa bourse est devenue inaccessible en route (alliance hostile, menace,
        /// quarantaine), le vaisseau est dérouté vers le port franc, qui est toujours ouvert.
        /// </summary>
        private void Unload(Ship s)
        {
            if (s.DestPlanetId != CapitalId && (!ExchangePlanets.Contains(s.DestPlanetId) || AccessError(s.DestPlanetId) != null))
            {
                AddLog($"{s.Name} dérouté vers le port franc : bourse de {Universe.Planets[s.DestPlanetId].Name} fermée");
                s.TicksRemaining = Universe.TravelTicks(s.DestPlanetId, CapitalId, s.Speed);
                s.DestPlanetId = CapitalId;
                return; // reste en état Returning
            }
            int ex = ExchangePlanets.IndexOf(s.DestPlanetId);
            if (s.Mission == ShipMission.Trade && s.CargoQty > 0 && ex >= 0)
            {
                long proceeds = Exchanges[ex].Sell(s.CargoResourceId, s.CargoQty, ExchangeFeeBp(ex));
                Credits += proceeds; TotalRevenue += proceeds; TotalSold += s.CargoQty;
                s.LastTradeProfit = proceeds - s.CargoCostCents;
                TotalTradeProfit += s.LastTradeProfit; TradeTrips++;
                s.CargoQty = 0; s.CargoCostCents = 0;
            }
            if (s.Mission == ShipMission.Trade) s.DockCooldown = GameConfig.TradeTurnaroundTicks;
            if (s.CargoQty > 0 && s.CargoResourceId >= 0 && ex >= 0) Inventories[ex][s.CargoResourceId] += s.CargoQty;
            s.CargoQty = 0;
            s.CargoResourceId = -1;
            s.LocationPlanetId = s.DestPlanetId;
            s.State = ShipState.Docked;
        }

        private void PayUpkeep()
        {
            long cost = Ships.Count * GameConfig.ShipUpkeepPerDay;
            foreach (var m in Mines)
                if (m.IsBuilt) cost += GameConfig.MineUpkeepPerDayPerLevel * m.Level + GameConfig.SecurityUpkeepPerLevel * m.SecurityLevel;
            foreach (var sh in Ships) cost += GameConfig.SecurityUpkeepPerLevel * sh.EscortLevel;
            Credits -= cost; // peut devenir négatif : la gestion de la faillite reste à définir
        }

        /// <summary>Unités extraites non encore vendues, volées ou prélevées : soutes, réservations, entrepôts, stock de la capitale.</summary>
        public long UnitsInStock()
        {
            long n = 0;
            foreach (var s in Ships) n += s.CargoQty + s.PendingLoad;
            foreach (var m in Mines) n += m.Warehouse;
            foreach (var inv in Inventories) foreach (var q in inv) n += q;
            return n;
        }

        /// <summary>Valeur du stock du joueur au prix courant de la bourse (centimes), avant frais et glissement.</summary>
        public long InventoryValue()
        {
            long v = 0;
            for (int e = 0; e < Exchanges.Count; e++)
                for (int i = 0; i < Inventories[e].Length; i++) v += Inventories[e][i] * Exchanges[e].Price(i);
            return v;
        }

        // ---------- Alliances ----------

        private static readonly string[] AllianceNames = { "Concorde Stellaire", "Ligue des Confins" };

        private void InitAlliances()
        {
            for (int i = 0; i < GameConfig.AllianceCount; i++)
                Alliances.Add(new Alliance
                {
                    Id = i,
                    Name = AllianceNames[i],
                    BasePower = AllianceRng.NextInt((int)GameConfig.AllianceBasePowerMin, (int)GameConfig.AllianceBasePowerMax + 1),
                });
            Alliances[0].Enemies.Add(1);
            Alliances[1].Enemies.Add(0);
            // Contrôle initial par système : environ un tiers de systèmes neutres, le reste réparti entre alliances.
            foreach (var sys in Universe.Systems)
            {
                int owner = AllianceRng.NextInt(0, 3) - 1; // -1, 0, 1
                foreach (int pid in sys.PlanetIds) Universe.Planets[pid].OwnerId = owner;
            }
            Universe.Planets[CapitalId].OwnerId = -1; // port franc
            // Chaque alliance a une capitale : sa première planète, ou à défaut une planète neutre qu'on lui attribue.
            foreach (var a in Alliances)
            {
                var own = Universe.Planets.FindLast(p => p.OwnerId == a.Id && p.Id != CapitalId);
                if (own == null)
                {
                    own = Universe.Planets.Find(p => p.OwnerId == -1 && p.Id != CapitalId && !Alliances.Exists(x => x.CapitalPlanetId == p.Id));
                    own.OwnerId = a.Id;
                }
                a.CapitalPlanetId = own.Id;
            }
            foreach (var p in Universe.Planets) p.Garrison = MaxGarrison(p);
        }

        /// <summary>Palier du joueur auprès d'une alliance. Une alliance fondée par une sécession financée garantit au moins le palier Ami.</summary>
        public RepTier TierOf(Alliance a)
        {
            var t = Perks.Tier(a.Reputation);
            return a.FoundedByPlayer && t < RepTier.Friendly ? RepTier.Friendly : t;
        }

        public RepTier TierFor(int planetId)
        {
            int owner = Universe.Planets[planetId].OwnerId;
            if (owner == GameConfig.ThreatOwnerId) return RepTier.Hostile;
            return owner < 0 ? RepTier.Neutral : TierOf(Alliances[owner]);
        }

        /// <summary>Frais de la bourse : base, réduits par le meilleur palier d'amitié avec une alliance encore active.</summary>
        public int ExchangeFeeBp()
        {
            int bonus = 0;
            foreach (var a in Alliances)
                if (a.Alive) bonus = Math.Max(bonus, Perks.ExchangeFeeBonusBp(TierOf(a)));
            return Math.Max(GameConfig.MinFeeBasisPoints, GameConfig.FeeBasisPoints - bonus);
        }

        public bool IsCapital(int planetId) => ExchangePlanets.Contains(planetId);

        /// <summary>
        /// Frais de la bourse d'une alliance : selon le palier du joueur auprès du propriétaire actuel de la capitale
        /// (Ami et Allié réduisent, Méfiant majore). Le port franc applique le meilleur palier d'amitié, voir ExchangeFeeBp().
        /// </summary>
        public int ExchangeFeeBp(int exchangeId)
        {
            if (exchangeId <= 0) return ExchangeFeeBp();
            if (ExchangePlanets[exchangeId] < 0) return GameConfig.FeeBasisPoints;
            int owner = Universe.Planets[ExchangePlanets[exchangeId]].OwnerId;
            if (owner < 0) return GameConfig.FeeBasisPoints;
            var t = TierOf(Alliances[owner]);
            int bp = GameConfig.FeeBasisPoints - Perks.ExchangeFeeBonusBp(t) + (t == RepTier.Wary ? 100 : 0);
            return Math.Max(GameConfig.MinFeeBasisPoints, bp);
        }

        /// <summary>Gain de réputation selon le cumul investi (racine carrée du total), pour qu'un fractionnement des dons ne rapporte pas plus.</summary>
        private int RepGainFor(Alliance a, long amountCents)
        {
            int before = Universe.ISqrt(a.CumulativeInvested / 100);
            a.CumulativeInvested += amountCents;
            return Universe.ISqrt(a.CumulativeInvested / 100) - before;
        }

        public bool IsQuarantined(int planetId) => Tick < Universe.Planets[planetId].QuarantineUntil;

        /// <summary>Message d'erreur si le joueur ne peut pas opérer sur cette planète (alliance hostile, menace, quarantaine), sinon null.</summary>
        public string AccessError(int planetId)
        {
            if (Universe.Planets[planetId].Destroyed) return "Planète détruite";
            if (!TradeAllowed(planetId)) return Universe.Planets[planetId].OwnerId == GameConfig.ThreatOwnerId ? "Planète tenue par la menace" : "Accès refusé : alliance hostile";
            if (IsQuarantined(planetId)) return "Planète en quarantaine";
            return null;
        }

        public bool TradeAllowed(int planetId) => planetId == CapitalId || Perks.TradeAllowed(TierFor(planetId));
        public long Discounted(long price, int planetId) => price * (100 - Perks.DiscountPercent(TierFor(planetId))) / 100;

        /// <summary>
        /// Investit dans une alliance : l'argent est perdu, la puissance de l'alliance augmente
        /// (donc ses conquêtes), la réputation monte chez elle et baisse chez les rivales.
        /// </summary>
        public string Invest(int allianceId, long amountCents)
        {
            if (allianceId < 0 || allianceId >= Alliances.Count) return "Alliance inconnue";
            if (amountCents <= 0) return "Montant invalide";
            if (!Alliances[allianceId].Alive) return "Alliance éliminée";
            if (Credits < amountCents) return "Crédits insuffisants";
            Credits -= amountCents;
            FundedAlliances += amountCents;
            var a = Alliances[allianceId];
            a.PlayerInvested += amountCents;
            int gain = RepGainFor(a, amountCents);
            a.Reputation = Math.Min(GameConfig.ReputationMax, a.Reputation + gain);
            int loss = gain * GameConfig.RivalPenaltyPercent / 100;
            foreach (var other in Alliances)
                if (a.Enemies.Contains(other.Id))
                    other.Reputation = Math.Max(GameConfig.ReputationMin, other.Reputation - loss);
            return null;
        }
    }
}
