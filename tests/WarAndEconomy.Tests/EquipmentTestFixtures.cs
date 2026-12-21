using System;
using TaleWorlds.Core;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;

namespace WarAndEconomy.Tests {
    /// <summary>Builds artificial candidate facts and slot requirements for pure allocation tests.</summary>
    /// <remarks>
    /// These helpers never call the campaign or the native engine; the tests exercise the real MOD
    /// code through extracted data, exactly as the game adapter would supply it.
    /// </remarks>
    internal static class EquipmentTestFixtures {
        /// <summary>The slot layout used by the supported first-chain variant profile.</summary>
        internal const int SwordSlot = 0;
        internal const int ShieldSlot = 1;
        internal const int HeadSlot = 5;
        internal const int BodySlot = 6;
        internal const int LegSlot = 7;
        internal const int GlovesSlot = 8;
        internal const int CapeSlot = 9;

        /// <summary>Creates a sword candidate with the given class and overrides.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <param name="itemClass">The recognized class 1..6, or 0 for an invalid class.</param>
        /// <param name="value">The base item value.</param>
        /// <param name="locked">Whether the exact pair is locked.</param>
        /// <param name="count">The physical amount held.</param>
        /// <param name="modes">The number of weapon modes.</param>
        /// <param name="usable">The game usability verdict for the target troop.</param>
        /// <returns>The extracted candidate facts.</returns>
        internal static EquipmentCandidate Sword(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, int modes = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.OneHandedSword, itemClass, value, locked, count, modes, usable, SwordSlot);
        }

        /// <summary>Creates a shield candidate with the given class and overrides.</summary>
        internal static EquipmentCandidate Shield(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.Shield, itemClass, value, locked, count, 1, usable, ShieldSlot);
        }

        /// <summary>Creates a head armor candidate with the given class and overrides.</summary>
        internal static EquipmentCandidate Head(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.HeadArmor, itemClass, value, locked, count, 0, usable, HeadSlot);
        }

        /// <summary>Creates a body armor candidate with the given class and overrides.</summary>
        internal static EquipmentCandidate Body(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.BodyArmor, itemClass, value, locked, count, 0, usable, BodySlot);
        }

        /// <summary>Creates a leg armor candidate with the given class and overrides.</summary>
        internal static EquipmentCandidate Leg(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.LegArmor, itemClass, value, locked, count, 0, usable, LegSlot);
        }

        /// <summary>Creates a glove candidate with the given class and overrides.</summary>
        internal static EquipmentCandidate Gloves(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.HandArmor, itemClass, value, locked, count, 0, usable, GlovesSlot);
        }

        /// <summary>Creates a cape candidate with the given class and overrides.</summary>
        internal static EquipmentCandidate Cape(string itemId, int itemClass = 2, int value = 100,
            bool locked = false, int count = 1, bool usable = true) {
            return Candidate(itemId, EquipmentKind.Cape, itemClass, value, locked, count, 0, usable, CapeSlot);
        }

        /// <summary>Creates one candidate with explicit kind and slot facts.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <param name="kind">The recognized kind.</param>
        /// <param name="itemClass">The recognized class or 0 for invalid.</param>
        /// <param name="value">The base value.</param>
        /// <param name="locked">Whether the pair is locked.</param>
        /// <param name="count">The physical amount.</param>
        /// <param name="modes">The weapon mode count.</param>
        /// <param name="usable">The target usability verdict.</param>
        /// <param name="fitSlot">The equipment index the game slot-fit predicate accepts; -1 for none.</param>
        internal static EquipmentCandidate Candidate(string itemId, EquipmentKind kind, int itemClass, int value,
            bool locked, int count, int modes, bool usable, int fitSlot) {
            int slotCount = (int)EquipmentIndex.NumEquipmentSetSlots;
            bool[] fit = new bool[slotCount];
            if (kind == EquipmentKind.Unknown || fitSlot < 0) {
                return new EquipmentCandidate(ItemStackKey.Create(itemId, null), count, locked, false,
                    kind, itemClass, value, usable, modes, fit);
            }
            if (fitSlot >= slotCount) {
                throw new ArgumentOutOfRangeException(nameof(fitSlot));
            }
            fit[fitSlot] = true;
            return new EquipmentCandidate(ItemStackKey.Create(itemId, null), count, locked, false,
                kind, itemClass, value, usable, modes, fit);
        }

        /// <summary>Creates one candidate with quest-item and modifier overrides.</summary>
        /// <param name="candidate">The base candidate to copy.</param>
        /// <param name="quest">Whether the stack is a quest item.</param>
        /// <param name="modifierId">The modifier ID; null keeps the unmodified key.</param>
        /// <returns>The adjusted candidate facts.</returns>
        internal static EquipmentCandidate WithFlags(EquipmentCandidate candidate, bool quest = false,
            string? modifierId = null) {
            ItemStackKey key = modifierId != null
                ? ItemStackKey.Create(candidate.Key.ItemId, modifierId)
                : candidate.Key;
            return new EquipmentCandidate(key, candidate.Count, candidate.IsLocked, quest,
                candidate.Kind, candidate.ItemClass, candidate.BaseValue, candidate.UsableByTarget,
                candidate.WeaponModeCount, candidate.SlotFit);
        }

        /// <summary>Creates a slot requirement for the standard six-piece variant.</summary>
        /// <param name="slotIndex">The equipment index.</param>
        /// <param name="kind">The required kind.</param>
        /// <param name="minClass">The minimum item class, normally 2.</param>
        /// <param name="templateItemId">The template item ID for explanation.</param>
        internal static SlotRequirement Requirement(int slotIndex, EquipmentKind kind, int minClass = 2,
            string templateItemId = "template") {
            return new SlotRequirement(slotIndex, kind, minClass, templateItemId);
        }

        /// <summary>Builds the game slot-fit array the real <c>IsItemFitsToSlot</c> would return.</summary>
        /// <param name="kind">The item kind whose compatible slot must be marked.</param>
        /// <returns>A per-slot boolean array; weapons fit any of the four weapon slots.</returns>
        internal static bool[] StandardSlotFit(EquipmentKind kind) {
            int slotCount = (int)EquipmentIndex.NumEquipmentSetSlots;
            bool[] fit = new bool[slotCount];
            switch (kind) {
                case EquipmentKind.OneHandedSword:
                case EquipmentKind.Shield:
                    fit[0] = fit[1] = fit[2] = fit[3] = true;
                    break;
                case EquipmentKind.HeadArmor:
                    fit[5] = true;
                    break;
                case EquipmentKind.BodyArmor:
                    fit[6] = true;
                    break;
                case EquipmentKind.LegArmor:
                    fit[7] = true;
                    break;
                case EquipmentKind.HandArmor:
                    fit[8] = true;
                    break;
                case EquipmentKind.Cape:
                    fit[9] = true;
                    break;
                default:
                    break;
            }
            return fit;
        }

        /// <summary>Rebuilds a candidate with the standard slot-fit array for its kind.</summary>
        /// <param name="candidate">The candidate to adjust.</param>
        /// <returns>The candidate with the game-compatible slot-fit data.</returns>
        internal static EquipmentCandidate WithStandardFit(EquipmentCandidate candidate) {
            return candidate with { SlotFit = StandardSlotFit(candidate.Kind) };
        }

        /// <summary>Creates the standard six-requirement variant of the supported branch.</summary>
        /// <param name="minClass">The minimum item class for every slot.</param>
        /// <param name="withGloves">Whether the variant includes the gloves slot.</param>
        /// <param name="withCape">Whether the variant includes the cape slot instead of gloves.</param>
        /// <returns>The variant selection ready for a request.</returns>
        internal static VariantSelection StandardVariant(int minClass = 2, bool withGloves = true, bool withCape = false) {
            var requirements = new System.Collections.Generic.List<SlotRequirement>
            {
                Requirement(SwordSlot, EquipmentKind.OneHandedSword, minClass, "empire_sword_1_t2"),
                Requirement(ShieldSlot, EquipmentKind.Shield, minClass, "battered_kite_shield"),
                Requirement(HeadSlot, EquipmentKind.HeadArmor, minClass, "arming_coif"),
                Requirement(BodySlot, EquipmentKind.BodyArmor, minClass, "empire_warrior_padded_armor_a"),
                Requirement(LegSlot, EquipmentKind.LegArmor, minClass, "empire_horseman_boots"),
            };
            if (withGloves) {
                requirements.Add(Requirement(GlovesSlot, EquipmentKind.HandArmor, minClass, "buttoned_leather_bracers"));
            }
            if (withCape) {
                requirements.Add(Requirement(CapeSlot, EquipmentKind.Cape, minClass, "scarf"));
            }
            return new VariantSelection("imperial_infantryman#0", minClass, requirements);
        }
        /// <summary>Creates one soldier record input.</summary>
        /// <param name="soldierId">The persistent record ID.</param>
        /// <param name="slots">The worn personal slots.</param>
        internal static SoldierAllocationInput Soldier(int soldierId, params PersonalSlot[] slots) {
            return new SoldierAllocationInput(soldierId, slots);
        }

        /// <summary>Creates one worn personal slot from a candidate key.</summary>
        /// <param name="slotIndex">The equipment index the item occupies.</param>
        /// <param name="candidate">The candidate whose exact key is worn.</param>
        internal static PersonalSlot Worn(int slotIndex, EquipmentCandidate candidate) {
            return new PersonalSlot(slotIndex, candidate with { Count = 1 });
        }
    }
}
