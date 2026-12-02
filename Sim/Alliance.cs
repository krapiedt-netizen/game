using System;
using System.Collections.Generic;

namespace SpaceTrader.Sim
{
    public enum RepTier { Hostile, Wary, Neutral, Friendly, Allied }

    public sealed class Alliance
    {
        public int Id;
        public string Name;
        public long BasePower;       // crédits
        public long PlayerInvested;  // centimes, irrécupérables, s'usent avec le temps (puissance de guerre)
        public long CumulativeInvested; // centimes, jamais réduits : sert au calcul de la réputation
        public int Reputation;       // [-1000, 1000]
        public int CapitalPlanetId = -1; // capitale de l'alliance : siège de sa bourse, protégée contre les autres alliances
        public long CapitalVacantSince = -1; // tick de la chute de la capitale, -1 si elle existe
        public bool CapitalAlerted;          // alerte déjà émise pour la garnison faible
        public bool FoundedByPlayer; // née d'une sécession que le joueur a financée : palier Ami garanti pour lui
        public bool Alive = true;    // faux quand l'alliance ne contrôle plus aucune planète
        public HashSet<int> Enemies = new HashSet<int>(); // alliances rivales : guerre et pénalité de réputation

        public long Power => BasePower + PlayerInvested / 100;
    }

    /// <summary>Avantages et pénalités selon la réputation, appliqués sur les concessions et mines des planètes de l'alliance.</summary>
    public static class Perks
    {
        public static RepTier Tier(int rep)
        {
            if (rep >= 600) return RepTier.Allied;
            if (rep >= 250) return RepTier.Friendly;
            if (rep >= -250) return RepTier.Neutral;
            if (rep >= -600) return RepTier.Wary;
            return RepTier.Hostile;
        }

        /// <summary>Redevance (en pourcents) prélevée sur la production des mines situées sur une planète de l'alliance.</summary>
        public static int RoyaltyPercent(RepTier t)
        {
            switch (t)
            {
                case RepTier.Allied: return 1;
                case RepTier.Friendly: return 4;
                case RepTier.Wary: return 15;
                case RepTier.Hostile: return 25;
                default: return GameConfig.NeutralRoyaltyPercent;
            }
        }

        /// <summary>Remise (en pourcents) sur les concessions et les mines achetées sur ses planètes.</summary>
        public static int DiscountPercent(RepTier t)
        {
            switch (t)
            {
                case RepTier.Allied: return 25;
                case RepTier.Friendly: return 15;
                default: return 0;
            }
        }

        /// <summary>Réduction des frais de la bourse (points de base) accordée par le meilleur palier d'amitié avec une alliance.</summary>
        public static int ExchangeFeeBonusBp(RepTier t)
        {
            switch (t)
            {
                case RepTier.Allied: return 100;
                case RepTier.Friendly: return 50;
                default: return 0;
            }
        }

        /// <summary>Un joueur hostile ne peut ni miner ni acquérir de concession sur les planètes de l'alliance.</summary>
        public static bool TradeAllowed(RepTier t) => t != RepTier.Hostile;

        /// <summary>Gain de réputation : racine carrée du montant investi en crédits (rendements décroissants).</summary>
        public static int ReputationGain(long amountCents) => Universe.ISqrt(amountCents / 100);
    }
}
