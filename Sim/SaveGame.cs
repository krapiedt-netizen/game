using System;
using System.Collections.Generic;
using System.IO;

namespace SpaceTrader.Sim
{
    /// <summary>
    /// Sauvegarde binaire complète de l'état de la partie, sans dépendance au moteur ni réflexion.
    /// Format : "STRD", version, charge utile, puis une somme de contrôle FNV-1a 64 bits de l'ensemble.
    /// L'état des cinq générateurs aléatoires est inclus : une partie chargée évolue exactement comme l'originale.
    /// Aucune horloge réelle n'est enregistrée (pas de progression hors ligne).
    /// </summary>
    public static class SaveGame
    {
        public const int Version = 5;
        private const uint Magic = 0x44525453; // "STRD" en little endian
        private const int MaxCount = 1_000_000;

        // ---------- API ----------

        public static byte[] ToBytes(GameState g)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
                {
                    w.Write(Magic);
                    w.Write(Version);
                    WriteState(w, g);
                }
                var body = ms.ToArray();
                ms.Write(BitConverter.GetBytes(Checksum(body)), 0, 8);
                return ms.ToArray();
            }
        }

        public static GameState FromBytes(byte[] data)
        {
            if (data == null || data.Length < 16) throw new InvalidDataException("Sauvegarde vide ou tronquée");
            int bodyLen = data.Length - 8;
            ulong expected = BitConverter.ToUInt64(data, bodyLen);
            var body = new byte[bodyLen];
            Array.Copy(data, body, bodyLen);
            if (Checksum(body) != expected) throw new InvalidDataException("Sauvegarde corrompue (somme de contrôle)");
            try
            {
                using (var r = new BinaryReader(new MemoryStream(body)))
                {
                    if (r.ReadUInt32() != Magic) throw new InvalidDataException("Ce n'est pas une sauvegarde de ce jeu");
                    int version = r.ReadInt32();
                    if (version != Version) throw new InvalidDataException("Version de sauvegarde non prise en charge : " + version);
                    var g = ReadState(r);
                    if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Données en trop dans la sauvegarde");
                    return g;
                }
            }
            catch (EndOfStreamException e) { throw new InvalidDataException("Sauvegarde tronquée", e); }
        }

        /// <summary>Empreinte de l'état complet : deux états identiques ont la même empreinte (utile pour les tests).</summary>
        public static ulong StateHash(GameState g) => Checksum(ToBytes(g));

        private static ulong Checksum(byte[] b)
        {
            ulong h = 14695981039346656037UL;
            foreach (byte x in b) { h ^= x; h *= 1099511628211UL; }
            return h;
        }

        // ---------- Écriture ----------

        private static void WriteState(BinaryWriter w, GameState g)
        {
            w.Write(g.Seed); w.Write(g.Tick); w.Write(g.Credits);
            w.Write(g.ScenarioEnabled); w.Write((int)g.Outcome); w.Write(g.OutcomeText ?? ""); w.Write(g.ConquestRounds);
            w.Write(g.TotalExtracted); w.Write(g.TotalSold); w.Write(g.TotalStolen); w.Write(g.TotalTaxed); w.Write(g.TotalDestroyed); w.Write(g.TotalRevenue);
            w.Write(g.TotalFuelUnits); w.Write(g.TotalFuelCost); w.Write(g.FuelProdMultPermille); w.Write(g.DepressionLevel);
            w.Write(g.FundedAlliances); w.Write(g.FundedCoalition); w.Write(g.FundedSeparatists);
            w.Write(g.TotalBought); w.Write(g.TotalTradeProfit); w.Write(g.TradeTrips);
            WriteRng(w, g.MarketRng); WriteRng(w, g.EventRng); WriteRng(w, g.AllianceRng); WriteRng(w, g.PirateRng); WriteRng(w, g.ScenarioRng);

            WriteUniverse(w, g.Universe);
            w.Write(g.Exchanges.Count);
            for (int x = 0; x < g.Exchanges.Count; x++)
            {
                w.Write(g.ExchangePlanets[x]); w.Write(g.FuelQuota[x]);
                WriteExchange(w, g.Exchanges[x]);
                w.Write(g.Inventories[x].Length);
                foreach (long q in g.Inventories[x]) w.Write(q);
            }

            w.Write(g.Ships.Count);
            foreach (var s in g.Ships) WriteShip(w, s);
            w.Write(g.Mines.Count);
            foreach (var m in g.Mines) WriteMine(w, m);
            w.Write(g.SellOrders.Count);
            foreach (var o in g.SellOrders) { w.Write(o.ExchangeId); w.Write(o.ResourceId); w.Write(o.MinPrice); w.Write(o.KeepQty); }
            w.Write(g.Alliances.Count);
            foreach (var a in g.Alliances) WriteAlliance(w, a);
            w.Write(g.Log.Count);
            foreach (var l in g.Log) w.Write(l);

            w.Write(g.Timeline.Count);
            foreach (var e in g.Timeline) { w.Write(e.Day); w.Write((int)e.Kind); w.Write(e.Fired); }
            w.Write(g.Movements.Count);
            foreach (var m in g.Movements) { w.Write(m.PlanetId); w.Write(m.ParentId); w.Write(m.Strength); w.Write(m.FundedCents); w.Write(m.EndTick); w.Write(m.Resolved); }
            w.Write((int)g.ThreatType); w.Write(g.ThreatArrivalDay); w.Write(g.ThreatArrived); w.Write(g.ThreatPower);
        }

        private static void WriteRng(BinaryWriter w, Rng r) { foreach (ulong x in r.GetState()) w.Write(x); }

        private static void WriteUniverse(BinaryWriter w, Universe u)
        {
            w.Write(u.Seed);
            w.Write(u.Systems.Count);
            foreach (var s in u.Systems)
            {
                w.Write(s.Id); w.Write(s.Name); w.Write(s.X); w.Write(s.Y);
                w.Write(s.PlanetIds.Count);
                foreach (int id in s.PlanetIds) w.Write(id);
            }
            w.Write(u.Planets.Count);
            foreach (var p in u.Planets)
            {
                w.Write(p.Id); w.Write(p.SystemId); w.Write(p.Name); w.Write((int)p.Type);
                w.Write(p.OwnerId); w.Write(p.Garrison); w.Write(p.Destroyed); w.Write(p.QuarantineUntil); w.Write(p.LastAttackedTick); w.Write(p.BaseDangerPpm);
                w.Write(p.Deposits.Count);
                foreach (var d in p.Deposits) { w.Write(d.ResourceId); w.Write(d.Remaining); w.Write(d.MaxExtractPerTick); w.Write(d.UsedThisTick); w.Write(d.Premium); }
            }
        }

        private static void WriteExchange(BinaryWriter w, Market m)
        {
            w.Write(m.Entries.Length);
            foreach (var e in m.Entries)
            {
                w.Write(e.ResourceId); w.Write(e.BasePrice); w.Write(e.Demand); w.Write(e.Stock); w.Write(e.EquilibriumPermille);
                w.Write(e.VolatilityPermille); w.Write(e.DemandMultPermille); w.Write(e.DepressionMultPermille); w.Write(e.HistoryCount); w.Write(e.HistoryHead);
                w.Write(e.History.Length);
                foreach (long h in e.History) w.Write(h);
            }
        }

        private static void WriteShip(BinaryWriter w, Ship s)
        {
            w.Write(s.Id); w.Write(s.Name); w.Write(s.InvestedCents); w.Write(s.CargoLevel); w.Write(s.SpeedLevel); w.Write(s.EscortLevel);
            w.Write((int)s.State); w.Write((int)s.Mission); w.Write(s.TargetPlanetId); w.Write(s.TargetDepositIndex); w.Write(s.TargetMineId);
            w.Write(s.TicksRemaining); w.Write(s.PendingLoad); w.Write(s.CargoResourceId); w.Write(s.CargoQty); w.Write(s.MiningFrac);
            w.Write((int)s.Auto); w.Write(s.AutoPlanetId); w.Write(s.AutoDepositIndex); w.Write(s.AutoMineId);
            w.Write(s.LocationPlanetId); w.Write(s.DestPlanetId); w.Write(s.AutoDestPlanetId);
            w.Write((int)s.Role); w.Write(s.CargoCostCents); w.Write(s.LastTradeProfit); w.Write(s.DockCooldown);
        }

        private static void WriteMine(BinaryWriter w, Mine m)
        {
            w.Write(m.Id); w.Write(m.PlanetId); w.Write(m.DepositIndex); w.Write(m.InvestedCents); w.Write(m.Level); w.Write(m.BuildTicksRemaining);
            w.Write(m.Warehouse); w.Write(m.SecurityLevel); w.Write(m.ProdFrac); w.Write(m.RoyaltyAcc); w.Write(m.Idle);
        }

        private static void WriteAlliance(BinaryWriter w, Alliance a)
        {
            w.Write(a.Id); w.Write(a.Name); w.Write(a.BasePower); w.Write(a.PlayerInvested); w.Write(a.CumulativeInvested);
            w.Write(a.Reputation); w.Write(a.Alive); w.Write(a.FoundedByPlayer); w.Write(a.CapitalPlanetId); w.Write(a.CapitalVacantSince); w.Write(a.CapitalAlerted);
            var enemies = new List<int>(a.Enemies);
            enemies.Sort(); // ordre stable : mêmes octets pour un même état
            w.Write(enemies.Count);
            foreach (int e in enemies) w.Write(e);
        }

        // ---------- Lecture ----------

        private static int Count(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > MaxCount) throw new InvalidDataException("Taille invalide dans la sauvegarde");
            return n;
        }

        private static T CheckEnum<T>(int v) where T : struct
        {
            if (!Enum.IsDefined(typeof(T), v)) throw new InvalidDataException("Valeur invalide dans la sauvegarde");
            return (T)(object)v;
        }

        private static GameState ReadState(BinaryReader r)
        {
            var g = new GameState();
            g.Seed = r.ReadUInt64(); g.Tick = r.ReadInt64(); g.Credits = r.ReadInt64();
            g.ScenarioEnabled = r.ReadBoolean(); g.Outcome = CheckEnum<GameOutcome>(r.ReadInt32()); g.OutcomeText = r.ReadString(); g.ConquestRounds = r.ReadInt32();
            g.TotalExtracted = r.ReadInt64(); g.TotalSold = r.ReadInt64(); g.TotalStolen = r.ReadInt64(); g.TotalTaxed = r.ReadInt64();
            g.TotalDestroyed = r.ReadInt64(); g.TotalRevenue = r.ReadInt64();
            g.TotalFuelUnits = r.ReadInt64(); g.TotalFuelCost = r.ReadInt64(); g.FuelProdMultPermille = r.ReadInt32(); g.DepressionLevel = r.ReadInt32();
            g.FundedAlliances = r.ReadInt64(); g.FundedCoalition = r.ReadInt64(); g.FundedSeparatists = r.ReadInt64();
            g.TotalBought = r.ReadInt64(); g.TotalTradeProfit = r.ReadInt64(); g.TradeTrips = r.ReadInt32();
            g.MarketRng = ReadRng(r); g.EventRng = ReadRng(r); g.AllianceRng = ReadRng(r); g.PirateRng = ReadRng(r); g.ScenarioRng = ReadRng(r);

            g.Universe = ReadUniverse(r);
            for (int x = 0, nx = Count(r); x < nx; x++)
            {
                g.ExchangePlanets.Add(r.ReadInt32()); g.FuelQuota.Add(r.ReadInt64());
                g.Exchanges.Add(ReadExchange(r));
                int inv = Count(r);
                var arr = new long[inv];
                for (int i = 0; i < inv; i++) arr[i] = r.ReadInt64();
                g.Inventories.Add(arr);
            }

            for (int i = 0, n = Count(r); i < n; i++) g.Ships.Add(ReadShip(r));
            for (int i = 0, n = Count(r); i < n; i++) g.Mines.Add(ReadMine(r));
            for (int i = 0, n = Count(r); i < n; i++) g.SellOrders.Add(new SellOrder { ExchangeId = r.ReadInt32(), ResourceId = r.ReadInt32(), MinPrice = r.ReadInt64(), KeepQty = r.ReadInt32() });
            for (int i = 0, n = Count(r); i < n; i++) g.Alliances.Add(ReadAlliance(r));
            for (int i = 0, n = Count(r); i < n; i++) g.Log.Add(r.ReadString());

            for (int i = 0, n = Count(r); i < n; i++)
                g.Timeline.Add(new ScheduledEvent { Day = r.ReadInt32(), Kind = CheckEnum<ScenarioKind>(r.ReadInt32()), Fired = r.ReadBoolean() });
            for (int i = 0, n = Count(r); i < n; i++)
                g.Movements.Add(new Separatism { PlanetId = r.ReadInt32(), ParentId = r.ReadInt32(), Strength = r.ReadInt32(), FundedCents = r.ReadInt64(), EndTick = r.ReadInt64(), Resolved = r.ReadBoolean() });
            g.ThreatType = CheckEnum<ThreatKind>(r.ReadInt32()); g.ThreatArrivalDay = r.ReadInt32(); g.ThreatArrived = r.ReadBoolean(); g.ThreatPower = r.ReadInt64();

            Validate(g);
            return g;
        }

        private static Rng ReadRng(BinaryReader r)
        {
            var rng = new Rng(0);
            var st = new ulong[4];
            for (int i = 0; i < 4; i++) st[i] = r.ReadUInt64();
            rng.SetState(st);
            return rng;
        }

        private static Universe ReadUniverse(BinaryReader r)
        {
            var u = new Universe { Seed = r.ReadUInt64() };
            for (int i = 0, n = Count(r); i < n; i++)
            {
                var s = new StarSystem { Id = r.ReadInt32(), Name = r.ReadString(), X = r.ReadInt32(), Y = r.ReadInt32() };
                for (int j = 0, m = Count(r); j < m; j++) s.PlanetIds.Add(r.ReadInt32());
                u.Systems.Add(s);
            }
            for (int i = 0, n = Count(r); i < n; i++)
            {
                var p = new Planet { Id = r.ReadInt32(), SystemId = r.ReadInt32(), Name = r.ReadString(), Type = CheckEnum<PlanetType>(r.ReadInt32()) };
                p.OwnerId = r.ReadInt32(); p.Garrison = r.ReadInt32(); p.Destroyed = r.ReadBoolean();
                p.QuarantineUntil = r.ReadInt64(); p.LastAttackedTick = r.ReadInt64(); p.BaseDangerPpm = r.ReadInt32();
                for (int j = 0, m = Count(r); j < m; j++)
                    p.Deposits.Add(new Deposit { ResourceId = r.ReadInt32(), Remaining = r.ReadInt64(), MaxExtractPerTick = r.ReadInt32(), UsedThisTick = r.ReadInt32(), Premium = r.ReadBoolean() });
                u.Planets.Add(p);
            }
            return u;
        }

        private static Market ReadExchange(BinaryReader r)
        {
            var entries = new MarketEntry[Count(r)];
            for (int i = 0; i < entries.Length; i++)
            {
                var e = new MarketEntry
                {
                    ResourceId = r.ReadInt32(), BasePrice = r.ReadInt64(), Demand = r.ReadInt32(), Stock = r.ReadInt32(),
                    EquilibriumPermille = r.ReadInt32(), VolatilityPermille = r.ReadInt32(), DemandMultPermille = r.ReadInt32(), DepressionMultPermille = r.ReadInt32(),
                    HistoryCount = r.ReadInt32(), HistoryHead = r.ReadInt32(),
                };
                int len = Count(r);
                e.History = new long[len];
                for (int j = 0; j < len; j++) e.History[j] = r.ReadInt64();
                if (len == 0 || e.HistoryHead < 0 || e.HistoryHead >= len || e.HistoryCount < 0 || e.HistoryCount > len)
                    throw new InvalidDataException("Historique de prix invalide");
                entries[i] = e;
            }
            return new Market(entries);
        }

        private static Ship ReadShip(BinaryReader r)
        {
            var s = new Ship { Id = r.ReadInt32(), Name = r.ReadString(), InvestedCents = r.ReadInt64(), CargoLevel = r.ReadInt32(), SpeedLevel = r.ReadInt32(), EscortLevel = r.ReadInt32() };
            s.State = CheckEnum<ShipState>(r.ReadInt32()); s.Mission = CheckEnum<ShipMission>(r.ReadInt32());
            s.TargetPlanetId = r.ReadInt32(); s.TargetDepositIndex = r.ReadInt32(); s.TargetMineId = r.ReadInt32();
            s.TicksRemaining = r.ReadInt32(); s.PendingLoad = r.ReadInt32(); s.CargoResourceId = r.ReadInt32(); s.CargoQty = r.ReadInt32(); s.MiningFrac = r.ReadInt32();
            s.Auto = CheckEnum<AutoMode>(r.ReadInt32()); s.AutoPlanetId = r.ReadInt32(); s.AutoDepositIndex = r.ReadInt32(); s.AutoMineId = r.ReadInt32();
            s.LocationPlanetId = r.ReadInt32(); s.DestPlanetId = r.ReadInt32(); s.AutoDestPlanetId = r.ReadInt32();
            s.Role = CheckEnum<ShipRole>(r.ReadInt32()); s.CargoCostCents = r.ReadInt64(); s.LastTradeProfit = r.ReadInt64(); s.DockCooldown = Math.Max(0, r.ReadInt32());
            return s;
        }

        private static Mine ReadMine(BinaryReader r)
            => new Mine
            {
                Id = r.ReadInt32(), PlanetId = r.ReadInt32(), DepositIndex = r.ReadInt32(), InvestedCents = r.ReadInt64(), Level = r.ReadInt32(),
                BuildTicksRemaining = r.ReadInt32(), Warehouse = r.ReadInt32(), SecurityLevel = r.ReadInt32(), ProdFrac = r.ReadInt32(),
                RoyaltyAcc = r.ReadInt32(), Idle = r.ReadBoolean(),
            };

        private static Alliance ReadAlliance(BinaryReader r)
        {
            var a = new Alliance { Id = r.ReadInt32(), Name = r.ReadString(), BasePower = r.ReadInt64(), PlayerInvested = r.ReadInt64(), CumulativeInvested = r.ReadInt64() };
            a.Reputation = r.ReadInt32(); a.Alive = r.ReadBoolean(); a.FoundedByPlayer = r.ReadBoolean(); a.CapitalPlanetId = r.ReadInt32(); a.CapitalVacantSince = r.ReadInt64(); a.CapitalAlerted = r.ReadBoolean();
            for (int i = 0, n = Count(r); i < n; i++) a.Enemies.Add(r.ReadInt32());
            return a;
        }

        /// <summary>Contrôle de cohérence des références : une sauvegarde altérée ne doit pas faire planter la simulation plus tard.</summary>
        private static void Validate(GameState g)
        {
            int planets = g.Universe.Planets.Count, res = ResourceCatalog.All.Length;
            if (planets == 0 || g.Exchanges.Count != g.Alliances.Count + 1 || g.Exchanges.Exists(m => m.Entries.Length != res + 1) || g.FuelQuota.Count != g.Exchanges.Count || g.Inventories.Exists(v => v.Length != res) || g.Alliances.Count == 0) throw new InvalidDataException("Sauvegarde incohérente");
            for (int i = 0; i < planets; i++)
            {
                var p = g.Universe.Planets[i];
                if (p.Id != i || p.SystemId < 0 || p.SystemId >= g.Universe.Systems.Count) throw new InvalidDataException("Planète invalide");
                if (p.OwnerId >= g.Alliances.Count) throw new InvalidDataException("Propriétaire invalide");
                foreach (var d in p.Deposits) if (d.ResourceId < 0 || d.ResourceId >= res) throw new InvalidDataException("Ressource invalide");
            }
            foreach (var s in g.Universe.Systems) foreach (int id in s.PlanetIds) if (id < 0 || id >= planets) throw new InvalidDataException("Système invalide");
            foreach (var m in g.Mines)
                if (m.PlanetId < 0 || m.PlanetId >= planets || m.DepositIndex < 0 || m.DepositIndex >= g.Universe.Planets[m.PlanetId].Deposits.Count)
                    throw new InvalidDataException("Mine invalide");
            foreach (var s in g.Ships)
            {
                if (s.State != ShipState.Docked && (s.TargetPlanetId < 0 || s.TargetPlanetId >= planets)) throw new InvalidDataException("Vaisseau invalide");
                if (s.CargoResourceId >= res || s.TargetMineId >= g.Mines.Count || s.AutoMineId >= g.Mines.Count || s.AutoPlanetId < 0 || s.AutoPlanetId >= planets)
                    throw new InvalidDataException("Vaisseau invalide");
                if (s.State == ShipState.Mining && (s.TargetDepositIndex < 0 || s.TargetDepositIndex >= g.Universe.Planets[s.TargetPlanetId].Deposits.Count))
                    throw new InvalidDataException("Vaisseau invalide");
            }
            foreach (int pl in g.ExchangePlanets) if (pl < -1 || pl >= planets) throw new InvalidDataException("Capitale invalide");
            foreach (var o in g.SellOrders) if (o.ResourceId < 0 || o.ResourceId >= res || o.ExchangeId < 0 || o.ExchangeId >= g.Exchanges.Count) throw new InvalidDataException("Ordre invalide");
            foreach (var m in g.Movements) if (m.PlanetId < 0 || m.PlanetId >= planets || m.ParentId < 0 || m.ParentId >= g.Alliances.Count) throw new InvalidDataException("Mouvement invalide");
            foreach (var a in g.Alliances) foreach (int e in a.Enemies) if (e < 0 || e >= g.Alliances.Count) throw new InvalidDataException("Alliance invalide");
        }
    }
}
