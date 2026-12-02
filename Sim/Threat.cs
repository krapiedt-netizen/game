using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    /// <summary>
    /// Menace finale. Elle arrive à une date connue dès le départ, prend quelques planètes en bordure, puis progresse.
    /// Tant qu'elle tient au moins une planète, les alliances sont en trêve et l'attaquent ensemble.
    /// Le joueur n'a aucun combat : il finance la coalition, ce qui augmente la puissance des alliances.
    /// </summary>
    public sealed partial class GameState
    {
        public bool ThreatActive => ThreatArrived && Universe.Planets.Exists(p => p.OwnerId == GameConfig.ThreatOwnerId);

        public int LivePlanets => Universe.Planets.FindAll(p => !p.Destroyed).Count;

        public int ThreatPlanets => Universe.Planets.FindAll(p => p.OwnerId == GameConfig.ThreatOwnerId).Count;

        private void DailyThreat()
        {
            if (!ScenarioEnabled || ThreatType == ThreatKind.None) return;
            if (!ThreatArrived)
            {
                if (Day >= ThreatArrivalDay) Arrive();
                return;
            }
            if (ThreatPlanets == 0) return;

            int owned = ThreatPlanets;
            long growth = ThreatPower * (GameConfig.ThreatGrowthPermille + owned * GameConfig.ThreatGrowthPerPlanetPermille) / 1000;
            ThreatPower = Math.Min(GameConfig.ThreatPowerCeiling, ThreatPower + growth);

            int attacks = GameConfig.ThreatAttacksPerDay + (ThreatType == ThreatKind.Replicators ? GameConfig.ReplicatorExtraAttacks : 0);
            for (int i = 0; i < attacks; i++) ThreatAttack();

            if (ThreatType == ThreatKind.Replicators)
                foreach (var p in Universe.Planets)
                    if (p.OwnerId == GameConfig.ThreatOwnerId)
                        foreach (var d in p.Deposits) d.Remaining -= d.Remaining * GameConfig.ReplicatorConsumePermille / 1000;
        }

        /// <summary>Arrivée : les planètes les plus éloignées de la capitale, hors capitale, tombent aux mains de la menace.</summary>
        private void Arrive()
        {
            ThreatArrived = true;
            ThreatPower = GameConfig.ThreatBasePower;
            var edge = Universe.Planets.FindAll(p => p.Id != CapitalId && !p.Destroyed);
            edge.Sort((x, y) => Universe.Distance(CapitalId, y.Id).CompareTo(Universe.Distance(CapitalId, x.Id)));
            int taken = 0;
            foreach (var p in edge)
            {
                if (taken >= GameConfig.ThreatInitialPlanets) break;
                p.OwnerId = GameConfig.ThreatOwnerId;
                p.Garrison = MaxGarrison(p);
                taken++;
            }
            AddLog(ThreatType == ThreatKind.Alien ? "INVASION : une flotte extraterrestre frappe la bordure" : "ALERTE : des réplicateurs se propagent depuis la bordure");
        }

        private void ThreatAttack()
        {
            var cands = Universe.Planets.FindAll(p => p.Id != CapitalId && !p.Destroyed && p.OwnerId != GameConfig.ThreatOwnerId
                && Universe.Planets.Exists(q => q.OwnerId == GameConfig.ThreatOwnerId && Universe.Distance(p.Id, q.Id) <= GameConfig.ConquestRange));
            if (cands.Count == 0) return;
            Planet target = null;
            for (int c = 0; c < 3; c++)
            {
                var cand = cands[EventRng.NextInt(0, cands.Count)];
                if (target == null || cand.Garrison < target.Garrison) target = cand;
            }
            int damage = Math.Max(1, Universe.ISqrt(ThreatPower) * EventRng.NextInt(30, 71) / 100);
            target.LastAttackedTick = Tick;
            if (damage >= target.Garrison)
            {
                string from = target.OwnerId < 0 ? "neutre" : Alliances[target.OwnerId].Name;
                target.OwnerId = GameConfig.ThreatOwnerId;
                target.Garrison = MaxGarrison(target) * GameConfig.ConqueredGarrisonPercent / 100;
                AddLog($"La menace prend {target.Name} (anciennement {from})");
            }
            else
            {
                target.Garrison -= damage;
            }
        }

        /// <summary>Finance la coalition : le montant est réparti entre les alliances vivantes, sans pénalité de réputation.</summary>
        public string FundCoalition(long amountCents)
        {
            if (amountCents <= 0) return "Montant invalide";
            if (Credits < amountCents) return "Crédits insuffisants";
            var alive = Alliances.FindAll(a => a.Alive);
            if (alive.Count == 0) return "Aucune alliance active";
            Credits -= amountCents;
            FundedCoalition += amountCents;
            long share = amountCents / alive.Count;
            foreach (var a in alive)
            {
                a.PlayerInvested += share;
                a.Reputation = Math.Min(GameConfig.ReputationMax, a.Reputation + RepGainFor(a, share));
            }
            return null;
        }

        // ---------- Fin de partie ----------

        private void CheckOutcome()
        {
            if (!ScenarioEnabled || Outcome != GameOutcome.Ongoing) return;
            if (ThreatArrived)
            {
                int n = ThreatPlanets;
                if (n == 0) { End(GameOutcome.Victory, "La menace est repoussée"); return; }
                if (n * 100 >= LivePlanets * GameConfig.ThreatDefeatPercent) { End(GameOutcome.Defeat, "La menace domine la galaxie"); return; }
            }
            if (Day >= GameConfig.GameDays)
                End(GameOutcome.Defeat, ThreatArrived ? "Le temps est écoulé, la menace n'est pas éliminée" : "Le temps est écoulé");
        }

        private void End(GameOutcome outcome, string reason)
        {
            Outcome = outcome;
            OutcomeText = reason + " : " + Ending();
            AddLog(OutcomeText);
        }

        /// <summary>Intitulé de la fin selon la forme d'engagement dominante du joueur.</summary>
        public string Ending()
        {
            long max = Math.Max(FundedAlliances, Math.Max(FundedCoalition, FundedSeparatists));
            if (max == 0) return "fin du commerçant neutre";
            if (max == FundedCoalition) return "fin de la coalition";
            if (max == FundedSeparatists) return "fin indépendantiste";
            return "fin de l'allié";
        }

        /// <summary>Valeur comptable des vaisseaux et mines : la moitié de ce qu'ils ont coûté (centimes).</summary>
        public long AssetValue()
        {
            long v = 0;
            foreach (var sh in Ships) v += sh.InvestedCents / 2;
            foreach (var m in Mines) if (!Universe.Planets[m.PlanetId].Destroyed) v += m.InvestedCents / 2;
            return v;
        }

        /// <summary>Score : liquidités, stock à la bourse et valeur comptable des actifs, en crédits ; doublé en cas de victoire.</summary>
        public long Score()
        {
            long net = (Credits + InventoryValue() + AssetValue()) / 100;
            return Outcome == GameOutcome.Victory ? net * 2 : net;
        }
    }
}
