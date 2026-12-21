using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using WarAndEconomy.Items;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The read result of the main party inventory for one target troop.</summary>
    internal sealed class IndividualInventoryRead {
        /// <summary>Creates one inventory read result.</summary>
        /// <param name="candidates">The extracted candidate facts in roster order.</param>
        /// <param name="elements">The live elements by exact stack key.</param>
        /// <param name="locksAvailable">Whether the inventory lock data source was reachable.</param>
        /// <param name="rejections">The structured read problems, empty on a clean read.</param>
        internal IndividualInventoryRead(IReadOnlyList<EquipmentCandidate> candidates,
            IReadOnlyDictionary<ItemStackKey, EquipmentElement> elements, bool locksAvailable,
            IReadOnlyList<string> rejections) {
            Candidates = candidates;
            Elements = elements;
            LocksAvailable = locksAvailable;
            Rejections = rejections;
        }

        /// <summary>The extracted candidate facts in roster order.</summary>
        internal IReadOnlyList<EquipmentCandidate> Candidates { get; }

        /// <summary>The live elements by exact stack key.</summary>
        internal IReadOnlyDictionary<ItemStackKey, EquipmentElement> Elements { get; }

        /// <summary>Whether the inventory lock data source was reachable.</summary>
        internal bool LocksAvailable { get; }

        /// <summary>The structured read problems, empty on a clean read.</summary>
        internal IReadOnlyList<string> Rejections { get; }
    }

    /// <summary>Reads the main party inventory into candidate facts for one target troop.</summary>
    /// <remarks>
    /// The reader extracts the game predicates once (slot fit, class, kind, usability, locks) so
    /// the pure allocation never touches the campaign. Quest items and locked stacks are reported
    /// as facts, never silently removed.
    /// </remarks>
    internal static class IndividualInventoryReader {
        /// <summary>Reads the main party inventory against one target troop.</summary>
        /// <param name="targetTroop">The target troop whose usability predicate is evaluated.</param>
        /// <returns>The read result with candidates, elements, lock availability, and problems.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the target troop is missing.</exception>
        internal static IndividualInventoryRead Read(CharacterObject targetTroop) {
            if (targetTroop == null) {
                throw new ArgumentNullException(nameof(targetTroop));
            }
            var rejections = new List<string>();
            var candidates = new List<EquipmentCandidate>();
            var elements = new Dictionary<ItemStackKey, EquipmentElement>();
            MobileParty? party = MobileParty.MainParty;
            if (party == null) {
                rejections.Add("NoMainParty");
                return new IndividualInventoryRead(candidates, elements, false, rejections);
            }
            Campaign? campaign = Campaign.Current;
            IViewDataTracker? tracker = campaign != null
                ? campaign.GetCampaignBehavior<IViewDataTracker>()
                : null;
            IEnumerable<string>? lockIds = tracker != null ? tracker.GetInventoryLocks() : null;
            bool locksAvailable = lockIds != null;
            var locks = new HashSet<string>(StringComparer.Ordinal);
            if (lockIds != null) {
                foreach (string lockId in lockIds) {
                    locks.Add(lockId);
                }
            }
            foreach (ItemRosterElement entry in party.ItemRoster) {
                EquipmentElement element = entry.EquipmentElement;
                ItemObject? item = element.Item;
                if (item == null || entry.Amount <= 0) {
                    continue;
                }
                ItemModifier? modifier = element.ItemModifier;
                string modifierId = modifier != null && !string.IsNullOrEmpty(modifier.StringId)
                    && !string.Equals(modifier.StringId, "none", StringComparison.Ordinal)
                    ? modifier.StringId
                    : "";
                ItemStackKey key = ItemStackKey.Create(item.StringId, modifierId);
                if (elements.ContainsKey(key)) {
                    rejections.Add("DuplicateInventoryStack:" + key.ToLockString());
                    continue;
                }
                bool usable = Helpers.CharacterHelper.CanUseItem(targetTroop, element, out TextObject reason);
                candidates.Add(new EquipmentCandidate(key, entry.Amount,
                    locks.Contains(item.StringId + modifierId), element.IsQuestItem,
                    EquipmentRequirementRules.ExtractKind(item),
                    EquipmentRequirementRules.ExtractClass(item),
                    item.Value, usable,
                    EquipmentRequirementRules.ExtractWeaponModeCount(item),
                    EquipmentRequirementRules.ExtractSlotFit(item)));
                elements.Add(key, element);
                if (!usable) {
                    rejections.Add("NotUsableByTarget:" + key.ToLockString() + ":"
                        + (reason != null ? reason.ToString() : "no reason"));
                }
            }
            return new IndividualInventoryRead(candidates, elements, locksAvailable, rejections);
        }

        /// <summary>Formats one inventory read result as read-only console diagnostics.</summary>
        /// <param name="read">The read result to describe.</param>
        /// <returns>A multi-line report with lock availability and every stack fact.</returns>
        internal static string Describe(IndividualInventoryRead read) {
            if (read == null) {
                throw new ArgumentNullException(nameof(read));
            }
            var text = new StringBuilder($"locksAvailable={read.LocksAvailable}; stacks={read.Candidates.Count}\n");
            foreach (string rejection in read.Rejections) {
                text.AppendLine("NOTE: " + rejection);
            }
            foreach (EquipmentCandidate candidate in read.Candidates) {
                text.AppendLine($"  {candidate.Key.ToLockString()} count={candidate.Count} kind={candidate.Kind}"
                    + $" class={candidate.ItemClass} value={candidate.BaseValue} locked={candidate.IsLocked}"
                    + $" quest={candidate.IsQuest} usable={candidate.UsableByTarget} modes={candidate.WeaponModeCount}");
            }
            return text.ToString();
        }
    }
}
