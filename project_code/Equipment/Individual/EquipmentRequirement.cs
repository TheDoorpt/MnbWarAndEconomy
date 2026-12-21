using System;
using TaleWorlds.Core;
using TaleWorlds.Library;
using WarAndEconomy.Items;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Item kind recognized from game data for the first-chain equipment profile.</summary>
    /// <remarks>
    /// The kind combines <c>ItemObject.ItemType</c> with the primary weapon class. Only kinds listed
    /// here can fill a supported slot; anything else stays <see cref="Unknown"/> and is diagnosed
    /// instead of being silently mapped to another kind.
    /// </remarks>
    internal enum EquipmentKind {
        Unknown = 0,
        OneHandedSword,
        Shield,
        HeadArmor,
        BodyArmor,
        LegArmor,
        HandArmor,
        Cape
    }

    /// <summary>Structured reason why one candidate stack cannot fill one slot requirement.</summary>
    /// <remarks>
    /// The same codes are used by the pure allocation, the upgrade preview, diagnostics, and tests,
    /// so a refusal always names one concrete rule instead of a free-form message.
    /// </remarks>
    internal enum CandidateRejection {
        None = 0,

        /// <summary>No physical unit is left for this exact stack.</summary>
        NoStock,

        /// <summary>The exact item/modifier pair is locked by inventory lock data.</summary>
        Locked,

        /// <summary>The stack is a quest item and must never be dispensed automatically.</summary>
        QuestItem,

        /// <summary>The game slot-fit predicate rejects the item in the requirement slot.</summary>
        SlotMismatch,

        /// <summary>The item kind differs from the kind the slot requires.</summary>
        KindMismatch,

        /// <summary>The item class is outside the recognized 1..6 range; it is never treated as class 1.</summary>
        InvalidClass,

        /// <summary>The item class is below the requirement minimum for the target troop.</summary>
        ClassTooLow,

        /// <summary>A multi-mode weapon lacks proven compatibility with the supported one-handed profile.</summary>
        MultiModeWeapon,

        /// <summary>The game usability predicate refuses the item for the target troop.</summary>
        NotUsableByTarget
    }

    /// <summary>One equipment slot requirement of the selected battle variant.</summary>
    /// <param name="SlotIndex">The zero-based equipment index the item must fill.</param>
    /// <param name="Kind">The item kind the slot requires.</param>
    /// <param name="MinClass">The minimum recognized item class, derived from the target troop tier.</param>
    /// <param name="TemplateItemId">The template item ID from the variant, kept for explanation only.</param>
    internal readonly record struct SlotRequirement(int SlotIndex, EquipmentKind Kind, int MinClass, string TemplateItemId);

    /// <summary>Extracted facts about one physical stack used by the pure eligibility checks.</summary>
    /// <param name="Key">The exact item/modifier pair identifying the stack.</param>
    /// <param name="Count">The physical amount held by this stack; must be positive at input.</param>
    /// <param name="IsLocked">Whether inventory lock data forbids automatic dispensing of this exact pair.</param>
    /// <param name="IsQuest">Whether the stack is a quest item excluded from selection.</param>
    /// <param name="Kind">The recognized item kind; <see cref="EquipmentKind.Unknown"/> means unsupported data.</param>
    /// <param name="ItemClass">The recognized item class 1..6, or 0 when the class is invalid or unknown.</param>
    /// <param name="BaseValue">The base item value without modifiers, used only for candidate ordering.</param>
    /// <param name="UsableByTarget">The game usability verdict for the target troop, pre-extracted by the adapter.</param>
    /// <param name="WeaponModeCount">The number of weapon modes; more than one blocks the one-handed sword profile.</param>
    /// <param name="SlotFit">Per-slot game fit verdicts indexed by equipment index; filled by the adapter.</param>
    /// <remarks>
    /// The allocation code consumes these facts as data and never calls the campaign or the game
    /// predicates itself; tests supply artificial facts and call the real pure logic.
    /// </remarks>
    internal readonly record struct EquipmentCandidate(
        ItemStackKey Key,
        int Count,
        bool IsLocked,
        bool IsQuest,
        EquipmentKind Kind,
        int ItemClass,
        int BaseValue,
        bool UsableByTarget,
        int WeaponModeCount,
        bool[] SlotFit);

    /// <summary>Pure extraction and eligibility rules shared by the variant reader, allocation, and diagnostics.</summary>
    internal static class EquipmentRequirementRules {
        /// <summary>The maximum recognized item class; item classes above it do not exist.</summary>
        internal const int MaxItemClass = 6;

        /// <summary>Checks whether the slot index belongs to the supported first-chain profile.</summary>
        /// <param name="slotIndex">A zero-based equipment index.</param>
        /// <returns>True only for the weapon, shield, armor, glove, and cape slots of this profile.</returns>
        /// <remarks>
        /// Slots 2..4 and 10..11 are expected empty for the supported branch; a non-empty template slot
        /// there is diagnosed as unsupported instead of being silently ignored.
        /// </remarks>
        internal static bool IsSupportedSlot(int slotIndex) {
            return slotIndex == 0 || slotIndex == 1
                || slotIndex == 5 || slotIndex == 6 || slotIndex == 7 || slotIndex == 8 || slotIndex == 9;
        }

        /// <summary>Computes the minimum item class from the target troop tier, clamped to the item class range.</summary>
        /// <param name="targetTier">The game tier of the target troop.</param>
        /// <returns>The minimum item class 1..6 for a tier of at least one.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the tier is below one; a zero tier is not an upgrade target.</exception>
        /// <remarks>
        /// Troop tiers can exceed the maximum item class; the threshold then stays at class 6 and the
        /// wider scope check belongs to the caller, not to this rule.
        /// </remarks>
        internal static int MinimumClassForTargetTier(int targetTier) {
            if (targetTier < 1) {
                throw new ArgumentOutOfRangeException(nameof(targetTier), "An upgrade target tier must be at least one.");
            }
            return Math.Min(targetTier, MaxItemClass);
        }

        /// <summary>Recognizes the equipment kind of one item from its type and primary weapon class.</summary>
        /// <param name="item">The item to inspect, or null.</param>
        /// <returns>The recognized kind, or <see cref="EquipmentKind.Unknown"/> for unsupported or malformed data.</returns>
        /// <remarks>
        /// A weapon without a primary weapon component never counts as a sword or shield; the missing
        /// component is diagnosed by the caller through the unknown kind.
        /// </remarks>
        internal static EquipmentKind ExtractKind(ItemObject? item) {
            if (item == null) {
                return EquipmentKind.Unknown;
            }
            switch (item.ItemType) {
                case ItemObject.ItemTypeEnum.OneHandedWeapon:
                    WeaponComponentData? oneHanded = item.PrimaryWeapon;
                    if (oneHanded == null) {
                        return EquipmentKind.Unknown;
                    }
                    return oneHanded.WeaponClass == WeaponClass.OneHandedSword
                        ? EquipmentKind.OneHandedSword
                        : EquipmentKind.Unknown;
                case ItemObject.ItemTypeEnum.Shield:
                    WeaponComponentData? shield = item.PrimaryWeapon;
                    if (shield == null) {
                        return EquipmentKind.Unknown;
                    }
                    return shield.WeaponClass == WeaponClass.SmallShield || shield.WeaponClass == WeaponClass.LargeShield
                        ? EquipmentKind.Shield
                        : EquipmentKind.Unknown;
                case ItemObject.ItemTypeEnum.HeadArmor:
                    return EquipmentKind.HeadArmor;
                case ItemObject.ItemTypeEnum.BodyArmor:
                    return EquipmentKind.BodyArmor;
                case ItemObject.ItemTypeEnum.LegArmor:
                    return EquipmentKind.LegArmor;
                case ItemObject.ItemTypeEnum.HandArmor:
                    return EquipmentKind.HandArmor;
                case ItemObject.ItemTypeEnum.Cape:
                    return EquipmentKind.Cape;
                default:
                    return EquipmentKind.Unknown;
            }
        }

        /// <summary>Converts the game item tier enum into the recognized 1..6 class range.</summary>
        /// <param name="item">The item to inspect, or null.</param>
        /// <returns>The class 1..6, or 0 when the item or its tier value is invalid.</returns>
        /// <remarks>
        /// An invalid tier is reported as 0 and never normalized to class 1; callers diagnose it.
        /// </remarks>
        internal static int ExtractClass(ItemObject? item) {
            if (item == null) {
                return 0;
            }
            ItemObject.ItemTiers tier = item.Tier;
            if (tier < ItemObject.ItemTiers.Tier1 || tier > ItemObject.ItemTiers.Tier6) {
                return 0;
            }
            return (int)tier + 1;
        }

        /// <summary>Counts the weapon modes of one item for the multi-mode compatibility rule.</summary>
        /// <param name="item">The item to inspect, or null.</param>
        /// <returns>The number of weapon modes, falling back to the primary weapon when the list is absent.</returns>
        internal static int ExtractWeaponModeCount(ItemObject? item) {
            if (item == null) {
                return 0;
            }
            MBReadOnlyList<WeaponComponentData>? weapons = item.Weapons;
            if (weapons != null && weapons.Count > 0) {
                return weapons.Count;
            }
            return item.PrimaryWeapon != null ? 1 : 0;
        }

        /// <summary>Reads the game slot-fit verdict for every equipment index of one item.</summary>
        /// <param name="item">The item to inspect, or null for an all-false array.</param>
        /// <returns>An array indexed by equipment index with the <c>IsItemFitsToSlot</c> results.</returns>
        /// <remarks>This is the only place the game slot-fit predicate is called; the pure allocation reuses the results.</remarks>
        internal static bool[] ExtractSlotFit(ItemObject? item) {
            int slotCount = (int)EquipmentIndex.NumEquipmentSetSlots;
            bool[] fit = new bool[slotCount];
            if (item == null) {
                return fit;
            }
            for (int index = 0; index < slotCount; index++) {
                fit[index] = GameEquipment.IsItemFitsToSlot((EquipmentIndex)index, item);
            }
            return fit;
        }

        /// <summary>Checks one candidate stack against one slot requirement and returns the first failing rule.</summary>
        /// <param name="candidate">The extracted facts of the stack.</param>
        /// <param name="requirement">The slot requirement to satisfy.</param>
        /// <param name="availableCount">The physical units currently available for this stack; positive means in stock.</param>
        /// <returns><see cref="CandidateRejection.None"/> when the candidate may fill the slot, otherwise the structured reason.</returns>
        /// <remarks>
        /// Lock state and quantity are checked before class rules so a locked stack is never offered as a
        /// cheap alternative; the modifier never influences the verdict because only base facts are compared.
        /// </remarks>
        internal static CandidateRejection CheckCandidate(EquipmentCandidate candidate, SlotRequirement requirement, int availableCount) {
            if (availableCount <= 0) {
                return CandidateRejection.NoStock;
            }
            if (candidate.IsLocked) {
                return CandidateRejection.Locked;
            }
            if (candidate.IsQuest) {
                return CandidateRejection.QuestItem;
            }
            if (requirement.Kind == EquipmentKind.Unknown || candidate.Kind != requirement.Kind) {
                return CandidateRejection.KindMismatch;
            }
            if (candidate.SlotFit == null
                || requirement.SlotIndex < 0
                || requirement.SlotIndex >= candidate.SlotFit.Length
                || !candidate.SlotFit[requirement.SlotIndex]) {
                return CandidateRejection.SlotMismatch;
            }
            if (candidate.ItemClass < 1 || candidate.ItemClass > MaxItemClass) {
                return CandidateRejection.InvalidClass;
            }
            if (candidate.ItemClass < requirement.MinClass) {
                return CandidateRejection.ClassTooLow;
            }
            if (candidate.Kind == EquipmentKind.OneHandedSword && candidate.WeaponModeCount > 1) {
                return CandidateRejection.MultiModeWeapon;
            }
            if (!candidate.UsableByTarget) {
                return CandidateRejection.NotUsableByTarget;
            }
            return CandidateRejection.None;
        }
    }
}
