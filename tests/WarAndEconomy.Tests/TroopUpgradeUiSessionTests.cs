using System;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the upgrade UI session state machine and its stale-callback protection.</summary>
    public class TroopUpgradeUiSessionTests {
        /// <summary>A new session starts at the target step with a fresh window number.</summary>
        [Fact]
        public void Session_Fresh_StartsAtTargetStep() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            Assert.Equal(TroopUpgradeUiStep.Target, session.Step);
            Assert.Equal(1, session.WindowNumber);
            Assert.False(session.IsClosed);
            Assert.Equal(1, session.Quantity);
        }

        /// <summary>The full happy path walks target, variant, quantity, and summary.</summary>
        [Fact]
        public void Session_HappyPath_ReachesSummaryWithSelection() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            Assert.True(session.AcceptTarget(1, TroopUpgradeUiStep.Target, 3));
            Assert.Equal(TroopUpgradeUiStep.Variant, session.Step);
            Assert.True(session.AcceptVariant(1, TroopUpgradeUiStep.Variant, "variant#0", 3));
            Assert.Equal(TroopUpgradeUiStep.Quantity, session.Step);
            Assert.True(session.AcceptQuantity(1, TroopUpgradeUiStep.Quantity, 2));
            Assert.Equal(TroopUpgradeUiStep.Summary, session.Step);
            Assert.Equal(2, session.Quantity);
            Assert.True(session.CanConfirm(1, TroopUpgradeUiStep.Summary));
            Assert.True(session.AcceptConfirm(1, TroopUpgradeUiStep.Summary));
            Assert.True(session.IsClosed);
        }

        /// <summary>A quantity above the maximum is clamped, never silently oversized.</summary>
        [Fact]
        public void Session_QuantityAboveMax_Clamps() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            session.AcceptTarget(1, TroopUpgradeUiStep.Target, 2);
            session.AcceptVariant(1, TroopUpgradeUiStep.Variant, "variant#0", 2);
            session.AcceptQuantity(1, TroopUpgradeUiStep.Quantity, 99);
            Assert.Equal(2, session.Quantity);
        }

        /// <summary>Going back from the summary resets the quantity and the selection.</summary>
        [Fact]
        public void Session_Back_ResetsQuantityAndSelection() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            session.AcceptTarget(1, TroopUpgradeUiStep.Target, 3);
            session.AcceptVariant(1, TroopUpgradeUiStep.Variant, "variant#0", 3);
            session.AcceptQuantity(1, TroopUpgradeUiStep.Quantity, 2);
            Assert.True(session.AcceptBack(1, TroopUpgradeUiStep.Summary));
            Assert.Equal(TroopUpgradeUiStep.Variant, session.Step);
            Assert.Equal(1, session.Quantity);
            Assert.Null(session.SelectedVariantSignature);
            Assert.False(session.CanConfirm(1, TroopUpgradeUiStep.Summary));
        }

        /// <summary>A stale window number is rejected at every step (U28).</summary>
        [Fact]
        public void Session_StaleWindow_RejectedEverywhere() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            Assert.False(session.AcceptTarget(2, TroopUpgradeUiStep.Target, 3));
            Assert.False(session.AcceptVariant(2, TroopUpgradeUiStep.Variant, "v", 3));
            Assert.False(session.AcceptQuantity(2, TroopUpgradeUiStep.Quantity, 1));
            Assert.False(session.AcceptBack(2, TroopUpgradeUiStep.Summary));
            Assert.False(session.CanConfirm(2, TroopUpgradeUiStep.Summary));
            Assert.False(session.AcceptConfirm(2, TroopUpgradeUiStep.Summary));
            Assert.Equal(TroopUpgradeUiStep.Target, session.Step);
        }

        /// <summary>A stale step with the right window is rejected.</summary>
        [Fact]
        public void Session_StaleStep_Rejected() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            Assert.False(session.AcceptVariant(1, TroopUpgradeUiStep.Variant, "v", 3));
            Assert.False(session.AcceptQuantity(1, TroopUpgradeUiStep.Quantity, 1));
            Assert.False(session.AcceptConfirm(1, TroopUpgradeUiStep.Summary));
        }

        /// <summary>A closed session rejects every later callback and confirm.</summary>
        [Fact]
        public void Session_Closed_RejectsLaterCallbacks() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            session.AcceptTarget(1, TroopUpgradeUiStep.Target, 3);
            session.Close();
            Assert.True(session.IsClosed);
            Assert.False(session.AcceptVariant(1, TroopUpgradeUiStep.Variant, "v", 3));
            Assert.False(session.CanConfirm(1, TroopUpgradeUiStep.Summary));
            Assert.False(session.AcceptConfirm(1, TroopUpgradeUiStep.Summary));
        }

        /// <summary>A confirm without a selected variant never passes.</summary>
        [Fact]
        public void Session_ConfirmWithoutVariant_Rejects() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            session.AcceptTarget(1, TroopUpgradeUiStep.Target, 0);
            Assert.False(session.CanConfirm(1, TroopUpgradeUiStep.Summary));
        }

        /// <summary>A repeated confirm on the same session applies only once.</summary>
        [Fact]
        public void Session_RepeatedConfirm_SecondRejected() {
            var session = new TroopUpgradeUiSession("campaign-1", FirstChainProfile.Id, 1);
            session.AcceptTarget(1, TroopUpgradeUiStep.Target, 3);
            session.AcceptVariant(1, TroopUpgradeUiStep.Variant, "variant#0", 3);
            session.AcceptQuantity(1, TroopUpgradeUiStep.Quantity, 1);
            Assert.True(session.AcceptConfirm(1, TroopUpgradeUiStep.Summary));
            Assert.False(session.AcceptConfirm(1, TroopUpgradeUiStep.Summary));
        }

        /// <summary>The registry invalidates the previous session when a new one opens.</summary>
        [Fact]
        public void Registry_Open_ReplacesPreviousSession() {
            var registry = new TroopUpgradeUiSessionRegistry();
            TroopUpgradeUiSession first = registry.Open("campaign-1", FirstChainProfile.Id);
            TroopUpgradeUiSession second = registry.Open("campaign-1", FirstChainProfile.Id);
            Assert.True(first.IsClosed);
            Assert.NotEqual(first.WindowNumber, second.WindowNumber);
            Assert.Same(second, registry.Current);
        }

        /// <summary>A load resets the registry so old window numbers can never revive.</summary>
        [Fact]
        public void Registry_Reset_ClearsSessions() {
            var registry = new TroopUpgradeUiSessionRegistry();
            registry.Open("campaign-1", FirstChainProfile.Id);
            registry.Reset();
            Assert.Null(registry.Current);
            TroopUpgradeUiSession reopened = registry.Open("campaign-1", FirstChainProfile.Id);
            Assert.Equal(1, reopened.WindowNumber);
        }

        /// <summary>An invalid session identity is refused at construction.</summary>
        [Theory]
        [InlineData("", "profile", 1)]
        [InlineData("campaign", "", 1)]
        [InlineData("campaign", "profile", 0)]
        public void Session_InvalidIdentity_Throws(string campaignId, string profileId, int window) {
            Assert.ThrowsAny<ArgumentException>(() => new TroopUpgradeUiSession(campaignId, profileId, window));
        }
    }
}
