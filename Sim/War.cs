using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    public sealed partial class GameState
    {
        public int MaxGarrison(Planet p)
        {
            int g = GameConfig.GarrisonBase + (p.OwnerId == GameConfig.ThreatOwnerId ? Universe.ISqrt(ThreatPower)
                : p.OwnerId < 0 ? 0 : Universe.ISqrt(Alliances[p.OwnerId].Power));
            bool capital = p.OwnerId >= 0 && Alliances[p.OwnerId].CapitalPlanetId == p.Id;
            return capital ? g * GameConfig.CapitalGarrisonPercent / 100 : g;
        }

        public bool IsContested(Planet p)
            => p.LastAttackedTick >= 0 && Tick - p.LastAttackedTick < (long)GameConfig.WarDemandDays * GameConfig.TicksPerDay;

        /// <summary>
        /// Guerre quotidienne : recrutement et usure des alliances, régénération des garnisons,
        /// attaques, puis effet de la guerre sur la demande des marchés (fer, titane).
        /// </summary>
        private void DailyWar()
        {
            ConquestRounds++;
            foreach (var al in Alliances) al.Alive = Universe.Planets.Exists(p => p.OwnerId == al.Id);
            UpdatePower();
            DailyCapitals();
            foreach (var p in Universe.Planets)
            {
                int max = MaxGarrison(p);
                p.Garrison = Math.Min(max, p.Garrison + Math.Max(1, max * GameConfig.GarrisonRegenPercent / 100));
            }
            for (int i = 0; i < GameConfig.AttacksPerDay; i++)
                for (int k = 0; k < Alliances.Count; k++)
                {
                    var att = Alliances[(k + ConquestRounds + i) % Alliances.Count];
                    if (att.Alive) Attack(att);
                }

            // La guerre fait monter la demande de fer et de titane de la bourse, proportionnellement au nombre de fronts.
            int fronts = Universe.Planets.FindAll(p => IsContested(p)).Count;
            int mult = Math.Min(GameConfig.WarDemandMaxPermille, 1000 + fronts * GameConfig.WarDemandPerFrontPermille);
            foreach (var ex in Exchanges) { ex.Entries[0].DemandMultPermille = mult; ex.Entries[4].DemandMultPermille = mult; } // fer, titane
        }

        private void UpdatePower()
        {
            int total = Universe.Planets.Count;
            foreach (var a in Alliances)
            {
                if (!a.Alive) continue;
                int owned = Universe.Planets.FindAll(p => p.OwnerId == a.Id).Count;
                int othersOwned = Universe.Planets.FindAll(p => a.Enemies.Contains(p.OwnerId)).Count;
                int deficit = Math.Min(GameConfig.CatchUpMaxPlanets, Math.Max(0, othersOwned - owned));
                long growth = a.BasePower * (GameConfig.RecruitPermilleBase + deficit * GameConfig.CatchUpPermillePerPlanet) / 1000;
                long upkeep = a.BasePower * owned * GameConfig.UpkeepPermillePerPlanet / 1000;
                a.BasePower = Math.Min(GameConfig.PowerCeiling, Math.Max(GameConfig.PowerFloor, a.BasePower + growth - upkeep));
                a.PlayerInvested -= a.PlayerInvested * GameConfig.InvestmentDecayPermille / 1000;
            }
        }

        /// <summary>
        /// Une attaque cible la planète à portée la moins défendue parmi trois candidates tirées au hasard.
        /// Les dégâts valent racine(puissance) * [30 %, 70 %] ; la planète change de main si la garnison tombe à 0.
        /// </summary>
        private void Attack(Alliance a)
        {
            // En trêve (menace active), les alliances ne visent que les planètes de la menace. Sinon : planètes neutres
            // ou appartenant à une alliance ennemie.
            bool truce = ThreatActive;
            var candidates = new List<int>();
            foreach (var p in Universe.Planets)
            {
                if (p.OwnerId == a.Id || p.Id == CapitalId || p.Destroyed) continue;
                bool hostile = truce ? p.OwnerId == GameConfig.ThreatOwnerId : (p.OwnerId == -1 || a.Enemies.Contains(p.OwnerId));
                if (hostile) candidates.Add(p.Id);
            }
            var targets = candidates.FindAll(id => Universe.Planets.Exists(q => q.OwnerId == a.Id && Universe.Distance(id, q.Id) <= GameConfig.ConquestRange));
            if (targets.Count == 0) targets = candidates;
            // La dernière planète d'une alliance ne peut pas être prise par une autre alliance (seule la menace peut l'éliminer).
            if (!truce)
                targets.RemoveAll(id =>
                {
                    int owner = Universe.Planets[id].OwnerId;
                    return owner >= 0 && Universe.Planets.FindAll(q => q.OwnerId == owner).Count <= 1;
                });
            if (targets.Count == 0) return;

            Planet target = null;
            for (int c = 0; c < 3; c++)
            {
                var cand = Universe.Planets[targets[AllianceRng.NextInt(0, targets.Count)]];
                if (target == null || cand.Garrison < target.Garrison) target = cand;
            }

            int damage = Math.Max(1, Universe.ISqrt(a.Power) * AllianceRng.NextInt(30, 71) / 100);
            target.LastAttackedTick = Tick;
            if (damage >= target.Garrison)
            {
                string from = target.OwnerId == GameConfig.ThreatOwnerId ? "menace" : target.OwnerId < 0 ? "neutre" : Alliances[target.OwnerId].Name;
                if (target.OwnerId == GameConfig.ThreatOwnerId) ThreatPower -= ThreatPower * GameConfig.ThreatLossPermille / 1000;
                target.OwnerId = a.Id;
                target.Garrison = MaxGarrison(target) * GameConfig.ConqueredGarrisonPercent / 100;
                AddLog($"{a.Name} conquiert {target.Name} (anciennement {from})");
            }
            else
            {
                target.Garrison -= damage;
            }
        }

        private void AddLog(string msg)
        {
            Log.Add("J" + (Tick / GameConfig.TicksPerDay) + " : " + msg);
            if (Log.Count > 100) Log.RemoveAt(0);
        }
    }
}
