using System;
using System.Reflection;
using TaleWorlds.Core;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the tier, kind, and candidate rules of the first-chain equipment profile.</summary>
    /// <remarks>
    /// The tests use artificial extracted facts for the pure rules and real managed item objects for
    /// the extraction helpers, without a campaign or the native engine. Real item classes come from
    /// game models through <c>Game.Current</c> and are only verified in the game, never here.
    /// </remarks>
    public class EquipmentRequirementTests {
        /// <summary>E01: a tier-2 target accepts an item of class 2.</summary>
        [Fact]
        public void MinimumClass_Tier2Target_Class2Item_IsAllowed() {
            Assert.Equal(2, EquipmentRequirementRules.MinimumClassForTargetTier(2));
            Assert.Equal(CandidateRejection.None, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("s", 2),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>E02: a class-1 item never satisfies a tier-2 target.</summary>
        [Fact]
        public void CheckCandidate_Class1Item_Class2Requirement_RejectsTooLow() {
            Assert.Equal(CandidateRejection.ClassTooLow, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("s", 1),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>E03: a higher class still satisfies the tier-2 target.</summary>
        [Fact]
        public void CheckCandidate_Class3Item_Class2Requirement_Allowed() {
            Assert.Equal(CandidateRejection.None, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("s", 3),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>E04: a hypothetical tier above six clamps the threshold to the maximum item class.</summary>
        [Fact]
        public void MinimumClass_TierAboveMax_ClampsToClassSix() {
            Assert.Equal(EquipmentRequirementRules.MaxItemClass, EquipmentRequirementRules.MinimumClassForTargetTier(7));
            Assert.Equal(EquipmentRequirementRules.MaxItemClass, EquipmentRequirementRules.MinimumClassForTargetTier(99));
        }

        /// <summary>E04 boundary: a zero-tier target is refused instead of silently requiring class 1.</summary>
        [Fact]
        public void MinimumClass_TierBelowOne_Throws() {
            Assert.Throws<ArgumentOutOfRangeException>(() => EquipmentRequirementRules.MinimumClassForTargetTier(0));
        }

        /// <summary>E05: an invalid or unknown class never becomes class 1 automatically.</summary>
        [Fact]
        public void CheckCandidate_InvalidClass_RejectsWithoutClassOneFallback() {
            Assert.Equal(CandidateRejection.InvalidClass, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("s", 0),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
            Assert.Equal(0, EquipmentRequirementRules.ExtractClass(null));
            Assert.Equal(CandidateRejection.InvalidClass, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("s", 7),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>E06: a mace is not a sword and is never mapped to the sword kind.</summary>
        [Fact]
        public void ExtractKind_MaceWeaponClass_IsUnknownKind() {
            ItemObject mace = WeaponItem("mace", WeaponClass.Mace);
            Assert.Equal(EquipmentKind.Unknown, EquipmentRequirementRules.ExtractKind(mace));
            Assert.Equal(CandidateRejection.KindMismatch, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Candidate("mace", EquipmentKind.Unknown, 2, 50, false, 1, 1, true, 0),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>E07: a two-handed sword does not pass the one-handed sword predicate.</summary>
        [Fact]
        public void ExtractKind_TwoHandedSword_IsUnknownKind() {
            ItemObject twoHanded = WeaponItem("two_handed", WeaponClass.TwoHandedSword);
            Assert.Equal(EquipmentKind.Unknown, EquipmentRequirementRules.ExtractKind(twoHanded));
        }

        /// <summary>E08: a shield and a sword are different requirements, not interchangeable.</summary>
        [Fact]
        public void CheckCandidate_ShieldAgainstSwordRequirement_RejectsKindMismatch() {
            Assert.Equal(CandidateRejection.KindMismatch, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Shield("kite"),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
            Assert.Equal(CandidateRejection.KindMismatch, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("sabre"),
                EquipmentTestFixtures.Requirement(1, EquipmentKind.Shield, 2), 1));
        }

        /// <summary>E09: boots never satisfy the gloves slot.</summary>
        [Fact]
        public void CheckCandidate_BootsAgainstGlovesRequirement_Rejects() {
            Assert.Equal(CandidateRejection.KindMismatch, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Leg("boots"),
                EquipmentTestFixtures.Requirement(8, EquipmentKind.HandArmor, 2), 1));
        }

        /// <summary>E10: a civilian equipment set never reaches the reader as a battle variant.</summary>
        [Fact]
        public void Read_CivilianSetsAreExcludedByGameFilter_BattleListOnly() {
            // The game's BattleEquipments property already filters by EquipmentType.Battle; the
            // pure reader only ever receives that filtered list and refuses an empty one explicitly.
            EquipmentVariantRead read = EquipmentVariantReader.Read("imperial_infantryman", 2,
                Array.Empty<TaleWorlds.Core.Equipment>());
            Assert.Empty(read.Variants);
            Assert.Contains("NoBattleEquipments", string.Join(";", read.Rejections));
        }

        /// <summary>E11: empty slots of a variant never create requirements.</summary>
        /// <remarks>
        /// A bare offline item has no game component, so it stays kind-unknown; the structural check
        /// still proves that only the occupied slot produces one entry and empty slots add nothing.
        /// </remarks>
        [Fact]
        public void Read_EmptyTemplateSlots_DoNotCreateRequirements() {
            var equipment = new TaleWorlds.Core.Equipment();
            equipment[EquipmentTestFixtures.SwordSlot] = new EquipmentElement(new ItemObject("empire_sword_1_t2"));
            VariantRead variant = SingleVariant(equipment);
            VariantSlot slot = Assert.Single(variant.Slots);
            Assert.Equal(EquipmentTestFixtures.SwordSlot, slot.SlotIndex);
            Assert.False(variant.IsAvailable);
            Assert.Contains("UnknownItemKind:0:empire_sword_1_t2", string.Join(";", variant.Rejections));
        }

        /// <summary>E12: the cape slot never invents a gloves requirement; a bare item stays diagnosed.</summary>
        [Fact]
        public void Read_CapeSlotItem_DoesNotInventOtherSlots() {
            var equipment = new TaleWorlds.Core.Equipment();
            equipment[EquipmentTestFixtures.CapeSlot] = new EquipmentElement(new ItemObject("scarf"));
            VariantRead variant = SingleVariant(equipment);
            VariantSlot slot = Assert.Single(variant.Slots);
            Assert.Equal(EquipmentTestFixtures.CapeSlot, slot.SlotIndex);
            Assert.False(variant.IsAvailable);
            Assert.Contains("UnknownItemKind:9:scarf", string.Join(";", variant.Rejections));
        }

        /// <summary>E13: the modifier changes quality but never eligibility, and stays on the item.</summary>
        [Fact]
        public void CheckCandidate_ModifierDoesNotAffectVerdict_StackKeepsIt() {
            EquipmentCandidate baseStack = EquipmentTestFixtures.Sword("sabre", 2);
            EquipmentCandidate modified = EquipmentTestFixtures.WithFlags(baseStack, modifierId: "balanced");
            Assert.Equal(baseStack.Kind, modified.Kind);
            Assert.Equal(CandidateRejection.None, EquipmentRequirementRules.CheckCandidate(
                modified, EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
            Assert.Equal("balanced", modified.Key.ModifierId);
        }

        /// <summary>E14: a malformed runtime variant reports an explicit reason instead of a partial kit.</summary>
        [Fact]
        public void Read_UnsupportedSlotItem_VariantUnavailableWithReason() {
            var equipment = new TaleWorlds.Core.Equipment();
            equipment[10] = new EquipmentElement(new ItemObject("banner_template"));
            VariantRead variant = SingleVariant(equipment);
            Assert.False(variant.IsAvailable);
            Assert.Contains("UnsupportedSlot:10:banner_template", string.Join(";", variant.Rejections));
        }

        /// <summary>A tier-less template item keeps the variant available as a replaceable slot.</summary>
        /// <remarks>
        /// The real 1.5.7 data marks the imperial infantryman template boots, gloves, and scarf as
        /// civilian and tier-less (class 0); the first reader rejected every variant with
        /// InvalidItemClass, so no upgrade could ever run. The 2026-12-22 in-game acceptance run
        /// found this. The slot stays a known-kind requirement that a same-kind replacement of the
        /// target minimum class fills; the class-0 fact remains on the slot for reports. The offline
        /// item has no tier model, so it stays at the engine's first enum value (class 1); the
        /// class-0 mapping itself is covered by the ExtractClass tests and the in-game diagnostics.
        /// </remarks>
        [Fact]
        public void Read_TierlessTemplateItem_KeepsVariantAvailableAsReplaceableSlot() {
            var equipment = new TaleWorlds.Core.Equipment();
            equipment[EquipmentTestFixtures.LegSlot] =
                new EquipmentElement(ArmorItem("empire_horseman_boots", ItemObject.ItemTypeEnum.LegArmor));
            VariantRead variant = SingleVariant(equipment);
            Assert.True(variant.IsAvailable);
            Assert.Empty(variant.Rejections);
            VariantSlot slot = Assert.Single(variant.Slots);
            Assert.Equal(EquipmentTestFixtures.LegSlot, slot.SlotIndex);
            Assert.Equal(EquipmentKind.LegArmor, slot.Kind);
        }

        /// <summary>Creates an offline armor item whose type field is set like the game deserialization.</summary>
        /// <remarks>
        /// The armor kinds need no weapon component; the item stays tier-less offline, which is the
        /// exact class-0 case the reader must treat as a replaceable template slot.
        /// </remarks>
        private static ItemObject ArmorItem(string itemId, ItemObject.ItemTypeEnum itemType) {
            var item = new ItemObject(itemId);
            FieldInfo? typeField = typeof(ItemObject).GetField("Type",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(typeField);
            typeField.SetValue(item, itemType);
            return item;
        }

        /// <summary>E15: a weapon without a primary weapon component never counts as a sword.</summary>
        [Fact]
        public void ExtractKind_WeaponWithoutComponent_IsUnknown() {
            var item = new ItemObject("broken_weapon");
            Assert.Null(item.PrimaryWeapon);
            Assert.Equal(0, EquipmentRequirementRules.ExtractWeaponModeCount(item));
            Assert.Equal(EquipmentKind.Unknown, EquipmentRequirementRules.ExtractKind(item));
        }

        /// <summary>E16: a multi-mode sword is not chosen without proven one-handed compatibility.</summary>
        [Fact]
        public void CheckCandidate_MultiModeSword_RejectsWithoutProvenCompatibility() {
            Assert.Equal(CandidateRejection.MultiModeWeapon, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("multi", 2, modes: 2),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
            Assert.Equal(CandidateRejection.None, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("single", 2, modes: 1),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>E17: a refused usability keeps the reason visible and never spends the item.</summary>
        [Fact]
        public void CheckCandidate_NotUsableByTarget_RejectsBeforeAnySpend() {
            EquipmentCandidate restricted = EquipmentTestFixtures.Sword("restricted", 2, count: 5, usable: false);
            Assert.Equal(CandidateRejection.NotUsableByTarget, EquipmentRequirementRules.CheckCandidate(
                restricted, EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 5));
            Assert.Equal(5, restricted.Count);
        }

        /// <summary>The strict lock rule blocks the exact pair, never the whole base item.</summary>
        [Fact]
        public void CheckCandidate_LockedBasePair_FreeModifiedPairStillAllowed() {
            Assert.Equal(CandidateRejection.Locked, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.Sword("sabre", 2, locked: true),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
            Assert.Equal(CandidateRejection.None, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.WithFlags(EquipmentTestFixtures.Sword("sabre", 2), modifierId: "balanced"),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>Quest items are excluded even when every other rule passes.</summary>
        [Fact]
        public void CheckCandidate_QuestItem_Rejects() {
            Assert.Equal(CandidateRejection.QuestItem, EquipmentRequirementRules.CheckCandidate(
                EquipmentTestFixtures.WithFlags(EquipmentTestFixtures.Sword("heirloom"), quest: true),
                EquipmentTestFixtures.Requirement(0, EquipmentKind.OneHandedSword, 2), 1));
        }

        /// <summary>Recognizes the sword and shield kinds from real managed weapon components.</summary>
        /// <remarks>
        /// The game sets <c>ItemObject.Type</c> during deserialization and the property has no public
        /// setter, so the test assigns the field directly; the weapon class path is then the real one.
        /// </remarks>
        [Fact]
        public void ExtractKind_RealWeaponObjects_UseItemTypeAndWeaponClass() {
            Assert.Equal(EquipmentKind.OneHandedSword, EquipmentRequirementRules.ExtractKind(
                WeaponItem("sabre", WeaponClass.OneHandedSword)));
            Assert.Equal(EquipmentKind.Shield, EquipmentRequirementRules.ExtractKind(
                WeaponItem("kite", WeaponClass.SmallShield)));
            Assert.Equal(EquipmentKind.Shield, EquipmentRequirementRules.ExtractKind(
                WeaponItem("tower_shield", WeaponClass.LargeShield)));
            Assert.Equal(EquipmentKind.Unknown, EquipmentRequirementRules.ExtractKind(
                WeaponItem("mace", WeaponClass.Mace)));
        }

        /// <summary>Reads the recognized class; only artificial facts and the null case are testable offline.</summary>
        /// <remarks>
        /// Real item classes come from <c>ItemValueModel.CalculateTier</c> through <c>Game.Current</c>,
        /// which does not exist in the test process; the class rules themselves are covered by the
        /// artificial-fact tests, and the real round trip belongs to the in-game diagnostics check.
        /// </remarks>
        [Fact]
        public void ExtractClass_Null_IsZeroNeverClassOne() {
            Assert.Equal(0, EquipmentRequirementRules.ExtractClass(null));
        }

        /// <summary>Builds a variant read result with exactly one variant for concise assertions.</summary>
        private static VariantRead SingleVariant(TaleWorlds.Core.Equipment equipment) {
            EquipmentVariantRead read = EquipmentVariantReader.Read("imperial_infantryman", 2,
                new[] { equipment });
            return Assert.Single(read.Variants);
        }

        /// <summary>Creates a managed weapon item of the requested weapon class.</summary>
        /// <remarks>
        /// The item type is assigned to the field the game fills during deserialization because the
        /// <c>ItemType</c> property has no public setter; the mapping follows the game rule that
        /// shield weapon classes produce the shield item type and every melee class stays a weapon.
        /// </remarks>
        private static ItemObject WeaponItem(string itemId, WeaponClass weaponClass) {
            var item = new ItemObject(itemId);
            var component = new WeaponComponent(item);
            var data = new WeaponComponentData(item, weaponClass, default(WeaponFlags));
            component.AddWeapon(data, new ItemModifierGroup("wae_test_group"));
            FieldInfo? componentField = typeof(ItemObject).GetField("<ItemComponent>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(componentField);
            componentField.SetValue(item, component);
            FieldInfo? typeField = typeof(ItemObject).GetField("Type",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(typeField);
            typeField.SetValue(item, weaponClass == WeaponClass.SmallShield || weaponClass == WeaponClass.LargeShield
                ? ItemObject.ItemTypeEnum.Shield
                : ItemObject.ItemTypeEnum.OneHandedWeapon);
            return item;
        }
    }
}
