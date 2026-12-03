using System;

namespace SpaceTrader.Sim
{
    public enum ShipState { Docked, ToSite, Mining, Returning }
    public enum ShipMission { Mine, Haul, Trade }
    public enum ShipRole { Logistics, Trade }
    public enum AutoMode { None, Mine, Haul }

    public sealed class Ship
    {
        public int Id;
        public string Name;
        public long InvestedCents;     // prix d'achat et améliorations, pour la valeur comptable du score
        public int CargoLevel;
        public int SpeedLevel;
        public ShipRole Role = ShipRole.Logistics;
        public long CargoCostCents;    // prix payé pour la cargaison de négoce en cours
        public int DockCooldown;       // ticks restants avant un nouvel achat : chargement, inspection, entretien
        public long LastTradeProfit;   // résultat net du dernier trajet de négoce (hors carburant)
        public int EscortLevel;        // 0 à MaxSecurityLevel : réduit le risque et les pertes des raids pirates

        public int LocationPlanetId;   // planète-capitale où le vaisseau est (ou était) docké
        public int DestPlanetId;       // capitale visée pour la livraison en cours
        public ShipState State = ShipState.Docked;
        public ShipMission Mission;
        public int TargetPlanetId;
        public int TargetDepositIndex; // mission Mine
        public int TargetMineId = -1;  // mission Haul
        public int TicksRemaining;
        public int PendingLoad;        // mission Haul : unités réservées à la mine, chargées à l'arrivée
        public int CargoResourceId = -1;
        public int CargoQty;
        public int MiningFrac;         // accumulateur en millièmes d'unité

        // Automatisation (jeu idle) : relance la mission dès que le vaisseau est au dock.
        public int AutoDestPlanetId;   // capitale où livrer en mode automatique (0 = port franc)
        public AutoMode Auto = AutoMode.None;
        public int AutoPlanetId;
        public int AutoDepositIndex;
        public int AutoMineId = -1;

        public int CargoCapacity => GameConfig.ShipBaseCargo + GameConfig.ShipCargoPerLevel * CargoLevel;
        public int Speed => GameConfig.ShipBaseSpeed + GameConfig.ShipSpeedPerLevel * SpeedLevel;
    }

    public sealed class Mine
    {
        public int Id;
        public int PlanetId;
        public int DepositIndex;
        public long InvestedCents;     // concession et niveaux payés
        public int Level;              // 0 : concession seule, non construite
        public int BuildTicksRemaining;
        public int Warehouse;          // unités stockées localement, à acheminer par vaisseau
        public int SecurityLevel;      // 0 à MaxSecurityLevel : protège l'entrepôt des raids
        public int ProdFrac;           // accumulateur en millièmes d'unité
        public int RoyaltyAcc;         // accumulateur de redevance (millièmes d'unité)
        public bool Idle;              // vrai si arrêtée (entrepôt plein, gisement épuisé, quarantaine, planète détruite)

        public bool IsBuilt => Level >= 1 && BuildTicksRemaining <= 0;
        public int RateMilli => GameConfig.MineRateMilliPerLevel * Level;
        public int Capacity => GameConfig.MineCapacityPerLevel * Level;
    }
}
