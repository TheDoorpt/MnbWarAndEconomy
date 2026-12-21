using System;
using WarAndEconomy.Economy.FirstChain;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure reservation, delivery guard, and loss rules of the supply trip.</summary>
    public class SupplyRulesTests {
        /// <summary>Equal positive deltas covering the quota reserve exactly the quota.</summary>
        [Fact]
        public void ComputeReservation_CoveredDelta_ReservesQuota() {
            SupplyReservationOutcome outcome = SupplyRules.ComputeReservation(9, 6, 2, 5, 1, out int reserved);
            Assert.Equal(SupplyReservationOutcome.Reserve, outcome);
            Assert.Equal(1, reserved);
        }

        /// <summary>A delta below the quota waits; the cargo stays ordinary.</summary>
        [Fact]
        public void ComputeReservation_SmallDelta_Waits() {
            SupplyReservationOutcome outcome = SupplyRules.ComputeReservation(9, 8, 2, 3, 5, out int reserved);
            Assert.Equal(SupplyReservationOutcome.Wait, outcome);
            Assert.Equal(0, reserved);
        }

        /// <summary>No movement at all waits for the next send.</summary>
        [Fact]
        public void ComputeReservation_NoMovement_Waits() {
            Assert.Equal(SupplyReservationOutcome.Wait,
                SupplyRules.ComputeReservation(9, 9, 2, 2, 1, out _));
        }

        /// <summary>Disagreeing deltas are uncertain, never a silent reservation.</summary>
        [Theory]
        [InlineData(9, 6, 2, 4)]
        [InlineData(9, 10, 2, 5)]
        [InlineData(9, 9, 2, 1)]
        public void ComputeReservation_Mismatch_Uncertain(int vb, int va, int cb, int ca) {
            Assert.Equal(SupplyReservationOutcome.Uncertain,
                SupplyRules.ComputeReservation(vb, va, cb, ca, 1, out _));
        }

        /// <summary>A non-positive quota is a programming error.</summary>
        [Fact]
        public void ComputeReservation_BadQuota_Throws() {
            Assert.ThrowsAny<ArgumentOutOfRangeException>(
                () => SupplyRules.ComputeReservation(1, 0, 0, 1, 0, out _));
        }

        /// <summary>A foreign party never reaches the guard branches.</summary>
        [Fact]
        public void DecideDelivery_ForeignCarrier_NotOurs() {
            Assert.Equal(SupplyRules.DeliveryDecision.NotOurs, SupplyRules.DecideDelivery(
                false, true, true, true, true, true));
        }

        /// <summary>Our carrier in transit at the receiver with the reserve proceeds.</summary>
        [Fact]
        public void DecideDelivery_AllGood_Proceeds() {
            Assert.Equal(SupplyRules.DeliveryDecision.Proceed, SupplyRules.DecideDelivery(
                true, true, true, true, true, true));
        }

        /// <summary>Every broken precondition blocks this party's sale only.</summary>
        [Theory]
        [InlineData(true, false, true, true, true)]
        [InlineData(true, true, false, true, true)]
        [InlineData(true, true, true, false, true)]
        [InlineData(true, true, true, true, false)]
        [InlineData(true, true, true, true, true, false)]
        public void DecideDelivery_Broken_PreconditionBlocks(bool own, bool transit, bool receiver,
            bool available, bool smithy, bool reserve = true) {
            Assert.Equal(SupplyRules.DeliveryDecision.Block, SupplyRules.DecideDelivery(
                own, transit, receiver, available, smithy, reserve));
        }

        /// <summary>A covered remainder keeps the trip; the taken items were ordinary cargo.</summary>
        [Fact]
        public void ResolveLoss_CoveredRemainder_Keeps() {
            Assert.Equal(SupplyRules.LossOutcome.Keep, SupplyRules.ResolveLoss(1, 2, 3));
            Assert.Equal(SupplyRules.LossOutcome.Keep, SupplyRules.ResolveLoss(1, 0, 5));
        }

        /// <summary>A proven removal below the reserve is Lost, never compensated.</summary>
        [Fact]
        public void ResolveLoss_UncoveredRemainder_Lost() {
            Assert.Equal(SupplyRules.LossOutcome.Lost, SupplyRules.ResolveLoss(1, 1, 0));
            Assert.Equal(SupplyRules.LossOutcome.Lost, SupplyRules.ResolveLoss(2, 3, 1));
        }

        /// <summary>Negative observations are uncertain, not lost.</summary>
        [Fact]
        public void ResolveLoss_NegativeNumbers_Uncertain() {
            Assert.Equal(SupplyRules.LossOutcome.Uncertain, SupplyRules.ResolveLoss(1, -1, 0));
            Assert.Equal(SupplyRules.LossOutcome.Uncertain, SupplyRules.ResolveLoss(1, 1, -2));
        }

        /// <summary>Only a Loaded shipment releases on disable; a transit trip keeps its address.</summary>
        [Theory]
        [InlineData(SupplyPhase.NoShipment, false)]
        [InlineData(SupplyPhase.Loaded, true)]
        [InlineData(SupplyPhase.InTransit, false)]
        [InlineData(SupplyPhase.Delivered, false)]
        [InlineData(SupplyPhase.Lost, false)]
        [InlineData(SupplyPhase.Uncertain, false)]
        public void DisableReleases_OnlyLoaded(SupplyPhase phase, bool expected) {
            Assert.Equal(expected, SupplyRules.DisableReleases(phase));
        }
    }
}