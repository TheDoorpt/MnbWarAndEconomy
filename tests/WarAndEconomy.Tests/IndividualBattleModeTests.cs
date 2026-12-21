using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using WarAndEconomy.Equipment.Individual;
using Xunit;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure battle-mode selection, support decision, and pre-spawn binding.</summary>
    public class IndividualBattleModeTests {
        /// <summary>Exactly one handler owns a battle; two commitments are a conflict.</summary>
        [Theory]
        [InlineData(false, false, 0)]
        [InlineData(true, false, 1)]
        [InlineData(false, true, 2)]
        [InlineData(true, true, 3)]
        public void SelectHandler_OneOwnerOrConflict(bool legacy, bool firstChain, int expected) {
            Assert.Equal((BattleHandlerChoice)expected, IndividualBattleMode.SelectHandler(legacy, firstChain));
        }

        /// <summary>Without tracked participants the battle stays vanilla whatever its shape.</summary>
        [Fact]
        public void Decide_NoTrackedParticipants_Vanilla() {
            var facts = new IndividualBattleFacts(false, true, false, false, false, true, 3, 3, false, true);
            (IndividualBattleSupportResult result, string reason) = IndividualBattleSupport.Decide(facts);
            Assert.Equal(IndividualBattleSupportResult.Vanilla, result);
            Assert.Equal("", reason);
        }

        /// <summary>A supported personal field battle prepares.</summary>
        [Fact]
        public void Decide_SupportedFieldBattle_Prepare() {
            (IndividualBattleSupportResult result, string reason) = IndividualBattleSupport.Decide(Supported());
            Assert.Equal(IndividualBattleSupportResult.Prepare, result);
            Assert.Equal("", reason);
        }

        /// <summary>Each unsupported shape refuses with a non-empty structured reason.</summary>
        [Theory]
        [InlineData(0, "field")]
        [InlineData(1, "Naval")]
        [InlineData(2, "player")]
        [InlineData(3, "player")]
        [InlineData(4, "Automatic")]
        [InlineData(5, "absent")]
        [InlineData(6, "Mixed")]
        [InlineData(7, "Mixed")]
        [InlineData(8, "ambiguous")]
        public void Decide_UnsupportedBattle_RefusesWithReason(int variant, string reasonPart) {
            IndividualBattleFacts facts = FactsFor(variant);
            (IndividualBattleSupportResult result, string reason) = IndividualBattleSupport.Decide(facts);
            Assert.Equal(IndividualBattleSupportResult.Refuse, result);
            Assert.Contains(reasonPart, reason);
        }

        /// <summary>Builds the unsupported fact variations by index.</summary>
        private static IndividualBattleFacts FactsFor(int variant) {
            return variant switch {
                0 => Supported(isFieldBattle: false),
                1 => Supported(isNaval: true),
                2 => Supported(isPlayerEvent: false),
                3 => Supported(playerSideKnown: false),
                4 => Supported(autoResolveSimulated: true),
                5 => Supported(mainPartyInBattle: false),
                6 => Supported(attackerPartyCount: 2),
                7 => Supported(defenderPartyCount: 3),
                8 => Supported(rosterAmbiguous: true),
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            };
        }

        /// <summary>Builds the supported baseline and overrides one fact.</summary>
        private static IndividualBattleFacts Supported(bool isFieldBattle = true, bool isNaval = false,
            bool isPlayerEvent = true, bool playerSideKnown = true, bool mainPartyInBattle = true,
            bool autoResolveSimulated = false, int attackerPartyCount = 1, int defenderPartyCount = 1,
            bool rosterAmbiguous = false) {
            return new IndividualBattleFacts(isFieldBattle, isNaval, isPlayerEvent, playerSideKnown,
                mainPartyInBattle, autoResolveSimulated, attackerPartyCount, defenderPartyCount, true,
                rosterAmbiguous);
        }

        /// <summary>The healthy records bind to the sorted unique descriptors in stable order.</summary>
        [Fact]
        public void TryBind_FreshRoster_BindsInStableOrder() {
            bool ok = IndividualBattleBinding.TryBind(new[] { 7, 3, 5 }, new[] { 90, 10, 50 }, 0,
                false, Array.Empty<IndividualBinding>(), out IReadOnlyList<IndividualBinding> bindings, out string error);
            Assert.True(ok);
            Assert.Equal("", error);
            AssertSeeds(bindings, (3, 10), (5, 50), (7, 90));
        }

        /// <summary>A repeated preparation of the same roster keeps the confirmed bindings.</summary>
        [Fact]
        public void TryBind_RepeatedSameRoster_Idempotent() {
            var existing = new[] { new IndividualBinding(3, 10), new IndividualBinding(7, 90) };
            bool ok = IndividualBattleBinding.TryBind(new[] { 7, 3 }, new[] { 90, 10 }, 0,
                true, existing, out IReadOnlyList<IndividualBinding> bindings, out string error);
            Assert.True(ok);
            Assert.Equal("", error);
            AssertSeeds(bindings, (3, 10), (7, 90));
        }

        /// <summary>Checks the binding pairs in order.</summary>
        private static void AssertSeeds(IReadOnlyList<IndividualBinding> bindings, params (int, int)[] expected) {
            var actual = new List<(int, int)>();
            foreach (IndividualBinding binding in bindings) {
                actual.Add((binding.SoldierId, binding.DescriptorSeed));
            }
            Assert.Equal(expected, actual);
        }

        /// <summary>A rebuilt roster after the first binding is a refusal, never a redistribution.</summary>
        [Theory]
        [InlineData(new[] { 3, 7 }, new[] { 10, 91 })]
        [InlineData(new[] { 3, 8 }, new[] { 10, 90 })]
        public void TryBind_RebuiltRoster_Refuses(int[] soldiers, int[] seeds) {
            var existing = new[] { new IndividualBinding(3, 10), new IndividualBinding(7, 90) };
            bool ok = IndividualBattleBinding.TryBind(soldiers, seeds, 0, true, existing,
                out _, out string error);
            Assert.False(ok);
            Assert.Contains("rebuilt", error);
        }

        /// <summary>Missing, duplicated, or non-positive descriptors refuse the bind.</summary>
        [Theory]
        [InlineData(new[] { 3, 7 }, new[] { 10 })]
        [InlineData(new[] { 3, 7 }, new[] { 10, 10 })]
        [InlineData(new[] { 3, 7 }, new[] { 10, -5 })]
        [InlineData(new int[0], new int[0])]
        public void TryBind_BadDescriptors_Refuses(int[] soldiers, int[] seeds) {
            Assert.False(IndividualBattleBinding.TryBind(soldiers, seeds, 0, false,
                Array.Empty<IndividualBinding>(), out _, out string error));
            Assert.NotEqual("", error);
        }

        /// <summary>A duplicated record ID in the list refuses the bind.</summary>
        [Fact]
        public void TryBind_DuplicateSoldier_Refuses() {
            Assert.False(IndividualBattleBinding.TryBind(new[] { 3, 3 }, new[] { 10, 20 }, 0, false,
                Array.Empty<IndividualBinding>(), out _, out string error));
            Assert.Contains("twice", error);
        }

        /// <summary>A negative wounded count refuses the bind.</summary>
        [Fact]
        public void TryBind_NegativeWounded_Refuses() {
            Assert.False(IndividualBattleBinding.TryBind(new[] { 3 }, new[] { 10 }, -1, false,
                Array.Empty<IndividualBinding>(), out _, out string error));
            Assert.Contains("negative", error);
        }
    }

    /// <summary>Checks the personal kit build and the actual-slot verification without a scene.</summary>
    public class IndividualBattleKitTests {
        /// <summary>Every unsupported scene flag refuses with its own reason.</summary>
        [Theory]
        [InlineData(true, false, false, false, false, "No-weapons")]
        [InlineData(false, true, false, false, false, "Civilian")]
        [InlineData(false, false, true, false, false, "Banner")]
        [InlineData(false, false, false, true, false, "Explicit")]
        [InlineData(false, false, false, false, true, "Mounted")]
        public void CheckSceneSupport_RejectsEachFlag(bool noWeapons, bool civilian, bool banner,
            bool explicitEquipment, bool mounted, string reasonPart) {
            string reason = IndividualBattleKit.CheckSceneSupport(noWeapons, civilian, banner,
                explicitEquipment, mounted);
            Assert.Contains(reasonPart, reason);
        }

        /// <summary>A plain supported scene passes the flag check.</summary>
        [Fact]
        public void CheckSceneSupport_SupportedScene_Passes() {
            Assert.Equal("", IndividualBattleKit.CheckSceneSupport(false, false, false, false, false));
        }

        /// <summary>Supported, unique, matching slots pass; anything else is diagnosed.</summary>
        [Fact]
        public void CheckSlots_DiagnosesUnsupportedSlots() {
            Assert.Equal("", IndividualBattleKit.CheckSlots(new[] { Slot(0), Slot(5) }));
            Assert.Contains("outside the supported", IndividualBattleKit.CheckSlots(new[] { Slot(2) }));
            Assert.Contains("twice", IndividualBattleKit.CheckSlots(new[] { Slot(5), Slot(5) }));
            var empty = new IndividualKitSlot(6, "leather_boots", "", default);
            Assert.Contains("no live item", IndividualBattleKit.CheckSlots(new[] { empty }));
            var mismatch = new IndividualKitSlot(6, "other_item", "", new EquipmentElement(new ItemObject("leather_boots")));
            Assert.Contains("does not match", IndividualBattleKit.CheckSlots(new[] { mismatch }));
        }

        /// <summary>The built kit holds exactly the saved slots and leaves the rest empty.</summary>
        [Fact]
        public void BuildKit_HoldsExactlySavedSlots() {
            var sword = new ItemObject("simple_sabre_sword_t2");
            var shield = new ItemObject("teutonic_shield");
            var element = new EquipmentElement(sword);
            GameEquipment kit = IndividualBattleKit.BuildKit(new[] {
                new IndividualKitSlot(0, "simple_sabre_sword_t2", "", element),
                new IndividualKitSlot(1, "teutonic_shield", "", new EquipmentElement(shield)),
            });
            Assert.Same(sword, kit[EquipmentIndex.Weapon0].Item);
            Assert.Same(shield, kit[EquipmentIndex.Weapon1].Item);
            for (int index = 2; index < (int)EquipmentIndex.NumEquipmentSetSlots; index++) {
                Assert.Null(kit[index].Item);
            }
        }

        /// <summary>The verification requires every issued slot and every empty slot to match.</summary>
        [Fact]
        public void VerifyAgentEquipment_ChecksAllSlots() {
            var sword = new ItemObject("simple_sabre_sword_t2");
            var modifier = new ItemModifier();
            var element = new EquipmentElement(sword, modifier);
            var slots = new[] { new IndividualKitSlot(0, "simple_sabre_sword_t2", "balanced", element) };
            var good = new GameEquipment();
            good[EquipmentIndex.Weapon0] = element;
            Assert.True(IndividualBattleKit.VerifyAgentEquipment(good, slots));

            var wrongModifier = new GameEquipment();
            wrongModifier[EquipmentIndex.Weapon0] = new EquipmentElement(sword);
            Assert.False(IndividualBattleKit.VerifyAgentEquipment(wrongModifier, slots));

            var extraItem = new GameEquipment();
            extraItem[EquipmentIndex.Weapon0] = element;
            extraItem[EquipmentIndex.Body] = new EquipmentElement(new ItemObject("extra_armor"));
            Assert.False(IndividualBattleKit.VerifyAgentEquipment(extraItem, slots));

            var missing = new GameEquipment();
            Assert.False(IndividualBattleKit.VerifyAgentEquipment(missing, slots));
            Assert.False(IndividualBattleKit.VerifyAgentEquipment(null, slots));
        }

        /// <summary>Building from invalid slots throws instead of silently dropping kit parts.</summary>
        [Fact]
        public void BuildKit_InvalidSlots_Throws() {
            Assert.Throws<ArgumentException>(() => IndividualBattleKit.BuildKit(new[] { Slot(2) }));
        }

        /// <summary>Builds one valid kit slot with a live element.</summary>
        private static IndividualKitSlot Slot(int slotIndex) {
            return new IndividualKitSlot(slotIndex, "test_item", "",
                new EquipmentElement(new ItemObject("test_item")));
        }
    }
}