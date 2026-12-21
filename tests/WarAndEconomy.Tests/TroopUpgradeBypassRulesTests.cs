using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure refusal rules of the vanilla bypass protection.</summary>
    public class TroopUpgradeBypassRulesTests {
        /// <summary>Only the two tracked branch troops are protected.</summary>
        [Theory]
        [InlineData(FirstChainProfile.SourceTroopId, true)]
        [InlineData(FirstChainProfile.TargetTroopId, true)]
        [InlineData("imperial_archer", false)]
        [InlineData("serjian_recruit", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsTrackedTroop_OnlyBranchTroops(string? troopId, bool expected) {
            Assert.Equal(expected, TroopUpgradeBypassRules.IsTrackedTroop(troopId));
        }

        /// <summary>A tracked upgrade refuses regardless of target, count, or input method.</summary>
        [Fact]
        public void ShouldReject_TrackedUpgrade_AlwaysRefuses() {
            Assert.True(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.UpgradeTroop,
                FirstChainProfile.SourceTroopId, mainPartyOnScreen: false, mainPartyHasTracked: false));
            Assert.True(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.UpgradeTroop,
                FirstChainProfile.TargetTroopId, mainPartyOnScreen: true, mainPartyHasTracked: true));
        }

        /// <summary>Prisoner recruitment of a tracked type refuses; other types stay vanilla.</summary>
        [Fact]
        public void ShouldReject_TrackedPrisonerRecruit_RefusesOthersPass() {
            Assert.True(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.RecruitTroop,
                FirstChainProfile.SourceTroopId, mainPartyOnScreen: true, mainPartyHasTracked: true));
            Assert.False(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.RecruitTroop,
                "imperial_archer", mainPartyOnScreen: true, mainPartyHasTracked: false));
        }

        /// <summary>A tracked transfer refuses whenever the main party is on screen, in both directions.</summary>
        [Fact]
        public void ShouldReject_TrackedTransfer_RefusesOnlyWithMainParty() {
            Assert.True(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.TransferTroop,
                FirstChainProfile.TargetTroopId, mainPartyOnScreen: true, mainPartyHasTracked: true));
            Assert.False(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.TransferTroop,
                FirstChainProfile.TargetTroopId, mainPartyOnScreen: false, mainPartyHasTracked: false));
            Assert.False(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.TransferTroop,
                "imperial_archer", mainPartyOnScreen: true, mainPartyHasTracked: false));
        }

        /// <summary>The whole-package transfer refuses when the main party roster holds a tracked type.</summary>
        [Fact]
        public void ShouldReject_TransferAll_RefusesOnlyTrackedPackages() {
            Assert.True(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.TransferAllTroops,
                characterId: null, mainPartyOnScreen: true, mainPartyHasTracked: true));
            Assert.False(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.TransferAllTroops,
                characterId: null, mainPartyOnScreen: true, mainPartyHasTracked: false));
            Assert.False(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.TransferAllTroops,
                characterId: null, mainPartyOnScreen: false, mainPartyHasTracked: true));
        }

        /// <summary>Sorting, reordering, and every other command family stay allowed.</summary>
        [Fact]
        public void ShouldReject_OtherCommands_AlwaysPass() {
            Assert.False(TroopUpgradeBypassRules.ShouldReject(PartyScreenCommandKind.Other,
                FirstChainProfile.SourceTroopId, mainPartyOnScreen: true, mainPartyHasTracked: true));
        }
    }
}
