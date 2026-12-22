using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using WarAndEconomy.Items;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>Assembles first-upgrade previews from the live world and commits them through the orchestrator.</summary>
    /// <remarks>
    /// The service reads game data once per operation, reuses the pure variant reader,
    /// allocation, calculation, and commit code, and never duplicates the game price model
    /// (plan §11.2). Previews are read-only; commits re-verify everything before the first write.
    /// </remarks>
    internal static class TroopUpgradeService {
        /// <summary>Builds the preview of one first-upgrade operation from the current world.</summary>
        /// <param name="requestedCount">The number of soldiers to upgrade.</param>
        /// <param name="variantIndex">The zero-based index of the available battle variant to equip.</param>
        /// <param name="preview">The immutable preview, or null when the operation is refused.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>True when a preview was built.</returns>
        internal static bool TryPlan(int requestedCount, int variantIndex,
            out TroopUpgradePreview? preview, out string error) {
            preview = null;
            error = "";
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null || !behavior.IsProfileActive || behavior.IsRecoveryRequired || behavior.HasFault) {
                error = "The first-chain profile is not active, requires recovery, or has a battle fault.";
                return false;
            }
            MobileParty? party = MobileParty.MainParty;
            if (party == null) {
                error = "No active main party.";
                return false;
            }
            CharacterObject? source = FindTroop(FirstChainProfile.SourceTroopId);
            CharacterObject? target = FindTroop(FirstChainProfile.TargetTroopId);
            if (source == null || target == null) {
                error = "The test branch troops are not loaded.";
                return false;
            }
            int targetIndex = Array.FindIndex(source.UpgradeTargets ?? Array.Empty<CharacterObject>(),
                troop => troop != null && string.Equals(troop.StringId, FirstChainProfile.TargetTroopId,
                    StringComparison.Ordinal));
            if (targetIndex < 0) {
                error = "UnsupportedTarget:" + FirstChainProfile.TargetTroopId
                    + " is not an upgrade target of " + FirstChainProfile.SourceTroopId + ".";
                return false;
            }
            EquipmentVariantRead variants = EquipmentVariantReader.ReadFromGame(target);
            if (variants.Rejections.Count > 0) {
                error = "VariantReadRejected:" + string.Join("; ", variants.Rejections);
                return false;
            }
            List<VariantRead> available = variants.Variants.Where(variant => variant.IsAvailable).ToList();
            if (available.Count == 0) {
                error = "NoVariant: no battle variant of " + FirstChainProfile.TargetTroopId + " passed the checks.";
                return false;
            }
            if (variantIndex < 0 || variantIndex >= available.Count) {
                error = "VariantIndexOutOfRange:" + variantIndex + "; available variants: " + available.Count;
                return false;
            }
            VariantRead selected = available[variantIndex];
            var requirements = new List<SlotRequirement>();
            foreach (VariantSlot slot in selected.Slots) {
                requirements.Add(new SlotRequirement(slot.SlotIndex, slot.Kind, variants.MinClass, slot.TemplateItemId));
            }
            var variant = new VariantSelection(selected.Signature, variants.MinClass, requirements);

            // Select the healthy supported records in the stable order of plan §9.6.
            // The registry can hold phantom records when a soldier left the party (desertion,
            // dismissal, death outside a battle removes the roster stack without a per-record
            // event), so the upgradeable pool is capped by the live roster count (2026-12-22
            // in-game run: 22 healthy records while the party held only a few recruits).
            var soldiers = behavior.Records
                .Where(record => record.State == IndividualSoldierState.Healthy
                    && string.Equals(record.TroopId, FirstChainProfile.SourceTroopId, StringComparison.Ordinal))
                .OrderBy(record => record.SoldierId)
                .ToList();
            int sourceRosterIndex = party.MemberRoster.FindIndexOfTroop(source);
            int sourceRosterTotal = sourceRosterIndex >= 0 ? party.MemberRoster.GetElementNumber(sourceRosterIndex) : 0;
            int sourceRosterWounded = sourceRosterIndex >= 0 ? party.MemberRoster.GetElementWoundedNumber(sourceRosterIndex) : -1;
            int sourceRosterHealthy = sourceRosterWounded >= 0 ? sourceRosterTotal - sourceRosterWounded : 0;
            if (soldiers.Count > sourceRosterHealthy) {
                soldiers = soldiers.Take(sourceRosterHealthy).ToList();
            }
            if (requestedCount < 1 || requestedCount > soldiers.Count) {
                error = "CountOutOfRange:" + requestedCount + "; healthy tracked soldiers: " + soldiers.Count;
                return false;
            }
            if (sourceRosterWounded != 0) {
                error = "WoundedSourceTroops:" + sourceRosterWounded
                    + "; the prototype upgrades healthy soldiers only.";
                return false;
            }

            IndividualInventoryRead inventory = IndividualInventoryReader.Read(target);
            if (!inventory.LocksAvailable) {
                error = "LocksUnavailable: inventory lock data could not be read; selection is disabled.";
                return false;
            }

            // Convert the worn record slots into candidate facts for the keep checks.
            var inputs = new List<SoldierAllocationInput>();
            foreach (IndividualSoldierRecord record in soldiers.Take(requestedCount)) {
                var worn = new List<PersonalSlot>();
                IReadOnlyDictionary<ItemStackKey, EquipmentElement> wornElements = behavior.GetWornElements(record.SoldierId);
                if (record.Slots != null) {
                    foreach (PersonalEquipmentSlot slot in record.Slots) {
                        ItemStackKey key = ItemStackKey.Create(slot.ItemId, slot.ModifierId);
                        if (!wornElements.TryGetValue(key, out EquipmentElement element) || element.Item == null) {
                            error = "MissingWornElement:" + key.ToLockString() + ":soldier=" + record.SoldierId;
                            return false;
                        }
                        worn.Add(new PersonalSlot(slot.SlotIndex, BuildCandidate(key, element, inventory.Candidates)));
                    }
                }
                inputs.Add(new SoldierAllocationInput(record.SoldierId, worn));
            }
            var request = new EquipmentAllocationRequest(inputs, variant, inventory.Candidates, true);
            if (!EquipmentAllocation.TryPlan(request, out EquipmentAllocationResult? allocation, out error)) {
                return false;
            }
            if (allocation == null || !allocation.Feasible) {
                error = "InfeasibleKit:" + DescribeShortages(allocation);
                return false;
            }

            long unitPrice = target.GetUpgradeGoldCost(party.Party, targetIndex);
            TroopUpgradeRejection priceCheck = TroopUpgradeCalculation.CheckPrice(unitPrice, requestedCount,
                ReadHeroGold(), out _);
            if (priceCheck != TroopUpgradeRejection.None) {
                error = "PriceRefused:" + priceCheck;
                return false;
            }
            int sourceTotal = sourceRosterIndex >= 0 ? party.MemberRoster.GetElementNumber(sourceRosterIndex) : 0;
            int sourceXp = sourceRosterIndex >= 0 ? party.MemberRoster.GetElementXp(sourceRosterIndex) : 0;
            TroopUpgradeRejection xpCheck = TroopUpgradeCalculation.CheckLastStackXp(requestedCount,
                sourceTotal, sourceXp > 0, out int effectiveCount);
            if (xpCheck != TroopUpgradeRejection.None) {
                error = xpCheck.ToString();
                return false;
            }
            if (effectiveCount != requestedCount) {
                error = "LastStackXpUnresolved:capped " + requestedCount + " to " + effectiveCount
                    + "; the fate of the remaining stack XP is an open prototype limitation.";
                return false;
            }

            int targetIndexInRoster = party.MemberRoster.FindIndexOfTroop(target);
            var snapshot = new TroopUpgradeSnapshot(selected.Signature,
                BuildInventorySnapshot(allocation.Plans, inventory.Candidates),
                sourceTotal, sourceRosterWounded,
                targetIndexInRoster >= 0 ? party.MemberRoster.GetElementNumber(targetIndexInRoster) : 0,
                ReadHeroGold(), behavior.Revision);
            preview = new TroopUpgradePreview(FirstChainProfile.TargetTroopId, requestedCount,
                allocation.Plans, unitPrice, snapshot);
            return true;
        }

        /// <summary>Commits one previewed operation after the mutation gates pass.</summary>
        /// <param name="preview">The preview to commit.</param>
        /// <param name="error">The commit outcome diagnostic.</param>
        /// <returns>The commit outcome category.</returns>
        internal static TroopUpgradeCommitResult Commit(TroopUpgradePreview preview, out string error) {
            error = "";
            if (preview == null) {
                throw new ArgumentNullException(nameof(preview));
            }
            IndividualEquipmentCampaignBehavior? behavior = GetBehavior();
            if (behavior == null || !behavior.IsProfileActive || behavior.IsRecoveryRequired) {
                error = "The first-chain profile is not active or requires recovery.";
                return TroopUpgradeCommitResult.Rejected;
            }
            Game? game = Game.Current;
            MobileParty? party = MobileParty.MainParty;
            if (game == null || party == null || Mission.Current != null || party.MapEvent != null
                || !(game.GameStateManager.ActiveState is MapState)) {
                error = "Use the upgrade on the idle campaign map, outside battles, missions, and screens.";
                return TroopUpgradeCommitResult.Rejected;
            }
            TroopUpgradeGameWorld world = new(behavior, preview);
            return TroopUpgradeCommit.Apply(preview, behavior.NextOperationId, world, out error);
        }

        /// <summary>Reads the hero gold as a wide value.</summary>
        private static long ReadHeroGold() {
            Hero? hero = Hero.MainHero;
            return hero != null ? hero.Gold : 0;
        }

        /// <summary>Builds the touched-stack snapshot in the deterministic plan order.</summary>
        private static List<KeyValuePair<ItemStackKey, int>> BuildInventorySnapshot(
            IReadOnlyList<SoldierAllocationPlan> plans, IReadOnlyList<EquipmentCandidate> candidates) {
            var keys = new List<ItemStackKey>();
            foreach (SoldierAllocationPlan plan in plans) {
                foreach (SlotAssignment take in plan.Take) {
                    if (!keys.Contains(take.Key)) {
                        keys.Add(take.Key);
                    }
                }
            }
            var counts = new List<KeyValuePair<ItemStackKey, int>>();
            foreach (ItemStackKey key in keys) {
                counts.Add(new KeyValuePair<ItemStackKey, int>(key,
                    candidates.Where(candidate => candidate.Key == key).Sum(candidate => candidate.Count)));
            }
            return counts;
        }

        /// <summary>Builds the candidate facts of one worn element from the record or the inventory read.</summary>
        private static EquipmentCandidate BuildCandidate(ItemStackKey key, EquipmentElement element,
            IReadOnlyList<EquipmentCandidate> inventory) {
            foreach (EquipmentCandidate candidate in inventory) {
                if (candidate.Key == key) {
                    return candidate with { Count = 1 };
                }
            }
            ItemObject? item = element.Item;
            if (item == null) {
                throw new InvalidOperationException("The worn element has no item: " + key.ToLockString());
            }
            return new EquipmentCandidate(key, 1, false, element.IsQuestItem,
                EquipmentRequirementRules.ExtractKind(item),
                EquipmentRequirementRules.ExtractClass(item),
                item.Value, true,
                EquipmentRequirementRules.ExtractWeaponModeCount(item),
                EquipmentRequirementRules.ExtractSlotFit(item));
        }

        /// <summary>Describes the first allocation failure with its per-slot shortages and reasons.</summary>
        private static string DescribeShortages(EquipmentAllocationResult? allocation) {
            if (allocation == null) {
                return "NoAllocationResult";
            }
            var text = new StringBuilder();
            foreach (SlotShortage shortage in allocation.Shortages) {
                text.Append("slot ").Append(shortage.SlotIndex).Append(' ').Append(shortage.Kind)
                    .Append(" min").Append(shortage.MinClass);
                if (shortage.Considered.Count > 0) {
                    text.Append(" [");
                    for (int index = 0; index < shortage.Considered.Count; index++) {
                        if (index > 0) {
                            text.Append(", ");
                        }
                        RejectedCandidate candidate = shortage.Considered[index];
                        text.Append(candidate.Key.ItemId).Append(':').Append(candidate.Reason);
                    }
                    text.Append(']');
                }
                text.Append(';');
            }
            return text.Length > 0 ? text.ToString() : " soldier " + allocation.FailedSoldierId + " infeasible";
        }

        /// <summary>Resolves the current campaign's registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetBehavior() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Finds one troop by its stable string ID.</summary>
        private static CharacterObject? FindTroop(string troopId) {
            MBReadOnlyList<CharacterObject>? all = CharacterObject.All;
            if (all == null) {
                return null;
            }
            foreach (CharacterObject troop in all) {
                if (troop != null && string.Equals(troop.StringId, troopId, StringComparison.Ordinal)) {
                    return troop;
                }
            }
            return null;
        }

        /// <summary>The live campaign implementation of the upgrade commit world.</summary>
        private sealed class TroopUpgradeGameWorld : ITroopUpgradeWorld {
            private readonly IndividualEquipmentCampaignBehavior _behavior;
            private readonly TroopUpgradePreview _preview;
            private readonly Dictionary<ItemStackKey, EquipmentElement> _elements = new();

            /// <summary>Creates the game world for one preview.</summary>
            /// <param name="behavior">The registry behavior owning the records.</param>
            /// <param name="preview">The preview being committed.</param>
            internal TroopUpgradeGameWorld(IndividualEquipmentCampaignBehavior behavior, TroopUpgradePreview preview) {
                _behavior = behavior;
                _preview = preview;
            }

            /// <inheritdoc/>
            public TroopUpgradeSnapshot ReadSnapshot(string variantSignature) {
                MobileParty party = MobileParty.MainParty;
                CharacterObject source = RequireTroop(FirstChainProfile.SourceTroopId);
                CharacterObject target = RequireTroop(FirstChainProfile.TargetTroopId);
                IndividualInventoryRead inventory = IndividualInventoryReader.Read(target);
                int sourceIndex = party.MemberRoster.FindIndexOfTroop(source);
                int targetIndex = party.MemberRoster.FindIndexOfTroop(target);
                var counts = new List<KeyValuePair<ItemStackKey, int>>();
                foreach (KeyValuePair<ItemStackKey, int> entry in _preview.Snapshot.InventoryCounts) {
                    counts.Add(new KeyValuePair<ItemStackKey, int>(entry.Key,
                        inventory.Candidates.Where(candidate => candidate.Key == entry.Key)
                            .Sum(candidate => candidate.Count)));
                }
                return new TroopUpgradeSnapshot(variantSignature, counts,
                    sourceIndex >= 0 ? party.MemberRoster.GetElementNumber(sourceIndex) : 0,
                    sourceIndex >= 0 ? party.MemberRoster.GetElementWoundedNumber(sourceIndex) : 0,
                    targetIndex >= 0 ? party.MemberRoster.GetElementNumber(targetIndex) : 0,
                    ReadGold(), _behavior.Revision);
            }

            /// <inheritdoc/>
            public bool IsOperationApplied(long operationId) {
                return _behavior.IsOperationApplied(operationId);
            }

            /// <inheritdoc/>
            public int CountItem(ItemStackKey key) {
                return TryResolveElement(key, out EquipmentElement element)
                    ? EquipmentPrototypeCampaignBehavior.Count(MobileParty.MainParty.ItemRoster, element)
                    : 0;
            }

            /// <inheritdoc/>
            public void AdjustItem(ItemStackKey key, int delta) {
                if (!TryResolveElement(key, out EquipmentElement element)) {
                    throw new InvalidOperationException("Missing inventory element for " + key.ToLockString() + ".");
                }
                MobileParty.MainParty.ItemRoster.AddToCounts(element, delta);
            }

            /// <inheritdoc/>
            public void RemoveSourceTroops(int count) {
                CharacterObject source = RequireTroop(FirstChainProfile.SourceTroopId);
                MobileParty.MainParty.MemberRoster.AddToCounts(source, -count, woundedCount: 0, xpChange: 0);
            }

            /// <inheritdoc/>
            public void AddSourceTroops(int count) {
                CharacterObject source = RequireTroop(FirstChainProfile.SourceTroopId);
                MobileParty.MainParty.MemberRoster.AddToCounts(source, count, woundedCount: 0, xpChange: 0);
            }

            /// <inheritdoc/>
            public void AddTargetTroops(int count) {
                CharacterObject target = RequireTroop(FirstChainProfile.TargetTroopId);
                MobileParty.MainParty.MemberRoster.AddToCounts(target, count, woundedCount: 0, xpChange: 0);
            }

            /// <inheritdoc/>
            public void RemoveTargetTroops(int count) {
                CharacterObject target = RequireTroop(FirstChainProfile.TargetTroopId);
                MobileParty.MainParty.MemberRoster.AddToCounts(target, -count, woundedCount: 0, xpChange: 0);
            }

            /// <inheritdoc/>
            public (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) ReadRosters() {
                MobileParty party = MobileParty.MainParty;
                CharacterObject source = RequireTroop(FirstChainProfile.SourceTroopId);
                CharacterObject target = RequireTroop(FirstChainProfile.TargetTroopId);
                int sourceIndex = party.MemberRoster.FindIndexOfTroop(source);
                int targetIndex = party.MemberRoster.FindIndexOfTroop(target);
                return (
                    sourceIndex >= 0 ? party.MemberRoster.GetElementNumber(sourceIndex) : 0,
                    sourceIndex >= 0 ? party.MemberRoster.GetElementWoundedNumber(sourceIndex) : 0,
                    targetIndex >= 0 ? party.MemberRoster.GetElementNumber(targetIndex) : 0,
                    targetIndex >= 0 ? party.MemberRoster.GetElementWoundedNumber(targetIndex) : 0);
            }

            /// <inheritdoc/>
            public long ReadGold() {
                Hero? hero = Hero.MainHero;
                return hero != null ? hero.Gold : 0;
            }

            /// <inheritdoc/>
            public void PayGold(long amount) {
                Hero? hero = Hero.MainHero;
                if (hero == null || amount <= 0 || amount > int.MaxValue) {
                    throw new InvalidOperationException("The payment amount is outside the supported range.");
                }
                GiveGoldAction.ApplyBetweenCharacters(hero, null, (int)amount, true);
            }

            /// <inheritdoc/>
            public void NotifyUpgraded(int count) {
                CharacterObject source = RequireTroop(FirstChainProfile.SourceTroopId);
                CharacterObject target = RequireTroop(FirstChainProfile.TargetTroopId);
                _behavior.ExpectUpgradeNotification(source, target, count);
                CampaignEventDispatcher.Instance.OnPlayerUpgradedTroops(source, target, count);
            }

            /// <inheritdoc/>
            public void ApplyRegistryChanges(IReadOnlyList<SoldierAllocationPlan> plans, long operationId) {
                // Capture the worn elements of the returns before the registry drops the slots.
                var returnElements = new Dictionary<ItemStackKey, EquipmentElement>();
                foreach (SoldierAllocationPlan plan in plans) {
                    IReadOnlyDictionary<ItemStackKey, EquipmentElement> worn = _behavior.GetWornElements(plan.SoldierId);
                    foreach (ItemStackKey key in plan.ReturnItems) {
                        if (worn.TryGetValue(key, out EquipmentElement element)) {
                            returnElements[key] = element;
                        }
                    }
                }
                foreach (KeyValuePair<ItemStackKey, EquipmentElement> entry in returnElements) {
                    MobileParty.MainParty.ItemRoster.AddToCounts(entry.Value, 1);
                }
                foreach (SlotAssignment take in EnumerateTakes(plans)) {
                    if (!_elements.ContainsKey(take.Key)
                        && !TryResolveElement(take.Key, out EquipmentElement element)) {
                        throw new InvalidOperationException("Missing taken element " + take.Key.ToLockString() + ".");
                    }
                }
                _behavior.ApplyUpgrade(plans, operationId, _elements);
            }

            /// <summary>Enumerates every take assignment of the plans in stable order.</summary>
            private static IEnumerable<SlotAssignment> EnumerateTakes(IReadOnlyList<SoldierAllocationPlan> plans) {
                foreach (SoldierAllocationPlan plan in plans) {
                    foreach (SlotAssignment take in plan.Take) {
                        yield return take;
                    }
                }
            }

            /// <summary>Resolves the live element of one exact stack from the party inventory.</summary>
            private bool TryResolveElement(ItemStackKey key, out EquipmentElement element) {
                if (_elements.TryGetValue(key, out EquipmentElement cached) && cached.Item != null) {
                    element = cached;
                    return true;
                }
                foreach (ItemRosterElement entry in MobileParty.MainParty.ItemRoster) {
                    ItemObject? item = entry.EquipmentElement.Item;
                    if (item == null) {
                        continue;
                    }
                    ItemModifier? modifier = entry.EquipmentElement.ItemModifier;
                    string modifierId = modifier != null && !string.IsNullOrEmpty(modifier.StringId)
                        && !string.Equals(modifier.StringId, "none", StringComparison.Ordinal)
                        ? modifier.StringId
                        : "";
                    if (string.Equals(item.StringId, key.ItemId, StringComparison.Ordinal)
                        && string.Equals(modifierId, key.ModifierId, StringComparison.Ordinal)) {
                        _elements[key] = entry.EquipmentElement;
                        element = entry.EquipmentElement;
                        return true;
                    }
                }
                element = default;
                return false;
            }

            /// <summary>Requires one loaded troop by its stable string ID.</summary>
            private static CharacterObject RequireTroop(string troopId) {
                MBReadOnlyList<CharacterObject>? all = CharacterObject.All;
                if (all != null) {
                    foreach (CharacterObject troop in all) {
                        if (troop != null && string.Equals(troop.StringId, troopId, StringComparison.Ordinal)) {
                            return troop;
                        }
                    }
                }
                throw new InvalidOperationException("Troop not loaded: " + troopId);
            }
        }
    }
}
