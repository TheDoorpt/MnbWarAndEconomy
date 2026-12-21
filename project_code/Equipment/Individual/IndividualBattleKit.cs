using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>One saved personal slot issued to a battle agent.</summary>
    /// <param name="SlotIndex">The zero-based equipment slot index.</param>
    /// <param name="ItemId">The stable item string ID of the saved slot.</param>
    /// <param name="ModifierId">The normalized modifier string ID; empty for no modifier.</param>
    /// <param name="Element">The live element captured from the saved slot.</param>
    internal sealed record IndividualKitSlot(int SlotIndex, string ItemId, string ModifierId, EquipmentElement Element);

    /// <summary>Builds and verifies personal battle kits from saved registry slots.</summary>
    /// <remarks>
    /// Plan §12.3: the agent equipment comes from the saved slots, never from a cloned template
    /// with one sword swapped; every non-supported slot must stay empty, and the actual spawn
    /// equipment is verified across all issued slots. Troop templates are never mutated.
    /// </remarks>
    internal static class IndividualBattleKit {
        /// <summary>Checks the scene and agent flags that the supported foot-soldier kit rejects.</summary>
        /// <param name="agentNoWeapons">The agent build data requests a no-weapons mode.</param>
        /// <param name="agentCivilianEquipment">The agent build data requests civilian equipment.</param>
        /// <param name="hasBannerItem">The spawn carries a formation banner.</param>
        /// <param name="hasExplicitSpawnEquipment">The caller passes explicit mission equipment.</param>
        /// <param name="mounted">The decided equipment carries a horse.</param>
        /// <returns>An empty string when the scene is supported; otherwise the refusal reason.</returns>
        internal static string CheckSceneSupport(bool agentNoWeapons, bool agentCivilianEquipment,
            bool hasBannerItem, bool hasExplicitSpawnEquipment, bool mounted) {
            if (agentNoWeapons) {
                return "No-weapons scenes cannot carry personal kits.";
            }
            if (agentCivilianEquipment) {
                return "Civilian equipment scenes are outside the personal-kit support.";
            }
            if (hasBannerItem) {
                return "Banner bearers are outside the personal-kit support.";
            }
            if (hasExplicitSpawnEquipment) {
                return "Explicit mission equipment overrides are outside the personal-kit support.";
            }
            if (mounted) {
                return "Mounted soldiers are outside the foot-soldier personal-kit support.";
            }
            return "";
        }

        /// <summary>Checks the saved slots before they reach the equipment builder.</summary>
        /// <param name="slots">The saved personal slots of one record.</param>
        /// <returns>An empty string when the slots are issuable; otherwise the refusal reason.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the slot list is missing.</exception>
        /// <remarks>
        /// Slots must be supported, unique, non-empty, and carry a live element whose item and
        /// control IDs match the saved key; anything else is diagnosed instead of silently
        /// dropped from the kit.
        /// </remarks>
        internal static string CheckSlots(IReadOnlyList<IndividualKitSlot> slots) {
            if (slots == null) {
                throw new ArgumentNullException(nameof(slots));
            }
            var seen = new HashSet<int>();
            foreach (IndividualKitSlot slot in slots) {
                if (!EquipmentRequirementRules.IsSupportedSlot(slot.SlotIndex)) {
                    return "Slot " + slot.SlotIndex + " is outside the supported kit slots.";
                }
                if (!seen.Add(slot.SlotIndex)) {
                    return "Slot " + slot.SlotIndex + " is issued twice.";
                }
                if (slot.Element.Item == null) {
                    return "Slot " + slot.SlotIndex + " has no live item element.";
                }
                if (!string.Equals(slot.Element.Item.StringId, slot.ItemId, StringComparison.Ordinal)) {
                    return "Slot " + slot.SlotIndex + " element does not match the saved item ID.";
                }
            }
            return "";
        }

        /// <summary>Builds the personal kit equipment from the saved slots only.</summary>
        /// <param name="slots">The validated saved personal slots.</param>
        /// <returns>A fresh equipment holding exactly the saved slots.</returns>
        /// <exception cref="ArgumentException">Thrown when the slots fail the slot check.</exception>
        internal static GameEquipment BuildKit(IReadOnlyList<IndividualKitSlot> slots) {
            string reason = CheckSlots(slots);
            if (reason.Length > 0) {
                throw new ArgumentException(reason, nameof(slots));
            }
            var equipment = new GameEquipment();
            foreach (IndividualKitSlot slot in slots) {
                equipment[slot.SlotIndex] = slot.Element;
            }
            return equipment;
        }

        /// <summary>Verifies the actual agent spawn equipment against every issued slot.</summary>
        /// <param name="actual">The agent spawn equipment returned by the engine.</param>
        /// <param name="slots">The saved personal slots that were issued.</param>
        /// <returns>True only when all issued slots match exactly and every other slot is empty.</returns>
        internal static bool VerifyAgentEquipment(GameEquipment? actual, IReadOnlyList<IndividualKitSlot> slots) {
            if (actual == null || slots == null) {
                return false;
            }
            int slotCount = (int)EquipmentIndex.NumEquipmentSetSlots;
            for (int index = 0; index < slotCount; index++) {
                IndividualKitSlot? issued = Find(slots, index);
                if (issued != null) {
                    if (!actual[index].IsEqualTo(issued.Element)) {
                        return false;
                    }
                }
                else if (actual[index].Item != null) {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Finds the issued slot of one equipment index, or null when the slot stays empty.</summary>
        private static IndividualKitSlot? Find(IReadOnlyList<IndividualKitSlot> slots, int slotIndex) {
            foreach (IndividualKitSlot slot in slots) {
                if (slot.SlotIndex == slotIndex) {
                    return slot;
                }
            }
            return null;
        }
    }
}