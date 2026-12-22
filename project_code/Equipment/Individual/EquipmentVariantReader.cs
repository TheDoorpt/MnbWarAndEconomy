using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>One non-empty template slot of a battle variant with its extracted facts.</summary>
    /// <param name="SlotIndex">The zero-based equipment index of the slot.</param>
    /// <param name="TemplateItemId">The stable string ID of the template item.</param>
    /// <param name="Kind">The recognized item kind; unknown kinds make the variant unavailable.</param>
    /// <param name="TemplateClass">The recognized template item class 1..6, or 0 when the template
    /// item has no tier; a class-0 template makes the slot a replaceable requirement, never a
    /// rejection.</param>
    /// <param name="TemplateValue">The base value of the template item, for explanation only.</param>
    /// <param name="WeaponModeCount">The number of weapon modes of the template item.</param>
    internal readonly record struct VariantSlot(int SlotIndex, string TemplateItemId, EquipmentKind Kind,
        int TemplateClass, int TemplateValue, int WeaponModeCount);

    /// <summary>One read battle variant with its slot requirements and availability diagnostics.</summary>
    /// <remarks>
    /// A variant is available only when every non-empty slot is supported and every extracted fact is
    /// valid; a template below the minimum class, or without any tier, is still available because a
    /// same-kind replacement may fill the slot, while malformed data (an unknown kind, an unsupported
    /// slot, an empty variant) makes the whole variant unavailable.
    /// </remarks>
    internal sealed class VariantRead {
        /// <summary>Creates one variant read result.</summary>
        /// <param name="index">The zero-based position of the variant in the battle equipment list.</param>
        /// <param name="signature">The stable signature used to detect changes between selection and confirmation.</param>
        /// <param name="isAvailable">Whether the variant passed all structural checks.</param>
        /// <param name="slots">The non-empty template slots in slot-index order.</param>
        /// <param name="rejections">The structural problems found in this variant.</param>
        internal VariantRead(int index, string signature, bool isAvailable,
            IReadOnlyList<VariantSlot> slots, IReadOnlyList<string> rejections) {
            Index = index;
            Signature = signature;
            IsAvailable = isAvailable;
            Slots = slots;
            Rejections = rejections;
        }

        /// <summary>The zero-based position of the variant in the battle equipment list.</summary>
        internal int Index { get; }

        /// <summary>The stable signature: target ID, variant ordinal, and ordered slot/template pairs.</summary>
        internal string Signature { get; }

        /// <summary>Whether the variant can be selected for an upgrade operation.</summary>
        internal bool IsAvailable { get; }

        /// <summary>The non-empty template slots in slot-index order.</summary>
        internal IReadOnlyList<VariantSlot> Slots { get; }

        /// <summary>The structural problems that made this variant unavailable, empty when available.</summary>
        internal IReadOnlyList<string> Rejections { get; }
    }

    /// <summary>The full read result for one target troop: tier, minimum class, and every battle variant.</summary>
    internal sealed class EquipmentVariantRead {
        /// <summary>Creates one target troop read result.</summary>
        /// <param name="targetTroopId">The stable string ID of the target troop.</param>
        /// <param name="targetTier">The game tier read from the troop.</param>
        /// <param name="minClass">The minimum item class derived from the tier, or 0 when the read is refused.</param>
        /// <param name="variants">The read variants in battle equipment order; empty when the read is refused.</param>
        /// <param name="rejections">The read-level problems, such as an invalid tier or a missing equipment list.</param>
        internal EquipmentVariantRead(string targetTroopId, int targetTier, int minClass,
            IReadOnlyList<VariantRead> variants, IReadOnlyList<string> rejections) {
            TargetTroopId = targetTroopId;
            TargetTier = targetTier;
            MinClass = minClass;
            Variants = variants;
            Rejections = rejections;
        }

        /// <summary>The stable string ID of the target troop.</summary>
        internal string TargetTroopId { get; }

        /// <summary>The game tier read from the troop.</summary>
        internal int TargetTier { get; }

        /// <summary>The minimum item class for selection, clamped to the recognized item class range.</summary>
        internal int MinClass { get; }

        /// <summary>The read variants in battle equipment order.</summary>
        internal IReadOnlyList<VariantRead> Variants { get; }

        /// <summary>The read-level problems that refused the whole read.</summary>
        internal IReadOnlyList<string> Rejections { get; }
    }

    /// <summary>Reads the battle variants of one target troop into requirements without changing any game data.</summary>
    /// <remarks>
    /// The pure core consumes an already filtered battle equipment list so tests can pass synthetic
    /// equipment; the game adapter only supplies <c>CharacterObject.BattleEquipments</c> and the tier.
    /// Civilian sets are excluded by the game's own <c>IsBattle</c> filter and never reach this code.
    /// </remarks>
    internal static class EquipmentVariantReader {
        /// <summary>Reads all battle variants of one target troop from an extracted equipment list.</summary>
        /// <param name="targetTroopId">The stable string ID of the target troop.</param>
        /// <param name="targetTier">The game tier of the target troop.</param>
        /// <param name="battleEquipments">The battle equipment list in its original order.</param>
        /// <returns>The read result with per-variant requirements and diagnostics.</returns>
        /// <exception cref="ArgumentException">Thrown when the target ID is missing.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the equipment list is null.</exception>
        internal static EquipmentVariantRead Read(string targetTroopId, int targetTier,
            IReadOnlyList<GameEquipment> battleEquipments) {
            if (string.IsNullOrWhiteSpace(targetTroopId)) {
                throw new ArgumentException("The target troop ID must not be empty.", nameof(targetTroopId));
            }
            if (battleEquipments == null) {
                throw new ArgumentNullException(nameof(battleEquipments));
            }
            var rejections = new List<string>();
            int minClass = 0;
            if (targetTier < 1) {
                rejections.Add("TargetTierBelowOne: only troops of tier at least one are upgrade targets.");
            }
            else {
                minClass = EquipmentRequirementRules.MinimumClassForTargetTier(targetTier);
            }
            var variants = new List<VariantRead>();
            if (rejections.Count == 0) {
                if (battleEquipments.Count == 0) {
                    rejections.Add("NoBattleEquipments: the target troop has no battle equipment loaded.");
                }
                else {
                    for (int index = 0; index < battleEquipments.Count; index++) {
                        GameEquipment? equipment = battleEquipments[index];
                        if (equipment == null) {
                            rejections.Add("NullVariant:" + index);
                            continue;
                        }
                        variants.Add(ReadVariant(targetTroopId, index, equipment));
                    }
                }
            }
            return new EquipmentVariantRead(targetTroopId, targetTier, minClass, variants, rejections);
        }

        /// <summary>Reads the battle variants directly from a live troop object.</summary>
        /// <param name="target">The target troop whose battle equipment list is read once.</param>
        /// <returns>The read result for diagnostics and previews.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the troop is null.</exception>
        /// <remarks>This adapter runs only inside the game; unit tests use the pure core instead.</remarks>
        internal static EquipmentVariantRead ReadFromGame(CharacterObject target) {
            if (target == null) {
                throw new ArgumentNullException(nameof(target));
            }
            string targetId = target.StringId;
            int tier = target.Tier;
            return Read(targetId, tier, new List<GameEquipment>(target.BattleEquipments));
        }

        /// <summary>Reads one variant, collecting every structural problem instead of stopping at the first.</summary>
        private static VariantRead ReadVariant(string targetTroopId, int index, GameEquipment equipment) {
            var slots = new List<VariantSlot>();
            var rejections = new List<string>();
            var signatureParts = new List<string>();
            int slotCount = (int)EquipmentIndex.NumEquipmentSetSlots;
            for (int slot = 0; slot < slotCount; slot++) {
                EquipmentElement element = equipment[slot];
                ItemObject? item = element.Item;
                if (item == null) {
                    continue;
                }
                if (!EquipmentRequirementRules.IsSupportedSlot(slot)) {
                    rejections.Add("UnsupportedSlot:" + slot + ":" + item.StringId);
                }
                EquipmentKind kind = EquipmentRequirementRules.ExtractKind(item);
                if (kind == EquipmentKind.Unknown) {
                    rejections.Add("UnknownItemKind:" + slot + ":" + item.StringId);
                }
                int itemClass = EquipmentRequirementRules.ExtractClass(item);
                // A template item without a valid tier (the game marks many troop template pieces
                // civilian and tier-less; the 2026-12-22 in-game run rejected every infantryman
                // variant this way) never blocks the variant: the kind stays a known-slot
                // requirement that a same-kind replacement of the target minimum class fills,
                // exactly like a below-minimum template. Class 0 remains on the slot for reports.
                slots.Add(new VariantSlot(slot, item.StringId, kind, itemClass, item.Value,
                    EquipmentRequirementRules.ExtractWeaponModeCount(item)));
                signatureParts.Add(slot + ">" + item.StringId);
            }
            if (slots.Count == 0 && rejections.Count == 0) {
                rejections.Add("EmptyVariant");
            }
            string signature = targetTroopId + "#" + index + ":" + string.Join(",", signatureParts);
            return new VariantRead(index, signature, rejections.Count == 0, slots, rejections);
        }

        /// <summary>Formats one read result as read-only console diagnostics.</summary>
        /// <param name="read">The read result to describe.</param>
        /// <returns>A multi-line report with tier, minimum class, slots, and rejection reasons.</returns>
        internal static string Describe(EquipmentVariantRead read) {
            if (read == null) {
                throw new ArgumentNullException(nameof(read));
            }
            var text = new StringBuilder();
            text.AppendLine($"target={read.TargetTroopId} tier={read.TargetTier} minItemClass={read.MinClass}");
            foreach (string rejection in read.Rejections) {
                text.AppendLine("READ REJECTED: " + rejection);
            }
            foreach (VariantRead variant in read.Variants) {
                text.AppendLine($"variant {variant.Index} {(variant.IsAvailable ? "available" : "UNAVAILABLE")} {variant.Signature}");
                foreach (VariantSlot slot in variant.Slots) {
                    string note = slot.TemplateClass == 0
                        ? " (template has no tier; a same-kind replacement must fill the slot)"
                        : slot.TemplateClass < read.MinClass
                            ? " (template below minimum class; a same-kind replacement may fill the slot)"
                            : "";
                    text.AppendLine($"  slot {slot.SlotIndex}: {slot.TemplateItemId} kind={slot.Kind}"
                        + $" class={slot.TemplateClass} value={slot.TemplateValue} modes={slot.WeaponModeCount}{note}");
                }
                foreach (string rejection in variant.Rejections) {
                    text.AppendLine("  REJECTED: " + rejection);
                }
            }
            return text.ToString();
        }
    }
}
