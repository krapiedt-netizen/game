using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    public enum ScenarioKind { Separatists, Disease, Terrorism, Destruction }
    public enum ThreatKind { None, Alien, Replicators }

    public sealed class ScheduledEvent
    {
        public int Day;
        public ScenarioKind Kind;
        public bool Fired;
    }

    /// <summary>Mouvement séparatiste en cours sur une planète. Le joueur peut le financer ; la résolution a lieu à EndTick.</summary>
    public sealed class Separatism
    {
        public int PlanetId;
        public int ParentId;
        public int Strength;
        public long FundedCents;
        public long EndTick;
        public bool Resolved;
    }

    public sealed partial class GameState
    {
        public List<ScheduledEvent> Timeline = new List<ScheduledEvent>();
        public List<Separatism> Movements = new List<Separatism>();
        public ThreatKind ThreatType;
        public int ThreatArrivalDay;
        public bool ThreatArrived;
        public long ThreatPower;
        public Rng ScenarioRng;

        private static readonly string[] SeparatistNames = { "Union Libre", "Front d'Indépendance", "République des Confins" };

        /// <summary>Le scénario (type et date de la menace finale, dates des crises) est tiré de la seed : même seed, même histoire.</summary>
        private void InitScenario()
        {
            ScenarioRng = Rng.Derive(Seed, "scenario");
            if (!ScenarioEnabled) return;
            ThreatType = ScenarioRng.NextInt(0, 2) == 0 ? ThreatKind.Alien : ThreatKind.Replicators;
            ThreatArrivalDay = ScenarioRng.NextInt(GameConfig.ThreatArrivalMinDay, GameConfig.ThreatArrivalMaxDay + 1);
            for (int i = 0; i < GameConfig.SeparatistEvents; i++)
                Timeline.Add(new ScheduledEvent { Kind = ScenarioKind.Separatists, Day = ScenarioRng.NextInt(15, GameConfig.GameDays - 40) });
            for (int i = 0; i < GameConfig.DiseaseEvents; i++)
                Timeline.Add(new ScheduledEvent { Kind = ScenarioKind.Disease, Day = ScenarioRng.NextInt(10, GameConfig.GameDays - 20) });
            for (int i = 0; i < GameConfig.TerrorEvents; i++)
                Timeline.Add(new ScheduledEvent { Kind = ScenarioKind.Terrorism, Day = ScenarioRng.NextInt(20, GameConfig.GameDays - 20) });
            for (int i = 0; i < GameConfig.DestructionEvents; i++)
                Timeline.Add(new ScheduledEvent { Kind = ScenarioKind.Destruction, Day = ScenarioRng.NextInt(GameConfig.DestructionMinDay, GameConfig.DestructionMaxDay + 1) });
            Timeline.Sort((x, y) => x.Day != y.Day ? x.Day.CompareTo(y.Day) : x.Kind.CompareTo(y.Kind));
        }

        private void DailyEvents()
        {
            if (!ScenarioEnabled) return;
            foreach (var e in Timeline)
            {
                if (e.Fired || e.Day > Day) continue;
                e.Fired = true;
                switch (e.Kind)
                {
                    case ScenarioKind.Separatists: StartSeparatism(); break;
                    case ScenarioKind.Disease: StartDisease(); break;
                    case ScenarioKind.Terrorism: Terrorism(); break;
                    default: DestroyPlanet(); break;
                }
            }
            foreach (var m in Movements)
                if (!m.Resolved && Tick >= m.EndTick) ResolveSeparatism(m);
        }

        // ---------- Séparatistes ----------

        private void StartSeparatism()
        {
            // Planète d'une alliance qui en contrôle au moins deux, la moins défendue parmi trois tirages.
            var cands = Universe.Planets.FindAll(p => !IsCapital(p.Id) && !p.Destroyed && p.OwnerId >= 0
                && Universe.Planets.FindAll(q => q.OwnerId == p.OwnerId).Count >= 2
                && !Movements.Exists(m => !m.Resolved && m.PlanetId == p.Id));
            if (cands.Count == 0) return;
            Planet target = null;
            for (int i = 0; i < 3; i++)
            {
                var c = cands[EventRng.NextInt(0, cands.Count)];
                if (target == null || c.Garrison < target.Garrison) target = c;
            }
            Movements.Add(new Separatism
            {
                PlanetId = target.Id,
                ParentId = target.OwnerId,
                Strength = EventRng.NextInt(100, 301),
                EndTick = Tick + (long)GameConfig.SeparatistDays * GameConfig.TicksPerDay,
            });
            AddLog($"Mouvement séparatiste sur {target.Name} ({Alliances[target.OwnerId].Name})");
        }

        /// <summary>Finance un mouvement séparatiste actif. Les fonds sont perdus ; l'alliance d'origine en est informée et perd confiance.</summary>
        public string FundSeparatists(int planetId, long amountCents)
        {
            var m = Movements.Find(x => !x.Resolved && x.PlanetId == planetId);
            if (m == null) return "Aucun mouvement séparatiste actif sur cette planète";
            if (amountCents <= 0) return "Montant invalide";
            if (Credits < amountCents) return "Crédits insuffisants";
            Credits -= amountCents;
            m.FundedCents += amountCents;
            FundedSeparatists += amountCents;
            var parent = Alliances[m.ParentId];
            parent.Reputation = Math.Max(GameConfig.ReputationMin, parent.Reputation - Perks.ReputationGain(amountCents) / 2);
            return null;
        }

        private void ResolveSeparatism(Separatism m)
        {
            m.Resolved = true;
            var planet = Universe.Planets[m.PlanetId];
            if (planet.OwnerId != m.ParentId)
            {
                AddLog($"Le mouvement séparatiste de {planet.Name} est sans objet");
                return;
            }
            int effective = m.Strength + Universe.ISqrt(m.FundedCents / 100) * GameConfig.SeparatistFundFactor;
            var origin = Alliances[m.ParentId];
            if (effective <= planet.Garrison)
            {
                if (m.FundedCents > 0) origin.Reputation = Math.Max(GameConfig.ReputationMin, origin.Reputation - GameConfig.SeparatistBetrayalFailure);
                AddLog($"Le mouvement séparatiste de {planet.Name} est écrasé");
                return;
            }
            if (m.FundedCents > 0) origin.Reputation = Math.Max(GameConfig.ReputationMin, origin.Reputation - GameConfig.SeparatistBetrayalSuccess);
            if (Alliances.Count >= GameConfig.MaxAlliances)
            {
                planet.OwnerId = -1;
                planet.Garrison = GameConfig.GarrisonBase / 2;
                AddLog($"{planet.Name} devient indépendante");
                GrantFoundingConcession(planet, m);
                return;
            }
            var parent = Alliances[m.ParentId];
            var fresh = new Alliance
            {
                Id = Alliances.Count,
                Name = SeparatistNames[(Alliances.Count - GameConfig.AllianceCount) % SeparatistNames.Length],
                BasePower = EventRng.NextInt(8000, 15001),
                Reputation = Perks.ReputationGain(m.FundedCents),
                CumulativeInvested = m.FundedCents,
                FoundedByPlayer = m.FundedCents > 0,
            };
            fresh.Enemies.Add(parent.Id);
            parent.Enemies.Add(fresh.Id);
            RegisterAlliance(fresh, planet.Id);
            planet.OwnerId = fresh.Id;
            planet.Garrison = MaxGarrison(planet) / 2;
            AddLog($"{planet.Name} fait sécession : naissance de {fresh.Name}");
            GrantFoundingConcession(planet, m);
        }

        /// <summary>
        /// Remerciement d'un mouvement financé : concession gratuite sur le meilleur gisement de la planète libérée.
        /// Sans financement, aucune contrepartie.
        /// </summary>
        private void GrantFoundingConcession(Planet planet, Separatism m)
        {
            if (m.FundedCents <= 0) return;
            int best = -1; long bestValue = 0;
            for (int i = 0; i < planet.Deposits.Count; i++)
            {
                var d = planet.Deposits[i];
                if (d.Remaining <= 0 || Mines.Exists(x => x.PlanetId == planet.Id && x.DepositIndex == i)) continue;
                long v = d.Remaining * ResourceCatalog.All[d.ResourceId].BasePrice * (d.Premium ? 2 : 1);
                if (v > bestValue) { bestValue = v; best = i; }
            }
            if (best < 0) return;
            Mines.Add(new Mine { Id = Mines.Count, PlanetId = planet.Id, DepositIndex = best, InvestedCents = 0 });
            AddLog($"Concession offerte au joueur sur {planet.Name}");
        }

        // ---------- Maladies ----------

        private void StartDisease()
        {
            var cands = Universe.Planets.FindAll(p => !IsCapital(p.Id) && !p.Destroyed && Tick >= p.QuarantineUntil);
            if (cands.Count == 0) return;
            var target = cands[EventRng.NextInt(0, cands.Count)];
            int days = EventRng.NextInt(GameConfig.DiseaseMinDays, GameConfig.DiseaseMaxDays + 1);
            target.QuarantineUntil = Tick + (long)days * GameConfig.TicksPerDay;
            AddLog($"Épidémie sur {target.Name} : quarantaine de {days} jours");
        }

        // ---------- Terrorisme ----------

        /// <summary>
        /// Attentat sur une planète habitée : la garnison perd la moitié de ses effectifs et l'entrepôt de la mine du joueur
        /// éventuelle est en grande partie détruit, moins selon son niveau de sécurité. La victime en tire un regain de puissance.
        /// </summary>
        public void Terrorism()
        {
            var cands = Universe.Planets.FindAll(p => !IsCapital(p.Id) && !p.Destroyed && p.OwnerId != GameConfig.ThreatOwnerId);
            if (cands.Count == 0) return;
            var target = cands[EventRng.NextInt(0, cands.Count)];
            target.Garrison = target.Garrison * (100 - GameConfig.TerrorGarrisonLossPercent) / 100;
            string owner = target.OwnerId < 0 ? "neutre" : Alliances[target.OwnerId].Name;
            if (target.OwnerId >= 0)
            {
                var victim = Alliances[target.OwnerId];
                victim.BasePower = Math.Min(GameConfig.PowerCeiling, victim.BasePower * 110 / 100);
            }
            string loss = "";
            foreach (var m in Mines)
            {
                if (m.PlanetId != target.Id || m.Warehouse == 0) continue;
                int pct = Math.Max(10, GameConfig.TerrorWarehouseLossPercent - GameConfig.TerrorSecurityReductionPercent * m.SecurityLevel);
                int lost = Math.Max(1, m.Warehouse * pct / 100);
                m.Warehouse -= lost;
                TotalDestroyed += lost;
                loss = $", votre entrepôt perd {lost} unités";
            }
            AddLog($"Attentat sur {target.Name} ({owner}){loss}");
        }

        // ---------- Destruction planétaire ----------

        /// <summary>
        /// Une planète est détruite : ses gisements, mines et entrepôts sont perdus et l'offre de ses ressources
        /// disparaît durablement de la bourse (stock d'équilibre en baisse, donc prix en hausse).
        /// </summary>
        public void DestroyPlanet()
        {
            var cands = Universe.Planets.FindAll(p => p.Id != CapitalId && !p.Destroyed
                && (p.OwnerId < 0 || Universe.Planets.FindAll(q => q.OwnerId == p.OwnerId).Count >= 2));
            if (cands.Count == 0) return;
            var target = cands[EventRng.NextInt(0, cands.Count)];
            foreach (var d in target.Deposits)
            {
                d.Remaining = 0;
                foreach (var ex in Exchanges) ex.Entries[d.ResourceId].EquilibriumPermille = Math.Max(300, ex.Entries[d.ResourceId].EquilibriumPermille - GameConfig.DestructionEquilibriumPermille);
            }
            foreach (var m in Mines)
                if (m.PlanetId == target.Id)
                {
                    TotalDestroyed += m.Warehouse;
                    m.Warehouse = 0;
                    m.Idle = true;
                }
            string owner = target.OwnerId == GameConfig.ThreatOwnerId ? "menace" : target.OwnerId < 0 ? "neutre" : Alliances[target.OwnerId].Name;
            target.Destroyed = true;
            target.OwnerId = -1;
            target.Garrison = 0;
            AddLog($"DESTRUCTION de {target.Name} ({owner})");
        }
    }
}
