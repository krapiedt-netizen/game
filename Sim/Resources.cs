namespace SpaceTrader.Sim
{
    /// <summary>Les montants d'argent sont des entiers en centimes de crédit (long).</summary>
    public sealed class ResourceDef
    {
        public int Id;
        public string Name;
        public long BasePrice;        // centimes par unité
        public int VolatilityPermille; // amplitude du bruit de marché
        public int RarityPermille;     // 1000 = gisements abondants
        public int HardnessPermille;   // 1000 = extraction à vitesse normale ; les ressources rares sont plus lentes à extraire
    }

    public static class ResourceCatalog
    {
        /// <summary>Carburant : coté dans chaque bourse mais jamais extrait ni stocké par le joueur (acheté au départ de chaque trajet).</summary>
        public const int FuelId = 6;
        public static readonly ResourceDef Fuel = new ResourceDef { Id = FuelId, Name = "Carburant", BasePrice = 400, VolatilityPermille = 0, RarityPermille = 0, HardnessPermille = 0 };

        public static readonly ResourceDef[] All =
        {
            new ResourceDef { Id = 0, Name = "Fer",       BasePrice = 1000,  VolatilityPermille = 20, RarityPermille = 1000, HardnessPermille = 1000 },
            new ResourceDef { Id = 1, Name = "Glace",     BasePrice = 1200,  VolatilityPermille = 25, RarityPermille = 900, HardnessPermille = 900 },
            new ResourceDef { Id = 2, Name = "Silicium",  BasePrice = 1600,  VolatilityPermille = 30, RarityPermille = 700, HardnessPermille = 700 },
            new ResourceDef { Id = 3, Name = "Cuivre",    BasePrice = 2400,  VolatilityPermille = 40, RarityPermille = 500, HardnessPermille = 500 },
            new ResourceDef { Id = 4, Name = "Titane",    BasePrice = 4000,  VolatilityPermille = 55, RarityPermille = 300, HardnessPermille = 350 },
            new ResourceDef { Id = 5, Name = "Platine",   BasePrice = 6000, VolatilityPermille = 80, RarityPermille = 150, HardnessPermille = 200 },
        };
    }

    public static class GameConfig
    {
        public const int FeeBasisPoints = 200;         // frais de courtage (2 %), appliqués à l'achat et à la vente
        public const int MinFeeBasisPoints = 50;
        public const int ExchangeDepthPerRarity = 40;          // profondeur (stock neutre) du port franc : rareté x 40
        public const int AllianceExchangeDepthPercent = 60;    // les bourses d'alliance sont plus étroites
        public const int ExchangeNeedPermille = 650;           // stock d'équilibre d'une ressource recherchée (prix hauts)
        public const int ExchangeGlutPermille = 1400;          // stock d'équilibre d'une ressource en excédent (prix bas)
        public const int FlowThresholdPermille = 150;          // écart de remplissage sous lequel il n'y a pas de flux
        public const int CapitalRelocationDays = 8;            // délai avant qu'une alliance sans capitale en désigne une nouvelle
        public const int CapitalGarrisonPercent = 150;         // la capitale est mieux défendue
        public const int CapitalAlertPercent = 40;             // alerte quand la garnison de la capitale passe sous ce seuil
        public const int CapitalFallStockLossPercent = 50;     // part du stock du joueur perdue à la chute de la capitale
        public const int FlowDivisor = 8;
        // Carburant
        public const int FuelProductionPerPlanet = 15;         // unités par jour et par planète productive
        public const int FuelBufferDays = 12;                  // stock d'équilibre = production de 12 jours
        public const int FuelBackgroundPercent = 60;           // part de la production absorbée par les autres flottes à l'équilibre
        public const int FuelTicksPerUnit = 40;                // ticks de trajet par unité pour une soute de base
        public const int FuelRationingPercent = 25;            // en dessous de ce remplissage, les bourses rationnent
        public const int FuelDepressionPercent = 18;           // en dessous de ce remplissage moyen, l'économie s'enfonce
        public const int DepressionMaxLevel = 15;
        public const int DepressionStepPermille = 15;          // baisse de demande par niveau de dépression
        public const int FuelProdMinPermille = 700;
        public const int FuelProdMaxPermille = 1300;                      // part de l'écart absorbée chaque jour
        public const int MarketReversionDivisor = 1500; // vitesse de retour du stock vers l'équilibre
        public const int PriceHistoryLength = 240;
        public const int PriceHistoryInterval = 60;    // ticks entre deux points d'historique
        public const int TicksPerDay = 1440;           // 1 tick = 1 minute de jeu

        public const int TravelTicksPerDistance = 10;
        public const int InSystemDistance = 1;

        public const int TradeTurnaroundTicks = 480; // 8 h de jeu au dock entre deux trajets de négoce : borne le revenu par la fréquence de clic
        public const long StartingCredits = 3_500_000; // 35 000 crédits : de quoi faire un premier vrai choix (mine, second vaisseau)
        public const long ShipPrice = 1_200_000;
        public const long ShipUpkeepPerDay = 2_000;
        public const int ShipMiningRateMilli = 40;     // 0,04 unité par tick, avant dureté de la ressource
        public const int ShipBaseCargo = 100;
        public const int ShipCargoPerLevel = 50;
        public const int ShipBaseSpeed = 5;
        public const int ShipSpeedPerLevel = 2;
        public const int ShipMaxLevel = 5;
        public const int MaxFreeMinersPerDeposit = 2;  // au-delà, le minage libre sature le gisement
        public const long ShipUpgradeBaseCost = 400_000; // doublé à chaque niveau

        public const int CapitalId = 0;                // port franc : bourse, docks, jamais conquis
        public const int ConcessionDivisor = 100;      // prix de la concession = valeur du gisement / diviseur
        public const int MineCostFactor = 800;         // coût de construction = facteur * prix de base de la ressource * (niveau + 1)
        public const int MineBuildTicks = 720;
        public const int MineMaxLevel = 5;
        public const int MineRateMilliPerLevel = 80;   // 0,08 unité par tick et par niveau, avant dureté de la ressource
        public const int MineCapacityPerLevel = 1000;
        public const long MineUpkeepPerDayPerLevel = 5_000;
        public const int OrderIntervalTicks = 60;
        public const int NeutralRoyaltyPercent = 6;    // redevance sur la production d'une mine, versée au propriétaire de la planète

        // ---- Alliances ----
        public const int AllianceCount = 2;
        public const int ConquestRange = 80;               // distance maximale d'une conquête
        public const long NeutralDefense = 15_000;        // en crédits
        public const long AllianceBasePowerMin = 20_000;  // en crédits
        public const long AllianceBasePowerMax = 60_000;
        public const int RivalPenaltyPercent = 50;        // part de la réputation gagnée perdue chez le rival
        public const int ReputationMax = 1000;
        public const int ReputationMin = -1000;

        // ---- Guerre ----
        public const int GarrisonBase = 200;
        public const int AttacksPerDay = 2;
        public const int GarrisonRegenPercent = 5;        // du maximum, par jour
        public const int ConqueredGarrisonPercent = 25;   // garnison initiale après conquête
        public const int RecruitPermilleBase = 3;         // croissance quotidienne de la puissance de base
        public const int CatchUpPermillePerPlanet = 2;    // bonus par planète de déficit territorial
        public const int UpkeepPermillePerPlanet = 1;     // coût quotidien par planète contrôlée
        public const int InvestmentDecayPermille = 2;     // usure quotidienne des fonds investis par le joueur
        public const long PowerFloor = 5_000;
        public const long PowerCeiling = 300_000;
        public const int CatchUpMaxPlanets = 10;
        public const int WarDemandDays = 5;               // durée de la hausse de demande après une attaque
        public const int WarDemandPerFrontPermille = 20;  // fer et titane, par planète en guerre
        public const int WarDemandMaxPermille = 1400;

        // ---- Pirates ----
        public const int DangerMinPpm = 10;
        public const int DangerMaxPpm = 90;
        public const int MaxSecurityLevel = 3;
        public const int SecurityReductionPercent = 20;   // par niveau, sur la probabilité de raid
        public const int WealthDangerStepCredits = 20_000; // +1 % de risque par palier de crédits possédés
        public const int WealthDangerMaxPercent = 150;
        public const int WarDangerPercent = 50;
        public const int MineRaidDivisor = 2;             // probabilité quotidienne (permille) = danger ppm / diviseur
        public const long SecurityBaseCost = 150_000;     // multiplié par (niveau + 1)
        public const long SecurityUpkeepPerLevel = 1_000; // par jour

        // ---- Partie et scénario ----
        public const int GameDays = 260;                  // durée d'une partie, en jours de jeu
        public const int RealSecondsPerDayAtX1 = 55;      // à x1 : 240 jours = 3 h ; x5 et x20 raccourcissent la partie
        public const int ThreatOwnerId = -2;
        public const int MaxAlliances = 5;
        public const int ThreatArrivalMinDay = 130;
        public const int ThreatArrivalMaxDay = 170;
        public const int ThreatInitialPlanets = 3;
        public const long ThreatBasePower = 1_150_000;
        public const long ThreatPowerCeiling = 6_000_000;
        public const int ThreatGrowthPermille = 30;       // croissance quotidienne de base
        public const int ThreatGrowthPerPlanetPermille = 2;
        public const int ThreatAttacksPerDay = 2;
        public const int ReplicatorExtraAttacks = 1;
        public const int ReplicatorConsumePermille = 20;  // part des gisements détruite chaque jour sur une planète répliquée
        public const int ThreatDefeatPercent = 60;        // part des planètes tenues par la menace qui entraîne la défaite
        public const int ThreatLossPermille = 50;         // puissance perdue quand une alliance reprend une planète
        public const int SeparatistDays = 10;
        public const int SeparatistFundFactor = 3;
        public const int SeparatistEvents = 3;
        public const int SeparatistBetrayalSuccess = 150; // perte de réputation chez l'alliance d'origine quand une sécession financée réussit
        public const int SeparatistBetrayalFailure = 60;  // quand elle échoue
        public const int DiseaseEvents = 4;
        public const int DiseaseMinDays = 8;
        public const int DiseaseMaxDays = 20;
        public const int TerrorEvents = 3;
        public const int TerrorGarrisonLossPercent = 50;
        public const int TerrorWarehouseLossPercent = 60;
        public const int TerrorSecurityReductionPercent = 25; // par niveau de sécurité de la mine
        public const int DestructionEvents = 1;
        public const int DestructionMinDay = 50;
        public const int DestructionMaxDay = 170;
        public const int DestructionEquilibriumPermille = 40; // baisse du stock d'équilibre (hausse des prix) pour les ressources perdues

        // ---- Types de planète : rendement, coût de construction et danger pirate, en pourcents ----
        //                                                              Rocheuse Glacée Gazeuse Volcanique Aride
        public static readonly int[] TypeYieldPercent  = { 100,  90, 130, 150,  80 };
        public static readonly int[] TypeCostPercent   = { 100,  85, 140, 120,  70 };
        public static readonly int[] TypeDangerPercent = { 100,  70, 100, 150,  60 };

        // ---- Gisements premium et politique ----
        public const int PremiumChancePermille = 250;
        public const int PremiumYieldPercent = 140;
        public const int PremiumMinReputation = 250;      // palier Ami requis sur une planète d'alliance
    }
}
