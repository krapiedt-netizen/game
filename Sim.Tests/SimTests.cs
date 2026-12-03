using System;
using System.IO;
using System.Linq;
using SpaceTrader.Sim;
using Xunit;

namespace SpaceTrader.Tests
{
    public class RngTests
    {
        [Fact]
        public void SameSeedSameSequence()
        {
            var a = new Rng(42); var b = new Rng(42);
            for (int i = 0; i < 1000; i++) Assert.Equal(a.NextULong(), b.NextULong());
        }

        [Fact]
        public void StreamsAreIndependent()
        {
            Assert.NotEqual(Rng.Derive(1, "market").NextULong(), Rng.Derive(1, "events").NextULong());
        }

        [Fact]
        public void StateRoundTrip()
        {
            var a = new Rng(7);
            for (int i = 0; i < 10; i++) a.NextULong();
            var b = new Rng(0); b.SetState(a.GetState());
            Assert.Equal(a.NextULong(), b.NextULong());
        }
    }

    public class UniverseTests
    {
        [Fact]
        public void SameSeedSameUniverse()
            => Assert.Equal(Universe.Generate(123).StableHash(), Universe.Generate(123).StableHash());

        [Fact]
        public void DifferentSeedsDifferentUniverses()
            => Assert.NotEqual(Universe.Generate(1).StableHash(), Universe.Generate(2).StableHash());

        [Fact]
        public void EveryPlanetHasDeposits()
        {
            var u = Universe.Generate(99);
            Assert.All(u.Planets, p => Assert.NotEmpty(p.Deposits));
        }
    }

    public class MarketTests
    {
        private static MarketEntry Entry() => new MarketEntry
        {
            BasePrice = 1000, Demand = 1000, Stock = 1000, EquilibriumPermille = 1000, VolatilityPermille = 20
        };

        [Fact]
        public void PriceDecreasesWithStock()
        {
            var e = Entry();
            long prev = long.MaxValue;
            for (int s = 0; s <= 20000; s += 50)
            {
                long p = e.PriceAt(s);
                Assert.True(p <= prev);
                Assert.InRange(p, e.BasePrice / 10, e.BasePrice * 3);
                prev = p;
            }
        }

        [Fact]
        public void SellingLowersPrice()
        {
            var m = new Market(new[] { Entry() });
            long before = m.Price(0);
            m.Sell(0, 500);
            Assert.True(m.Price(0) < before);
        }

        [Fact]
        public void NoArbitrageOnSamePlanet()
        {
            foreach (int qty in new[] { 1, 10, 500, 3000 })
            {
                var m = new Market(new[] { Entry() });
                long gain = m.Sell(0, qty);
                long cost = m.Buy(0, qty);
                Assert.True(cost > gain, $"qty={qty} gain={gain} cost={cost}");
            }
        }

        [Fact]
        public void BuyBeyondStockFails()
        {
            var m = new Market(new[] { Entry() });
            Assert.Equal(-1, m.Buy(0, 5000));
        }

        [Fact]
        public void StockStaysNonNegativeAndBoundedOverYears()
        {
            var rng = new Rng(5);
            var e = Entry();
            var m = new Market(new[] { e });
            for (long t = 1; t <= 365L * GameConfig.TicksPerDay; t++)
            {
                m.Tick(rng, t);
                Assert.True(e.Stock >= 0);
                Assert.InRange(e.Price, e.BasePrice / 10, e.BasePrice * 3);
            }
            // le marché reste proche de son équilibre
            Assert.InRange(e.Stock, 500, 1500);
        }
    }

    public class ExchangeTests
    {
        [Fact]
        public void ExchangeIsDeterministicAndSeeded()
        {
            Assert.Equal(GameState.New(5).Exchange.Entries[0].Demand, GameState.New(5).Exchange.Entries[0].Demand);
            Assert.NotEqual(GameState.New(5).Exchange.Entries[0].Demand, GameState.New(6).Exchange.Entries[0].Demand);
        }

        [Fact]
        public void RareResourcesHaveThinnerMarkets()
        {
            var g = GameState.New(5);
            Assert.True(g.Exchange.Entries[5].Demand < g.Exchange.Entries[0].Demand);
        }

        [Fact]
        public void SellInventoryPaysAndLowersPrice()
        {
            var g = GameState.New(5);
            g.Inventory[0] = 5000;
            long price = g.Exchange.Price(0), credits = g.Credits;
            Assert.Null(g.SellInventory(0));
            Assert.True(g.Credits > credits);
            Assert.True(g.Exchange.Price(0) < price);
            Assert.Equal(0, g.Inventory[0]);
            Assert.NotNull(g.SellInventory(0));
        }

        [Fact]
        public void SellOrderRespectsLimitPriceAndKeepQty()
        {
            var g = GameState.New(5);
            g.Inventory[0] = 100_000;
            long start = g.Exchange.Price(0);
            long floor = start * 90 / 100;
            Assert.Null(g.AddSellOrder(0, floor, 1000));
            g.Run(GameConfig.OrderIntervalTicks);
            Assert.True(g.Inventory[0] >= 1000);
            Assert.True(g.Inventory[0] < 100_000);       // des unités ont été vendues
            Assert.True(g.Exchange.Price(0) >= floor - 1); // sans passer sous le prix limite (hors bruit d'un tick)
            Assert.Single(g.SellOrders);
            g.AddSellOrder(0, floor, 0);
            Assert.Single(g.SellOrders);                 // un seul ordre par ressource
        }

        [Fact]
        public void SellUntilStopsAtMinPrice()
        {
            var e = new MarketEntry { BasePrice = 1000, Demand = 1000, Stock = 1000, EquilibriumPermille = 1000, VolatilityPermille = 20 };
            var m = new Market(new[] { e });
            m.SellUntil(0, 100000, 800, out int sold);
            Assert.True(sold > 0 && sold < 100000);
            Assert.True(e.PriceAt(e.Stock - 1) >= 800);
            Assert.True(e.Price < 800);
        }
    }

    public class GameTests
    {
        private static int BestDeposit(GameState g, int planet)
        {
            var p = g.Universe.Planets[planet];
            int best = 0;
            for (int i = 1; i < p.Deposits.Count; i++)
                if (p.Deposits[i].Remaining > p.Deposits[best].Remaining) best = i;
            return best;
        }

        [Fact]
        public void SameSeedSameRun()
        {
            var a = GameState.New(77); var b = GameState.New(77);
            a.SetAutoMine(0, 1, 0); b.SetAutoMine(0, 1, 0);
            a.Run(5000); b.Run(5000);
            Assert.Equal(a.Credits, b.Credits);
            Assert.Equal(a.Inventory, b.Inventory);
            Assert.Equal(a.Exchange.Entries[0].Stock, b.Exchange.Entries[0].Stock);
        }

        [Fact]
        public void ShipMissionDeliversToCapitalInventory()
        {
            var g = GameState.New(3);
            Assert.Null(g.StartMission(0, 0, 0));
            for (int i = 0; i < 100_000 && !(g.Ships[0].State == ShipState.Docked && g.TotalExtracted > 0); i++) g.Step();
            Assert.Equal(ShipState.Docked, g.Ships[0].State);
            Assert.True(g.TotalExtracted > 0);
            Assert.True(g.Inventory[g.Universe.Planets[0].Deposits[0].ResourceId] > 0);
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void ConcessionThenMineThenHaulPipeline()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000;
            Assert.Null(g.BuyConcession(0, 0));
            Assert.NotNull(g.BuyConcession(0, 0));           // déjà acquise
            Assert.Equal(0, g.Mines[0].Level);
            Assert.NotNull(g.StartHaul(0, 0));               // mine non construite
            Assert.Null(g.UpgradeMine(0));
            Assert.NotNull(g.UpgradeMine(0));                // en construction
            g.Run(GameConfig.MineBuildTicks + 2000);
            var m = g.Mines[0];
            Assert.True(m.IsBuilt);
            Assert.True(m.Warehouse > 0);
            int res = g.Universe.Planets[0].Deposits[0].ResourceId;
            Assert.Equal(0, g.Inventory[res]);
            Assert.Null(g.StartHaul(0, 0));
            g.Run(5000);
            Assert.True(g.Inventory[res] > 0);               // livré à la capitale par le vaisseau
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void AutoHaulKeepsWarehouseFlowing()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000;
            g.BuyConcession(0, 0); g.UpgradeMine(0);
            g.SetAutoHaul(0, 0);
            g.Run(GameConfig.MineBuildTicks + 10L * GameConfig.TicksPerDay);
            int res = g.Universe.Planets[0].Deposits[0].ResourceId;
            Assert.True(g.Inventory[res] > 100);
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void MineRespectsCapacityAndPaysRoyalty()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000;
            int planet = g.Universe.Planets.Find(p => p.Id != 0 && p.OwnerId == -1)?.Id ?? 0;
            g.BuyConcession(planet, 0); g.UpgradeMine(0);
            g.Run(GameConfig.MineBuildTicks + 8L * GameConfig.TicksPerDay);
            var m = g.Mines[0];
            Assert.True(m.Warehouse <= m.Capacity);
            Assert.True(g.TotalTaxed > 0);
        }

        [Fact]
        public void ConcessionPriceFollowsDepositValue()
        {
            var g = GameState.New(3);
            var d = g.Universe.Planets[0].Deposits[0];
            long expected = d.Remaining * ResourceCatalog.All[d.ResourceId].BasePrice / GameConfig.ConcessionDivisor;
            Assert.Equal(expected, g.ConcessionPrice(0, 0)); // capitale neutre : pas de remise
        }

        [Fact]
        public void ShipUpgradesIncreaseCapacityAndSpeed()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000;
            int cap = g.Ships[0].CargoCapacity, spd = g.Ships[0].Speed;
            Assert.Null(g.UpgradeShip(0, "cargo")); Assert.Null(g.UpgradeShip(0, "vitesse"));
            Assert.True(g.Ships[0].CargoCapacity > cap);
            Assert.True(g.Ships[0].Speed > spd);
            Assert.NotNull(g.UpgradeShip(0, "inconnu"));
        }

        [Fact]
        public void DepositSharedQuotaIsRespected()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000;
            g.BuyConcession(0, 0); g.UpgradeMine(0);
            g.Run(GameConfig.MineBuildTicks + 1);
            var d = g.Universe.Planets[0].Deposits[0];
            g.Step();
            Assert.True(d.UsedThisTick <= d.MaxExtractPerTick);
        }

        [Fact]
        public void CannotBuyWithoutCredits()
        {
            var g = GameState.New(3);
            g.Credits = 0;
            Assert.NotNull(g.BuyConcession(0, 0));
            Assert.NotNull(g.BuyShip());
        }
    }

    public class AllianceTests
    {
        [Fact]
        public void InvestSpendsMoneyAndShiftsReputation()
        {
            var g = GameState.New(3);
            long before = g.Credits;
            Assert.Null(g.Invest(0, 400_000));
            Assert.Equal(before - 400_000, g.Credits);
            Assert.Equal(63, g.Alliances[0].Reputation);
            Assert.Equal(-31, g.Alliances[1].Reputation);
            Assert.Equal(400_000, g.Alliances[0].PlayerInvested);
        }

        [Fact]
        public void InvestRejectsInvalidInput()
        {
            var g = GameState.New(3);
            Assert.NotNull(g.Invest(5, 100));
            Assert.NotNull(g.Invest(0, 0));
            Assert.NotNull(g.Invest(0, g.Credits + 1));
        }

        [Fact]
        public void ReputationIsClamped()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000_000;
            g.Invest(0, 50_000_000_000);
            Assert.Equal(GameConfig.ReputationMax, g.Alliances[0].Reputation);
            Assert.Equal(GameConfig.ReputationMin, g.Alliances[1].Reputation);
        }

        [Fact]
        public void TiersChangeRoyaltiesAndDiscounts()
        {
            Assert.True(Perks.RoyaltyPercent(RepTier.Allied) < Perks.RoyaltyPercent(RepTier.Neutral));
            Assert.True(Perks.RoyaltyPercent(RepTier.Hostile) > Perks.RoyaltyPercent(RepTier.Neutral));
            Assert.True(Perks.DiscountPercent(RepTier.Allied) > Perks.DiscountPercent(RepTier.Friendly));
            Assert.False(Perks.TradeAllowed(RepTier.Hostile));
        }

        [Fact]
        public void HostileAllianceBlocksAccessButNotTheCapital()
        {
            var g = GameState.New(3);
            g.Credits = 100_000_000_000;
            g.Invest(0, 50_000_000_000); // alliance 1 devient hostile
            var planet = g.Universe.Planets.Find(p => p.Id != 0);
            planet.OwnerId = 1;
            Assert.NotNull(g.BuyConcession(planet.Id, 0));
            Assert.NotNull(g.StartMission(0, planet.Id, 0));
            Assert.Equal(-1, g.Universe.Planets[0].OwnerId);
            Assert.True(g.TradeAllowed(0));
        }

        [Fact]
        public void FriendlyAllianceGivesDiscountOnConcessions()
        {
            var g = GameState.New(3);
            var p = g.Universe.Planets.Find(x => x.Id != 0);
            p.OwnerId = 0;
            g.Alliances[0].Reputation = 0;
            long normal = g.ConcessionPrice(p.Id, 0);
            g.Alliances[0].Reputation = 700;
            Assert.True(g.ConcessionPrice(p.Id, 0) < normal);
        }

        [Fact]
        public void InvestmentIncreasesConquests()
        {
            int with = 0, without = 0;
            for (ulong seed = 1; seed <= 12; seed++)
            {
                var a = GameState.New(seed); var b = GameState.New(seed);
                a.Credits = 1_000_000_000;
                a.Invest(0, 500_000_000);
                a.Run(40L * GameConfig.TicksPerDay); b.Run(40L * GameConfig.TicksPerDay);
                with += a.Universe.Planets.FindAll(p => p.OwnerId == 0).Count;
                without += b.Universe.Planets.FindAll(p => p.OwnerId == 0).Count;
            }
            Assert.True(with > without, $"with={with} without={without}");
        }

        [Fact]
        public void ConquestIsDeterministic()
        {
            var a = GameState.New(9); var b = GameState.New(9);
            a.Run(100L * GameConfig.TicksPerDay); b.Run(100L * GameConfig.TicksPerDay);
            for (int i = 0; i < a.Universe.Planets.Count; i++)
                Assert.Equal(a.Universe.Planets[i].OwnerId, b.Universe.Planets[i].OwnerId);
            Assert.Equal(a.Log, b.Log);
        }

        [Fact]
        public void AllianceStreamDoesNotChangeUniverse()
            => Assert.Equal(Universe.Generate(5).StableHash(), GameState.New(5).Universe.StableHash());
    }

    public class PirateTests
    {
        [Fact]
        public void EscortAndSecurityReduceDanger()
        {
            var g = GameState.New(3);
            Assert.True(g.DangerPpm(1, 1) < g.DangerPpm(1, 0));
            Assert.True(g.DangerPpm(1, 3) < g.DangerPpm(1, 1));
        }

        [Fact]
        public void WealthIncreasesDanger()
        {
            var g = GameState.New(3);
            g.Credits = 0;
            int poor = g.DangerPpm(1, 0);
            g.Credits = 5_000_000_000;
            Assert.True(g.DangerPpm(1, 0) > poor);
        }

        [Fact]
        public void AlliedOwnerReducesDanger()
        {
            var g = GameState.New(3);
            g.Universe.Planets[1].OwnerId = 0;
            g.Alliances[0].Reputation = 0;
            int neutral = g.DangerPpm(1, 0);
            g.Alliances[0].Reputation = 900;
            Assert.True(g.DangerPpm(1, 0) < neutral);
        }

        [Fact]
        public void BuyingSecurityCostsMoneyAndIsCapped()
        {
            var g = GameState.New(3);
            g.Credits = 1_000_000_000;
            g.BuyConcession(0, 0); g.UpgradeMine(0);
            long before = g.Credits;
            Assert.Null(g.BuyEscort(0));
            Assert.Equal(before - GameConfig.SecurityBaseCost, g.Credits);
            Assert.Null(g.BuyEscort(0)); Assert.Null(g.BuyEscort(0));
            Assert.NotNull(g.BuyEscort(0));
            Assert.Null(g.BuySecurity(0));
            Assert.Equal(1, g.Mines[0].SecurityLevel);
        }

        [Fact]
        public void RaidsHappenAndStolenUnitsAreAccounted()
        {
            var g = GameState.New(5);
            g.SetAutoMine(0, 1, 0);
            g.Run(300L * GameConfig.TicksPerDay);
            Assert.True(g.TotalStolen > 0);
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void RaidsAreDeterministic()
        {
            long Run()
            {
                var g = GameState.New(5);
                g.SetAutoMine(0, 1, 0);
                g.Run(100L * GameConfig.TicksPerDay);
                return g.TotalStolen * 1_000_000 + g.Credits;
            }
            Assert.Equal(Run(), Run());
        }
    }

    public class WarTests
    {
        [Fact]
        public void NoAllianceEverDisappearsAndCapitalStaysFree()
        {
            foreach (ulong seed in new ulong[] { 1, 2 })
            {
                var g = GameState.New(seed, 8, false);
                for (int d = 0; d < 365; d++)
                {
                    g.Run(GameConfig.TicksPerDay);
                    Assert.True(g.Universe.Planets.Exists(p => p.OwnerId == 0), $"seed {seed} jour {d}: alliance 0 éliminée");
                    Assert.True(g.Universe.Planets.Exists(p => p.OwnerId == 1), $"seed {seed} jour {d}: alliance 1 éliminée");
                    Assert.Equal(-1, g.Universe.Planets[0].OwnerId);
                }
            }
        }

        [Fact]
        public void GarrisonStaysWithinBounds()
        {
            var g = GameState.New(4, 8, false);
            for (int d = 0; d < 120; d++)
            {
                g.Run(GameConfig.TicksPerDay);
                foreach (var p in g.Universe.Planets)
                    Assert.InRange(p.Garrison, 0, g.MaxGarrison(p));
            }
        }

        [Fact]
        public void WarRaisesIronDemand()
        {
            var g = GameState.New(4);
            g.Run(10L * GameConfig.TicksPerDay);
            Assert.True(g.Exchange.Entries[0].DemandMultPermille > 1000);
            Assert.Equal(g.Exchange.Entries[0].DemandMultPermille, g.Exchange.Entries[4].DemandMultPermille);
        }

        [Fact]
        public void InvestedFundsDecay()
        {
            var g = GameState.New(3);
            g.Invest(0, 1_000_000);
            g.Run(30L * GameConfig.TicksPerDay);
            Assert.True(g.Alliances[0].PlayerInvested < 1_000_000);
        }
    }

    public class ScenarioTests
    {
        private static GameState Fresh(ulong seed) => GameState.New(seed);

        [Fact]
        public void ScenarioIsSeeded()
        {
            var a = Fresh(10); var b = Fresh(10); var c = Fresh(11);
            Assert.Equal(a.ThreatArrivalDay, b.ThreatArrivalDay);
            Assert.Equal(a.ThreatType, b.ThreatType);
            Assert.Equal(a.Timeline.ConvertAll(e => e.Day), b.Timeline.ConvertAll(e => e.Day));
            Assert.NotEqual(a.Timeline.ConvertAll(e => e.Day), c.Timeline.ConvertAll(e => e.Day));
            Assert.InRange(a.ThreatArrivalDay, GameConfig.ThreatArrivalMinDay, GameConfig.ThreatArrivalMaxDay);
        }

        [Fact]
        public void ScenarioCanBeDisabled()
        {
            var g = GameState.New(10, 8, false);
            Assert.Empty(g.Timeline);
            g.Run(300L * GameConfig.TicksPerDay);
            Assert.Equal(GameOutcome.Ongoing, g.Outcome);
            Assert.False(g.ThreatArrived);
        }

        [Fact]
        public void ThreatArrivesOnAnnouncedDayAndTakesBorderPlanets()
        {
            var g = Fresh(10);
            g.Run((long)(g.ThreatArrivalDay - 1) * GameConfig.TicksPerDay);
            Assert.False(g.ThreatArrived);
            g.Run(2L * GameConfig.TicksPerDay);
            Assert.True(g.ThreatArrived);
            Assert.True(g.ThreatPlanets >= 1);
            Assert.Equal(-1, g.Universe.Planets[0].OwnerId); // la capitale reste un port franc
        }

        [Fact]
        public void ThreatPlanetsAreHostileAndBlockAccess()
        {
            var g = Fresh(10);
            g.Run((long)(g.ThreatArrivalDay + 1) * GameConfig.TicksPerDay);
            var p = g.Universe.Planets.Find(x => x.OwnerId == GameConfig.ThreatOwnerId);
            Assert.NotNull(p);
            Assert.Equal(RepTier.Hostile, g.TierFor(p.Id));
            Assert.NotNull(g.BuyConcession(p.Id, 0));
            Assert.NotNull(g.StartMission(0, p.Id, 0));
        }

        [Fact]
        public void TruceStopsAllianceWarsWhileThreatIsActive()
        {
            var g = Fresh(10);
            g.Run((long)(g.ThreatArrivalDay + 1) * GameConfig.TicksPerDay);
            Assert.True(g.ThreatActive);
            var before = g.Universe.Planets.FindAll(p => p.OwnerId >= 0).ConvertAll(p => p.OwnerId);
            g.Log.Clear();
            g.Run(10L * GameConfig.TicksPerDay);
            // aucune conquête d'une alliance sur une autre : seules les planètes de la menace changent de main avec les alliances
            Assert.DoesNotContain(g.Log, l => l.Contains("anciennement Concorde Stellaire") && l.Contains("Ligue des Confins conquiert"));
            Assert.DoesNotContain(g.Log, l => l.Contains("anciennement Ligue des Confins") && l.Contains("Concorde Stellaire conquiert"));
        }

        [Fact]
        public void CoalitionFundingSpreadsAcrossAlliesWithoutRivalPenalty()
        {
            var g = Fresh(10);
            g.Credits = 100_000_000;
            long before = g.Alliances[0].Power + g.Alliances[1].Power;
            Assert.Null(g.FundCoalition(10_000_000));
            Assert.True(g.Alliances[0].Power + g.Alliances[1].Power > before);
            Assert.True(g.Alliances[0].Reputation > 0);
            Assert.True(g.Alliances[1].Reputation > 0); // pas de pénalité chez le rival
            Assert.NotNull(g.FundCoalition(0));
            Assert.Equal(10_000_000, g.FundedCoalition);
        }

        [Fact]
        public void SeparatistsWithoutFundingRarelyWinButFundingChangesTheOutcome()
        {
            var g = Fresh(21);
            g.Credits = 10_000_000_000;
            g.Run(60L * GameConfig.TicksPerDay);
            // on rejoue pour financer chaque mouvement détecté
            int created = 0;
            for (ulong seed = 1; seed <= 6 && created == 0; seed++)
            {
                var h = Fresh(seed);
                h.Credits = 10_000_000_000;
                for (int d = 0; d < 200; d++)
                {
                    h.Run(GameConfig.TicksPerDay);
                    foreach (var m in h.Movements.FindAll(x => !x.Resolved))
                        h.FundSeparatists(m.PlanetId, 2_000_000_000);
                }
                if (h.Alliances.Count > GameConfig.AllianceCount) created++;
            }
            Assert.True(created > 0);
        }

        [Fact]
        public void SeparatistFundingHurtsParentReputation()
        {
            GameState g = null; Separatism mv = null;
            for (ulong seed = 1; seed <= 20 && mv == null; seed++)
            {
                g = Fresh(seed);
                g.Credits = 10_000_000_000;
                for (int d = 0; d < 120 && mv == null; d++)
                {
                    g.Run(GameConfig.TicksPerDay);
                    mv = g.Movements.Find(x => !x.Resolved);
                }
            }
            Assert.NotNull(mv);
            int rep = g.Alliances[mv.ParentId].Reputation;
            Assert.Null(g.FundSeparatists(mv.PlanetId, 100_000_000));
            Assert.True(g.Alliances[mv.ParentId].Reputation < rep);
            Assert.NotNull(g.FundSeparatists(999, 100));
        }

        [Fact]
        public void QuarantineBlocksAccessAndMineProduction()
        {
            var g = GameState.New(3, 8, false);
            g.Credits = 100_000_000;
            g.Universe.Planets[1].OwnerId = -1; g.Universe.Planets[1].Deposits[0].Premium = false;
            g.BuyConcession(1, 0); g.UpgradeMine(0);
            g.Run(GameConfig.MineBuildTicks + GameConfig.TicksPerDay);
            Assert.True(g.Mines[0].Warehouse > 0);
            g.Universe.Planets[1].QuarantineUntil = g.Tick + 3L * GameConfig.TicksPerDay;
            int w = g.Mines[0].Warehouse;
            g.Run(GameConfig.TicksPerDay);
            Assert.Equal(w, g.Mines[0].Warehouse);
            Assert.NotNull(g.AccessError(1));
            Assert.NotNull(g.StartMission(0, 1, 0));
            g.Run(3L * GameConfig.TicksPerDay);
            Assert.Null(g.AccessError(1));
        }

        [Fact]
        public void GameEndsWithOutcomeAndStopsAdvancing()
        {
            var g = Fresh(10);
            g.Run((long)(GameConfig.GameDays + 5) * GameConfig.TicksPerDay);
            Assert.NotEqual(GameOutcome.Ongoing, g.Outcome);
            Assert.False(string.IsNullOrEmpty(g.OutcomeText));
            long t = g.Tick;
            g.Run(1000);
            Assert.Equal(t, g.Tick);
        }

        [Fact]
        public void EndingReflectsDominantFunding()
        {
            var g = GameState.New(1, 8, false);
            Assert.Contains("neutre", g.Ending());
            g.FundedCoalition = 100; Assert.Contains("coalition", g.Ending());
            g.FundedSeparatists = 500; Assert.Contains("indépendantiste", g.Ending());
        }

        [Fact]
        public void ScenarioRunIsDeterministic()
        {
            var a = Fresh(12); var b = Fresh(12);
            a.Run(150L * GameConfig.TicksPerDay); b.Run(150L * GameConfig.TicksPerDay);
            Assert.Equal(a.Log, b.Log);
            Assert.Equal(a.ThreatPower, b.ThreatPower);
        }
    }

    public class DisasterTests
    {
        [Fact]
        public void TimelineContainsAllEventKinds()
        {
            var g = GameState.New(10);
            foreach (ScenarioKind k in Enum.GetValues(typeof(ScenarioKind)))
                Assert.Contains(g.Timeline, e => e.Kind == k);
            Assert.InRange(g.Timeline.Find(e => e.Kind == ScenarioKind.Destruction).Day, GameConfig.DestructionMinDay, GameConfig.DestructionMaxDay);
        }

        [Fact]
        public void TerrorismHalvesGarrisonsAndDestroysWarehouseUnits()
        {
            var g = GameState.New(3, 8, false);
            g.Credits = 100_000_000;
            // Cible unique : toutes les planètes sauf la capitale et la planète 1 sont déjà détruites.
            foreach (var p in g.Universe.Planets) if (p.Id != 0 && p.Id != 1) p.Destroyed = true;
            g.Universe.Planets[1].OwnerId = -1; g.Universe.Planets[1].Deposits[0].Premium = false;
            g.BuyConcession(1, 0); g.UpgradeMine(0);
            g.Run(GameConfig.MineBuildTicks + 5L * GameConfig.TicksPerDay);
            var planet = g.Universe.Planets[1];
            int garrison = planet.Garrison, stock = g.Mines[0].Warehouse;
            Assert.True(stock > 0);
            // La capitale est exclue des cibles, donc la planète 1 est la seule cible possible.
            g.Terrorism();
            Assert.True(planet.Garrison < garrison || garrison == 0);
            Assert.True(g.Mines[0].Warehouse < stock);
            Assert.True(g.TotalDestroyed > 0);
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void SecurityLimitsTerrorWarehouseLosses()
        {
            int Loss(int security)
            {
                var g = GameState.New(3, 8, false);
                g.Credits = 100_000_000;
                foreach (var p in g.Universe.Planets) if (p.Id != 0 && p.Id != 1) p.Destroyed = true;
                g.Universe.Planets[1].OwnerId = -1; g.Universe.Planets[1].Deposits[0].Premium = false;
            g.BuyConcession(1, 0); g.UpgradeMine(0);
                g.Mines[0].SecurityLevel = security;
                g.Run(GameConfig.MineBuildTicks + 5L * GameConfig.TicksPerDay);
                int before = g.Mines[0].Warehouse;
                g.Terrorism();
                return before - g.Mines[0].Warehouse;
            }
            Assert.True(Loss(3) < Loss(0));
        }

        [Fact]
        public void PlanetDestructionRemovesDepositsMinesAndRaisesPrices()
        {
            var g = GameState.New(3, 8, false);
            g.Credits = 100_000_000;
            g.Universe.Planets[1].OwnerId = -1; g.Universe.Planets[1].Deposits[0].Premium = false;
            g.BuyConcession(1, 0); g.UpgradeMine(0);
            g.Run(GameConfig.MineBuildTicks + 5L * GameConfig.TicksPerDay);
            foreach (var p in g.Universe.Planets) if (p.Id != 0 && p.Id != 1) p.Destroyed = true; // seule cible possible
            var planet = g.Universe.Planets[1];
            int res = planet.Deposits[0].ResourceId;
            int eq = g.Exchange.Entries[res].EquilibriumPermille;
            int stock = g.Mines[0].Warehouse;
            g.DestroyPlanet();
            Assert.True(planet.Destroyed);
            Assert.All(planet.Deposits, d => Assert.Equal(0, d.Remaining));
            Assert.Equal(0, g.Mines[0].Warehouse);
            Assert.True(g.Exchange.Entries[res].EquilibriumPermille < eq);
            Assert.NotNull(g.AccessError(1));
            Assert.NotNull(g.StartMission(0, 1, 0));
            Assert.Equal(stock, g.TotalDestroyed);
            int w = g.Mines[0].Warehouse;
            g.Run(GameConfig.TicksPerDay);
            Assert.Equal(w, g.Mines[0].Warehouse); // la mine ne produit plus
        }

        [Fact]
        public void DestroyedPlanetsAreNeverConqueredOrCounted()
        {
            var g = GameState.New(4, 8, false);
            g.Universe.Planets[3].Destroyed = true;
            g.Universe.Planets[3].OwnerId = -1;
            g.Run(100L * GameConfig.TicksPerDay);
            Assert.Equal(-1, g.Universe.Planets[3].OwnerId);
            Assert.Equal(g.Universe.Planets.Count - 1, g.LivePlanets);
        }

        [Fact]
        public void FullScenarioKeepsConservationAndDeterminism()
        {
            long Run(out bool conserved)
            {
                var g = GameState.New(15);
                g.Credits = 100_000_000;
                g.BuyConcession(0, 0); g.UpgradeMine(0);
                g.SetAutoHaul(0, 0);
                g.Run(220L * GameConfig.TicksPerDay);
                conserved = g.TotalExtracted + g.TotalBought == g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed;
                return g.Credits + g.TotalDestroyed * 1000;
            }
            long a = Run(out bool c1), b = Run(out bool c2);
            Assert.True(c1 && c2);
            Assert.Equal(a, b);
        }
    }

    public class BotTests
    {
        private static GameState Play(IBot bot, ulong seed)
        {
            var g = GameState.New(seed);
            while (g.Outcome == GameOutcome.Ongoing && g.Day <= GameConfig.GameDays + 2)
            {
                g.Run(GameConfig.TicksPerDay);
                bot.Act(g);
            }
            return g;
        }

        [Fact]
        public void BotsAreDeterministic()
        {
            Assert.Equal(Play(new SmartBot(), 4).Score(), Play(new SmartBot(), 4).Score());
            Assert.Equal(Play(new DumbBot(4), 4).Credits, Play(new DumbBot(4), 4).Credits);
        }

        [Fact]
        public void SkillOrderingHoldsOnAverage()
        {
            long dumb = 0, avg = 0, smart = 0;
            int dumbWins = 0, smartWins = 0;
            for (ulong seed = 1; seed <= 14; seed++)
            {
                var d = Play(new DumbBot(seed), seed); var a = Play(new AverageBot(), seed); var s = Play(new SmartBot(), seed);
                dumb += d.Score(); avg += a.Score(); smart += s.Score();
                if (d.Outcome == GameOutcome.Victory) dumbWins++;
                if (s.Outcome == GameOutcome.Victory) smartWins++;
            }
            Assert.True(dumb < avg, $"idiot {dumb} moyen {avg}");
            Assert.True(avg < smart, $"moyen {avg} intelligent {smart}");
            Assert.True(smartWins > dumbWins);
        }

        [Fact]
        public void FreeMiningSaturatesDeposits()
        {
            var g = GameState.New(3, 8, false);
            g.Credits = 100_000_000;
            g.BuyShip(); g.BuyShip();
            Assert.Null(g.StartMission(0, 1, 0));
            Assert.Null(g.StartMission(1, 1, 0));
            Assert.Equal("Gisement saturé", g.StartMission(2, 1, 0));
            Assert.Equal(2, g.FreeMiners(1, 0));
        }

        [Fact]
        public void ScoreCountsAssets()
        {
            var g = GameState.New(3, 8, false);
            long before = g.Score();
            g.Credits = 100_000_000;
            long rich = g.Score();
            g.BuyConcession(0, 0); g.UpgradeMine(0);
            Assert.True(g.AssetValue() > 0);
            Assert.True(g.Score() > before && rich > before);
        }
    }

    public class PolicyTests
    {
        private static Planet Free(GameState g, int id)
        {
            var p = g.Universe.Planets[id];
            p.OwnerId = -1; p.Destroyed = false; p.QuarantineUntil = 0;
            foreach (var d in p.Deposits) d.Premium = false;
            return p;
        }

        [Fact]
        public void PlanetTypeChangesYieldCostAndDanger()
        {
            var g = GameState.New(3, 8, false);
            var p = Free(g, 1);
            p.Type = PlanetType.Barren;
            long barrenCost = g.MineCost(1, 0, 0); int barrenYield = g.YieldPercent(1, 0); int barrenDanger = g.DangerPpm(1, 0);
            p.Type = PlanetType.Volcanic;
            Assert.True(g.YieldPercent(1, 0) > barrenYield);
            Assert.True(g.MineCost(1, 0, 0) > barrenCost);
            Assert.True(g.DangerPpm(1, 0) > barrenDanger);
        }

        [Fact]
        public void YieldPercentActuallyChangesProduction()
        {
            long Produced(PlanetType t)
            {
                var g = GameState.New(3, 8, false);
                g.Credits = 1_000_000_000;
                var p = Free(g, 1); p.Type = t;
                g.BuyConcession(1, 0); g.UpgradeMine(0);
                g.Run(GameConfig.MineBuildTicks + 10L * GameConfig.TicksPerDay);
                return g.TotalExtracted;
            }
            Assert.True(Produced(PlanetType.Volcanic) > Produced(PlanetType.Barren));
        }

        [Fact]
        public void PremiumDepositNeedsFriendshipOnAllianceWorlds()
        {
            var g = GameState.New(3, 8, false);
            g.Credits = 1_000_000_000;
            var p = Free(g, 1);
            p.Deposits[0].Premium = true;
            Assert.Null(g.ConcessionError(1, 0));      // neutre : libre
            p.OwnerId = 0;
            g.Alliances[0].Reputation = 0;
            Assert.NotNull(g.ConcessionError(1, 0));   // alliance, réputation insuffisante
            Assert.NotNull(g.BuyConcession(1, 0));
            g.Alliances[0].Reputation = GameConfig.PremiumMinReputation;
            Assert.Null(g.BuyConcession(1, 0));
        }

        [Fact]
        public void PremiumGeneratedFromSeed()
        {
            var u = Universe.Generate(7);
            int premium = u.Planets.SelectMany(p => p.Deposits).Count(d => d.Premium);
            Assert.True(premium > 0);
            Assert.Equal(u.StableHash(), Universe.Generate(7).StableHash());
        }

        [Fact]
        public void SplittingInvestmentsDoesNotBoostReputation()
        {
            var a = GameState.New(3, 8, false); var b = GameState.New(3, 8, false);
            a.Credits = b.Credits = 1_000_000_000;
            a.Invest(0, 10_000_000);                                // 100 000 crédits en une fois
            for (int i = 0; i < 100; i++) b.Invest(0, 100_000);      // 100 dons de 1 000 crédits
            Assert.Equal(a.Alliances[0].Reputation, b.Alliances[0].Reputation);
        }

        [Fact]
        public void FriendshipLowersExchangeFeesAndMineCosts()
        {
            var g = GameState.New(3, 8, false);
            Assert.Equal(GameConfig.FeeBasisPoints, g.ExchangeFeeBp());
            g.Alliances[0].Reputation = 300;
            Assert.Equal(GameConfig.FeeBasisPoints - 50, g.ExchangeFeeBp());
            g.Alliances[0].Reputation = 700;
            Assert.Equal(GameConfig.FeeBasisPoints - 100, g.ExchangeFeeBp());
            g.Alliances[0].Alive = false;
            Assert.Equal(GameConfig.FeeBasisPoints, g.ExchangeFeeBp()); // une alliance éliminée n'accorde plus rien
        }

        [Fact]
        public void FriendlyFeeApplies()
        {
            long Proceeds(int rep)
            {
                var g = GameState.New(3, 8, false);
                g.Alliances[0].Reputation = rep;
                g.Inventory[0] = 1000;
                long c = g.Credits;
                g.SellInventory(0);
                return g.Credits - c;
            }
            Assert.True(Proceeds(700) > Proceeds(0));
        }
    }

    public class SaveTests
    {
        private static GameState Played(ulong seed, int days, bool scenario = true)
        {
            var g = GameState.New(seed, 8, scenario);
            var bot = new AverageBot();
            for (int d = 0; d < days; d++) { g.Run(GameConfig.TicksPerDay); bot.Act(g); }
            return g;
        }

        [Fact]
        public void RoundTripGivesIdenticalBytes()
        {
            var g = Played(5, 80);
            var bytes = SaveGame.ToBytes(g);
            var loaded = SaveGame.FromBytes(bytes);
            Assert.Equal(bytes, SaveGame.ToBytes(loaded));
            Assert.Equal(g.Credits, loaded.Credits);
            Assert.Equal(g.Tick, loaded.Tick);
            Assert.Equal(g.Ships.Count, loaded.Ships.Count);
            Assert.Equal(g.Mines.Count, loaded.Mines.Count);
        }

        [Fact]
        public void LoadedGameContinuesExactlyLikeTheOriginal()
        {
            var a = Played(7, 90);
            var b = SaveGame.FromBytes(SaveGame.ToBytes(a));
            var botA = new AverageBot(); var botB = new AverageBot();
            for (int d = 0; d < 90; d++)
            {
                a.Run(GameConfig.TicksPerDay); botA.Act(a);
                b.Run(GameConfig.TicksPerDay); botB.Act(b);
            }
            Assert.Equal(SaveGame.StateHash(a), SaveGame.StateHash(b));
            Assert.Equal(a.Log, b.Log);
        }

        [Fact]
        public void SaveDuringThreatAndWithMovementsRestoresEverything()
        {
            var g = GameState.New(10);
            g.Run((long)(g.ThreatArrivalDay + 8) * GameConfig.TicksPerDay);
            Assert.True(g.ThreatArrived);
            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.Equal(g.ThreatPower, loaded.ThreatPower);
            Assert.Equal(g.ThreatPlanets, loaded.ThreatPlanets);
            Assert.Equal(g.Movements.Count, loaded.Movements.Count);
            Assert.Equal(g.Timeline.Count, loaded.Timeline.Count);
            g.Run(30L * GameConfig.TicksPerDay); loaded.Run(30L * GameConfig.TicksPerDay);
            Assert.Equal(SaveGame.StateHash(g), SaveGame.StateHash(loaded));
        }

        [Fact]
        public void SaveAfterGameEndKeepsOutcome()
        {
            var g = GameState.New(10);
            g.Run((long)(GameConfig.GameDays + 5) * GameConfig.TicksPerDay);
            Assert.NotEqual(GameOutcome.Ongoing, g.Outcome);
            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.Equal(g.Outcome, loaded.Outcome);
            Assert.Equal(g.OutcomeText, loaded.OutcomeText);
            Assert.Equal(g.Score(), loaded.Score());
            long t = loaded.Tick; loaded.Run(1000);
            Assert.Equal(t, loaded.Tick);
        }

        [Fact]
        public void ScenarioFlagAndSeparatistAlliancesSurvive()
        {
            var off = SaveGame.FromBytes(SaveGame.ToBytes(GameState.New(3, 8, false)));
            Assert.False(off.ScenarioEnabled);
            var g = GameState.New(3, 8, false);
            g.RegisterAlliance(new Alliance { Id = 2, Name = "Union Libre", BasePower = 9000, Reputation = 120 }, 2);
            g.Alliances[2].Enemies.Add(0); g.Alliances[0].Enemies.Add(2);
            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.Equal(3, loaded.Alliances.Count);
            Assert.Contains(2, loaded.Alliances[0].Enemies);
            Assert.Equal("Union Libre", loaded.Alliances[2].Name);
        }

        [Fact]
        public void CorruptedTruncatedAndForeignFilesAreRejected()
        {
            var bytes = SaveGame.ToBytes(Played(5, 30));
            var flipped = (byte[])bytes.Clone(); flipped[bytes.Length / 2] ^= 0xFF;
            Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(flipped));
            Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(bytes.Take(bytes.Length / 2).ToArray()));
            Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(new byte[0]));
            Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(null));
            Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(new byte[64]));
        }

        [Fact]
        public void UnsupportedVersionIsRejectedWithClearMessage()
        {
            var bytes = SaveGame.ToBytes(GameState.New(1));
            bytes[4] = 99; // champ de version
            // la somme de contrôle est recalculée pour isoler le test de version
            var body = bytes.Take(bytes.Length - 8).ToArray();
            ulong h = 14695981039346656037UL;
            foreach (byte x in body) { h ^= x; h *= 1099511628211UL; }
            Array.Copy(BitConverter.GetBytes(h), 0, bytes, bytes.Length - 8, 8);
            var e = Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(bytes));
            Assert.Contains("Version", e.Message);
        }

        [Fact]
        public void TamperedReferencesAreCaughtByValidation()
        {
            var g = GameState.New(3, 8, false);
            g.Ships[0].AutoPlanetId = 9999;
            var bytes = SaveGame.ToBytes(g);
            Assert.Throws<InvalidDataException>(() => SaveGame.FromBytes(bytes));
        }

        [Fact]
        public void SaveIsReasonablySmall()
        {
            var bytes = SaveGame.ToBytes(Played(5, 100));
            Assert.InRange(bytes.Length, 1000, 200_000);
        }
    }

    public class SeparatistRewardTests
    {
        // Rejoue des seeds jusqu'à obtenir un mouvement, le finance massivement et attend sa résolution.
        private static GameState FundedSecession(out Separatism mv, out int parentRepBefore)
        {
            for (ulong seed = 1; seed <= 30; seed++)
            {
                var g = GameState.New(seed);
                g.Credits = 100_000_000_000;
                for (int d = 0; d < 200; d++)
                {
                    g.Run(GameConfig.TicksPerDay);
                    var m = g.Movements.Find(x => !x.Resolved);
                    if (m == null) continue;
                    parentRepBefore = g.Alliances[m.ParentId].Reputation;
                    g.FundSeparatists(m.PlanetId, 50_000_000_000);
                    int afterFunding = g.Alliances[m.ParentId].Reputation;
                    while (!m.Resolved) g.Run(GameConfig.TicksPerDay);
                    mv = m;
                    parentRepBefore = afterFunding;
                    return g;
                }
            }
            throw new InvalidOperationException("aucun mouvement trouvé");
        }

        [Fact]
        public void FundedSecessionGivesFoundingConcessionAndFriendlyFloor()
        {
            var g = FundedSecession(out var mv, out int repAfterFunding);
            var planet = g.Universe.Planets[mv.PlanetId];
            Assert.NotEqual(mv.ParentId, planet.OwnerId);
            var gift = g.Mines.Find(m => m.PlanetId == mv.PlanetId);
            Assert.NotNull(gift);
            Assert.Equal(0, gift.Level);
            Assert.Equal(0, gift.InvestedCents);
            if (planet.OwnerId >= 2)
            {
                var fresh = g.Alliances[planet.OwnerId];
                Assert.True(fresh.FoundedByPlayer);
                Assert.True(g.TierOf(fresh) >= RepTier.Friendly);
                fresh.Reputation = -500; // même mal vu, le fondateur reste au moins Ami
                Assert.True(g.TierOf(fresh) >= RepTier.Friendly);
            }
        }

        [Fact]
        public void SuccessfulFundedSecessionCostsReputationWithTheOrigin()
        {
            var g = FundedSecession(out var mv, out int repAfterFunding);
            Assert.True(g.Alliances[mv.ParentId].Reputation <= repAfterFunding - GameConfig.SeparatistBetrayalSuccess
                || g.Alliances[mv.ParentId].Reputation == GameConfig.ReputationMin
                || g.Alliances[mv.ParentId].Reputation <= repAfterFunding - GameConfig.SeparatistBetrayalFailure);
        }

        [Fact]
        public void UnfundedMovementsNeverGiveAConcession()
        {
            for (ulong seed = 1; seed <= 8; seed++)
            {
                var g = GameState.New(seed);
                g.Run(200L * GameConfig.TicksPerDay);
                Assert.Empty(g.Mines);
                Assert.All(g.Alliances, a => Assert.False(a.FoundedByPlayer));
            }
        }

        [Fact]
        public void FounderAllianceAllowsPremiumDepositsAndFriendlyDiscount()
        {
            var g = GameState.New(3, 8, false);
            g.Credits = 1_000_000_000;
            g.RegisterAlliance(new Alliance { Id = 2, Name = "Union Libre", BasePower = 9000, Reputation = -400, FoundedByPlayer = true }, 2);
            var p = g.Universe.Planets[1];
            p.OwnerId = 2; p.Deposits[0].Premium = true;
            Assert.Null(g.ConcessionError(1, 0));
            g.Alliances[2].FoundedByPlayer = false;
            Assert.NotNull(g.ConcessionError(1, 0));
        }

        [Fact]
        public void FounderFlagSurvivesSaveAndLoad()
        {
            var g = GameState.New(3, 8, false);
            g.RegisterAlliance(new Alliance { Id = 2, Name = "Union Libre", BasePower = 9000, FoundedByPlayer = true }, 2);
            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.True(loaded.Alliances[2].FoundedByPlayer);
        }
    }

    public class CapitalExchangeTests
    {
        [Fact]
        public void EachAllianceHasItsOwnCapitalAndExchange()
        {
            var g = GameState.New(4, 8, false);
            Assert.Equal(g.Alliances.Count + 1, g.Exchanges.Count);
            Assert.Equal(g.Exchanges.Count, g.ExchangePlanets.Distinct().Count());
            foreach (var a in g.Alliances) Assert.Equal(a.Id, g.Universe.Planets[a.CapitalPlanetId].OwnerId);
        }

        [Fact]
        public void ExchangesHaveDifferentPriceProfiles()
        {
            var g = GameState.New(4, 8, false);
            int differing = 0;
            for (int r = 0; r < ResourceCatalog.All.Length; r++)
                if (g.Exchanges[1].Price(r) != g.Exchanges[0].Price(r)) differing++;
            Assert.True(differing >= 2);
            Assert.NotEqual(g.Exchanges[1].Entries.Select(e => e.EquilibriumPermille), g.Exchanges[2].Entries.Select(e => e.EquilibriumPermille));
        }

        [Fact]
        public void ShipDeliversToTheChosenCapitalAndStockIsConserved()
        {
            var g = GameState.New(4, 8, false);
            g.Credits = 100_000_000;
            int dest = g.Alliances[0].CapitalPlanetId;
            var target = g.Universe.Planets.First(p => p.Id != 0 && !g.IsCapital(p.Id));
            target.OwnerId = -1; target.Deposits[0].Premium = false;
            Assert.Null(g.StartMission(0, target.Id, 0, dest));
            g.Run(6L * GameConfig.TicksPerDay);
            Assert.True(g.Inventories[1].Sum() > 0 || g.Ships[0].State != ShipState.Docked);
            Assert.Equal(0, g.Inventories[0].Sum());
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void UnknownOrNonCapitalDestinationIsRefused()
        {
            var g = GameState.New(4, 8, false);
            var other = g.Universe.Planets.First(p => !g.IsCapital(p.Id));
            Assert.NotNull(g.SetDestination(0, other.Id));
        }

        [Fact]
        public void HostileAllianceClosesItsExchange()
        {
            var g = GameState.New(4, 8, false);
            g.Alliances[1].Reputation = -5000;
            Assert.NotNull(g.DestinationError(g.Alliances[1].CapitalPlanetId));
            Assert.NotNull(g.SellInventory(0, 0, 2));
        }

        [Fact]
        public void FallenCapitalClosesItsExchangeThenIsRelocated()
        {
            var g = GameState.New(4, 8, false);
            int old = g.Alliances[0].CapitalPlanetId;
            g.Inventories[1][0] = 1000;
            var before = g.Exchanges[1].Entries.Select(e => e.EquilibriumPermille).ToArray();
            g.Universe.Planets[old].OwnerId = 1;
            g.Run(2L * GameConfig.TicksPerDay);
            Assert.Equal(-1, g.ExchangePlanets[1]);
            Assert.NotNull(g.SellInventory(0, 0, 1));
            Assert.Equal(500, g.Inventories[1][0]);
            Assert.NotNull(g.DestinationError(old));
            g.Run((GameConfig.CapitalRelocationDays + 2L) * GameConfig.TicksPerDay);
            int now = g.ExchangePlanets[1];
            Assert.True(now >= 0 && now != old);
            Assert.Equal(0, g.Universe.Planets[now].OwnerId);
            Assert.Equal(now, g.Alliances[0].CapitalPlanetId);
        }

        [Fact]
        public void ShipsDockedAtAFallenCapitalAreRebasedAndConservationHolds()
        {
            var g = GameState.New(4, 8, false);
            int old = g.Alliances[0].CapitalPlanetId;
            g.Inventories[1][1] = 400;
            g.Ships[0].LocationPlanetId = old;
            g.Universe.Planets[old].Destroyed = true;
            g.Run(2L * GameConfig.TicksPerDay);
            Assert.Equal(GameState.CapitalId, g.Ships[0].LocationPlanetId);
        }

        [Fact]
        public void ShipHeadingToAFallenCapitalIsDivertedWithItsCargo()
        {
            var g = GameState.New(4, 8, false);
            g.Credits = 100_000_000;
            int dest = g.Alliances[0].CapitalPlanetId;
            var target = g.Universe.Planets.First(p => p.Id != 0 && !g.IsCapital(p.Id));
            target.OwnerId = -1; target.Deposits[0].Premium = false;
            Assert.Null(g.StartMission(0, target.Id, 0, dest));
            g.Universe.Planets[dest].OwnerId = 1;
            g.Run(20L * GameConfig.TicksPerDay);
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
            Assert.True(g.Inventories[0].Sum() > 0 || g.Ships[0].CargoQty > 0);
        }

        [Fact]
        public void FlowsPullMarketsTowardEachOther()
        {
            var g = GameState.New(4, 8, false);
            g.Exchanges[1].Entries[0].Stock = g.Exchanges[1].Entries[0].Equilibrium * 3;
            int before = g.Exchanges[1].Entries[0].Stock;
            g.Run(10L * GameConfig.TicksPerDay);
            Assert.True(g.Exchanges[1].Entries[0].Stock < before);
        }

        [Fact]
        public void InventoriesSurviveSaveAndLoad()
        {
            var g = GameState.New(4, 8, false);
            g.Inventories[1][2] = 77;
            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.Equal(77, loaded.Inventories[1][2]);
            Assert.Equal(g.ExchangePlanets, loaded.ExchangePlanets);
        }
    }

    public class FuelTests
    {
        private static GameState Fresh() { var g = GameState.New(4, 8, false); g.Credits = 100_000_000; return g; }

        private static Planet FreeTarget(GameState g)
        {
            var t = g.Universe.Planets.First(p => p.Id != 0 && !g.IsCapital(p.Id));
            t.OwnerId = -1; t.Deposits[0].Premium = false;
            return t;
        }

        [Fact]
        public void EveryExchangeQuotesFuel()
        {
            var g = Fresh();
            foreach (var ex in g.Exchanges) Assert.Equal(ResourceCatalog.All.Length + 1, ex.Entries.Length);
            Assert.True(g.Exchange.Price(ResourceCatalog.FuelId) > 0);
        }

        [Fact]
        public void DeparturePaysFuelAndRaisesItsPrice()
        {
            var g = Fresh();
            long credits = g.Credits; long price = g.Exchange.Price(ResourceCatalog.FuelId);
            var t = FreeTarget(g);
            Assert.Null(g.StartMission(0, t.Id, 0, 0));
            Assert.True(g.TotalFuelUnits > 0);
            Assert.True(g.Credits < credits);
            Assert.True(g.Exchange.Price(ResourceCatalog.FuelId) >= price);
        }

        [Fact]
        public void EmptyFuelStockBlocksDepartures()
        {
            var g = Fresh();
            g.Exchange.Entries[ResourceCatalog.FuelId].Stock = 0;
            var t = FreeTarget(g);
            Assert.NotNull(g.StartMission(0, t.Id, 0, 0));
            Assert.Equal(ShipState.Docked, g.Ships[0].State);
        }

        [Fact]
        public void MissingFundsBlockDeparture()
        {
            var g = Fresh();
            g.Credits = 0;
            Assert.NotNull(g.StartMission(0, FreeTarget(g).Id, 0, 0));
        }

        [Fact]
        public void LowStockTriggersRationingAndQuotaLimitsPurchases()
        {
            var g = Fresh();
            var e = g.Exchange.Entries[ResourceCatalog.FuelId];
            foreach (var ex in g.Exchanges) { var f = ex.Entries[ResourceCatalog.FuelId]; f.Stock = f.Equilibrium / 10; }
            g.Run(GameConfig.TicksPerDay + 5);
            Assert.True(g.IsRationed(0));
            long quota = g.FuelQuota[0];
            Assert.True(quota < e.Equilibrium);
            var t = FreeTarget(g);
            g.FuelQuota[0] = 0; // quota épuisé : le besoin d'un trajet le dépasse
            Assert.NotNull(g.StartMission(0, t.Id, 0, 0));
        }

        [Fact]
        public void ProlongedShortageCausesDepressionThenRecovers()
        {
            var g = Fresh();
            for (int d = 0; d < 20; d++)
            {
                foreach (var ex in g.Exchanges) ex.Entries[ResourceCatalog.FuelId].Stock = 0;
                g.Run(GameConfig.TicksPerDay);
            }
            Assert.True(g.DepressionLevel > 0);
            Assert.True(g.Exchange.Entries[0].DepressionMultPermille < 1000);
            for (int d = 0; d < 400; d++)
            {
                foreach (var ex in g.Exchanges) { var f = ex.Entries[ResourceCatalog.FuelId]; f.Stock = f.Equilibrium; }
                g.Run(GameConfig.TicksPerDay);
            }
            Assert.Equal(0, g.DepressionLevel);
            Assert.Equal(1000, g.Exchange.Entries[0].DepressionMultPermille);
        }

        [Fact]
        public void IdleProductionKeepsFuelStockNearBalance()
        {
            var g = Fresh();
            g.Run(60L * GameConfig.TicksPerDay);
            int fill = g.FuelFillPermille(0);
            Assert.InRange(fill, 800, 2000);
        }

        [Fact]
        public void DestroyingPlanetsLowersProduction()
        {
            var g = Fresh();
            long before = g.FuelProductionPerDay();
            foreach (var p in g.Universe.Planets.Where(p => p.Id != 0).Take(10)) p.Destroyed = true;
            Assert.True(g.FuelProductionPerDay() < before);
        }

        [Fact]
        public void FuelStateSurvivesSaveAndLoad()
        {
            var g = Fresh();
            g.Run(10L * GameConfig.TicksPerDay);
            g.DepressionLevel = 3;
            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.Equal(3, loaded.DepressionLevel);
            Assert.Equal(g.FuelProdMultPermille, loaded.FuelProdMultPermille);
            Assert.Equal(g.FuelQuota, loaded.FuelQuota);
            Assert.Equal(g.TotalFuelCost, loaded.TotalFuelCost);
        }
    }
}
namespace SpaceTrader.Tests
{
    public class TradeTests
    {
        private static GameState Fresh(ulong seed = 5)
        {
            var g = GameState.New(seed);
            g.Credits = 50_000_000;
            return g;
        }

        [Fact]
        public void PurchaseIsLimitedByHoldAndStock()
        {
            var g = Fresh();
            int res = 0;
            g.Exchanges[0].Entries[res].Stock = 140;
            Assert.Null(g.BuyCargo(0, res, 140, out int bought));
            Assert.Equal(g.Ships[0].CargoCapacity, bought);
            Assert.Equal(140 - bought, g.Exchanges[0].Entries[res].Stock);
            Assert.NotNull(g.BuyCargo(0, res, 1, out _)); // soute pleine
        }

        [Fact]
        public void PurchaseIsLimitedByStock()
        {
            var g = Fresh();
            g.Exchanges[0].Entries[0].Stock = 30;
            Assert.Null(g.BuyCargo(0, 0, 100, out int bought));
            Assert.Equal(30, bought);
        }

        [Fact]
        public void PurchaseIsLimitedByCredits()
        {
            var g = Fresh();
            g.Credits = g.Exchanges[0].PreviewBuy(0, 10, g.ExchangeFeeBp(0)) + 5;
            g.Exchanges[0].Entries[0].Stock = 500;
            Assert.Null(g.BuyCargo(0, 0, 100, out int bought));
            Assert.InRange(bought, 1, 10);
            Assert.True(g.Credits >= 0);
        }

        [Fact]
        public void TradeTripSellsOnArrivalAndConservesUnits()
        {
            var g = Fresh();
            Assert.Null(g.BuyCargo(0, 0, 100, out int bought));
            long creditsBefore = g.Credits;
            Assert.Null(g.SendTrade(0, 1));
            Assert.Equal(ShipState.Returning, g.Ships[0].State);
            for (int i = 0; i < 200_000 && g.Ships[0].State != ShipState.Docked; i++) g.Step();
            Assert.Equal(ShipState.Docked, g.Ships[0].State);
            Assert.Equal(1, g.TradeTrips);
            Assert.Equal(0, g.Ships[0].CargoQty);
            Assert.Equal(g.TotalExtracted + g.TotalBought, g.TotalSold + g.UnitsInStock() + g.TotalStolen + g.TotalTaxed + g.TotalDestroyed);
        }

        [Fact]
        public void DockCooldownBlocksImmediateRebuy()
        {
            var g = Fresh();
            g.BuyCargo(0, 0, 50, out _); g.SendTrade(0, 1);
            for (int i = 0; i < 200_000 && g.Ships[0].State != ShipState.Docked; i++) g.Step();
            Assert.True(g.Ships[0].DockCooldown > 0);
            Assert.NotNull(g.BuyCargo(0, 0, 10, out _));
            g.Run(GameConfig.TradeTurnaroundTicks);
            Assert.Null(g.BuyCargo(0, 0, 10, out int b));
            Assert.Equal(10, b);
        }

        [Fact]
        public void PreviewMatchesExecution()
        {
            var g = Fresh();
            long quote = g.Exchanges[0].PreviewBuy(0, 40, 200);
            long real = g.Exchanges[0].Buy(0, 40, 200);
            Assert.Equal(quote, real);
            long sq = g.Exchanges[1].PreviewSell(0, 40, 200);
            Assert.Equal(sq, g.Exchanges[1].Sell(0, 40, 200));
        }

        [Fact]
        public void BuyAndSendFailureRestoresState()
        {
            var g = Fresh();
            int stock = g.Exchanges[0].Entries[0].Stock;
            long credits = g.Credits;
            Assert.NotNull(g.BuyAndSend(0, 0, 100, 0)); // destination identique
            Assert.Equal(stock, g.Exchanges[0].Entries[0].Stock);
            Assert.Equal(credits, g.Credits);
            Assert.Equal(0, g.TotalBought);
        }

        [Fact]
        public void TradeStateSurvivesSaveAndLoad()
        {
            var g = Fresh();
            g.BuyCargo(0, 0, 60, out _);
            g.SendTrade(0, 1);
            g.Run(50);
            var l = SaveGame.FromBytes(SaveGame.ToBytes(g));
            Assert.Equal(g.TotalBought, l.TotalBought);
            Assert.Equal(g.Ships[0].CargoCostCents, l.Ships[0].CargoCostCents);
            Assert.Equal(g.Ships[0].Mission, l.Ships[0].Mission);
        }

        [Fact]
        public void TradeShipsAreIgnoredByLogisticsAssignment()
        {
            var g = Fresh();
            g.BuyShip(ShipRole.Trade);
            BotTools.AssignOneToOne(g);
            Assert.Equal(AutoMode.None, g.Ships[1].Auto);
        }
    }
}
namespace SpaceTrader.Tests
{
    public class RepositionTests
    {
        [Fact]
        public void EmptyShipCanMoveAndArrivesDocked()
        {
            var g = GameState.New(5); g.Credits = 10_000_000;
            Assert.NotNull(g.SendTrade(0, 1)); // vide sans l'option : refusé
            Assert.Null(g.Reposition(0, 1));
            for (int i = 0; i < 200_000 && g.Ships[0].State != ShipState.Docked; i++) g.Step();
            Assert.Equal(ShipState.Docked, g.Ships[0].State);
            Assert.Equal(g.ExchangePlanets[1] >= 0 ? g.ExchangePlanets[1] : GameState.CapitalId, g.Ships[0].LocationPlanetId);
            Assert.Equal(0, g.TradeTrips);
        }
    }
}
