using System;
using System.Collections.Generic;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using WarAndEconomy.Equipment;
using WarAndEconomy.Equipment.Individual;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Persists and guards the single test supply assignment and its shipment.</summary>
    /// <remarks>
    /// Plan §14: the reservation comes only from the real before/after pair counts of one
    /// native loading call; the departure needs the proven leave event; the delivery happens
    /// before the native sale and never into an invisible storage; losses follow proven
    /// events only, and a load never starts a new dispatch.
    /// </remarks>
    public sealed class VillagerSupplyCampaignBehavior : CampaignBehaviorBase {
        private const int CurrentSchema = 1;

        private int _schema = CurrentSchema;
        private string _villageId = "";
        private string _receiverTownId = "";
        private string _itemId = "";
        private int _quota;
        private bool _enabled;
        private SupplyPhase _phase = SupplyPhase.NoShipment;
        private long _shipmentId;
        private string _carrierPartyId = "";
        private int _loadedDay;
        private int _departedDay;
        private string _fault = "";
        private int _producedDay;
        private int _producedAmount;
        private int _producedRemainder;
        private long _nextShipmentId = 1;
        private bool _pendingWorldVerification;

        /// <summary>The reserved item of the test chain.</summary>
        internal const string ReservedItemId = "iron";

        /// <summary>Resolves the current campaign behavior without keeping stale references.</summary>
        /// <returns>The behavior, or null outside a campaign.</returns>
        internal static VillagerSupplyCampaignBehavior? Current() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<VillagerSupplyCampaignBehavior>() : null;
        }

        /// <summary>Registers the departure, loot, destruction, and production listeners.</summary>
        public override void RegisterEvents() {
            CampaignEvents.OnSettlementLeftEvent.AddNonSerializedListener(this, OnSettlementLeft);
            CampaignEvents.OnLootDistributedToPartyEvent.AddNonSerializedListener(this, OnLootDistributed);
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, OnPartyDestroyed);
            CampaignEvents.OnItemProducedEvent.AddNonSerializedListener(this, OnItemProduced);
            CampaignEvents.OnGameLoadFinishedEvent.AddNonSerializedListener(this, OnGameLoadFinished);
        }

        /// <summary>Verifies the address of a loaded active trip once the world is ready.</summary>
        /// <remarks>
        /// The native <see cref="CampaignBehaviorBase.SyncData"/> runs before the settlement world
        /// is populated (an in-game load reported an empty town list), so the trip address check is
        /// deferred to this event, which the game raises after the world is initialized
        /// (plan §14.5 and R4 §9).
        /// </remarks>
        private void OnGameLoadFinished() {
            if (!_pendingWorldVerification) {
                return;
            }
            _pendingWorldVerification = false;
            if (!string.IsNullOrEmpty(_fault) || _villageId.Length == 0) {
                return;
            }
            if (_phase != SupplyPhase.InTransit && _phase != SupplyPhase.Loaded) {
                return;
            }
            Village? village = FindVillage(_villageId);
            if (village == null) {
                Fault("SupplyAddress: the source village '" + _villageId + "' is not loaded.");
                return;
            }
            Town? bound = FindTownBySettlement(village.TradeBound);
            if (!string.Equals(SettlementAddress(bound), _receiverTownId, StringComparison.Ordinal)) {
                Fault("SupplyAddress: the TradeBound of '" + _villageId + "' changed; the trip keeps its "
                    + "address but delivery is blocked. Load the original test save.");
            }
            MobileParty? carrier = FindParty(_carrierPartyId);
            if (carrier == null && _phase == SupplyPhase.InTransit) {
                Fault("SupplyCarrier: the carrier party of the trip in transit is not found; the outcome is "
                    + "uncertain, no compensation. Load the original test save.");
            }
        }

        /// <summary>Saves or loads the flat supply record and validates the loaded state.</summary>
        /// <param name="dataStore">The engine data store.</param>
        public override void SyncData(IDataStore dataStore) {
            SupplyStateRecord record = new() {
                Schema = _schema,
                VillageId = _villageId,
                ReceiverTownId = _receiverTownId,
                ItemId = _itemId,
                Quota = _quota,
                Enabled = _enabled,
                Phase = _phase,
                ShipmentId = _shipmentId,
                CarrierPartyId = _carrierPartyId,
                LoadedDay = _loadedDay,
                DepartedDay = _departedDay,
                Fault = _fault,
                ProducedDay = _producedDay,
                ProducedAmount = _producedAmount,
                ProducedRemainder = _producedRemainder,
            };
            if (dataStore.SyncData("supply", ref record)) {
                if (dataStore.IsLoading) {
                    ApplyLoaded(record);
                }
            }
            else if (dataStore.IsLoading) {
                _phase = SupplyPhase.NoShipment;
                _shipmentId = 0;
                _carrierPartyId = "";
                _loadedDay = 0;
                _departedDay = 0;
                _fault = "";
                _nextShipmentId = 1;
            }
        }

        /// <summary>Validates a loaded record; a load never starts a new dispatch.</summary>
        /// <param name="record">The loaded flat record.</param>
        private void ApplyLoaded(SupplyStateRecord record) {
            _schema = record.Schema;
            _villageId = record.VillageId ?? "";
            _receiverTownId = record.ReceiverTownId ?? "";
            _itemId = record.ItemId ?? "";
            _quota = record.Quota;
            _enabled = record.Enabled;
            _phase = record.Phase;
            _shipmentId = record.ShipmentId;
            _carrierPartyId = record.CarrierPartyId ?? "";
            _loadedDay = record.LoadedDay;
            _departedDay = record.DepartedDay;
            _fault = record.Fault ?? "";
            _producedDay = record.ProducedDay;
            _producedAmount = record.ProducedAmount;
            _producedRemainder = record.ProducedRemainder;
            _nextShipmentId = Math.Max(1, _shipmentId + 1);
            if (!string.IsNullOrEmpty(_fault) || _schema != CurrentSchema) {
                return;
            }
            if (_villageId.Length == 0) {
                return;
            }
            // Plan §14.5 and R4 §9: a loaded trip re-verifies its address, never re-dispatches.
            // The address check needs the populated settlement world, which the native load does
            // not provide yet; defer it to OnGameLoadFinishedEvent.
            _pendingWorldVerification = true;
        }

        /// <summary>Validates the whole assignment setup without changing state (plan §14.1).</summary>
        /// <param name="villageId">The source village string ID.</param>
        /// <param name="townId">The receiver town string ID.</param>
        /// <param name="quota">The per-trip quota.</param>
        /// <returns>An empty string when the setup may apply; otherwise the refusal reasons.</returns>
        internal string ValidateSetup(string villageId, string townId, int quota) {
            var reasons = new List<string>();
            if (!string.IsNullOrEmpty(_fault)) {
                reasons.Add("The supply requires recovery: " + _fault);
                return string.Join("; ", reasons);
            }
            bool sameAddress = string.Equals(_villageId, villageId, StringComparison.Ordinal)
                && string.Equals(_receiverTownId, townId, StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(_villageId) && sameAddress && _quota == quota) {
                return "";
            }
            if (!string.IsNullOrEmpty(_villageId) &&
                (_phase == SupplyPhase.Loaded || _phase == SupplyPhase.InTransit)) {
                reasons.Add("An active trip blocks changing the assignment until its terminal outcome.");
                return string.Join("; ", reasons);
            }
            IndividualEquipmentCampaignBehavior? registry = GetRegistry();
            if (registry == null || !registry.IsProfileActive) {
                reasons.Add("The first-chain profile is not active.");
            }
            Village? village = FindVillage(villageId);
            if (village == null) {
                reasons.Add("The village '" + villageId + "' is not loaded.");
            }
            else {
                if (!IsIronProducer(village)) {
                    reasons.Add("The village does not produce " + ReservedItemId + ".");
                }
                Town? bound = FindTownBySettlement(village.TradeBound);
                if (!string.Equals(SettlementAddress(bound), townId, StringComparison.Ordinal)) {
                    reasons.Add("The TradeBound of the village is not '" + townId + "'.");
                }
                Clan? owner = village.Settlement.OwnerClan;
                Clan? playerClan = PlayerClan();
                if (owner == null || playerClan == null || owner != playerClan) {
                    reasons.Add("The village is not owned by the player clan.");
                }
            }
            Town? town = FindTown(townId);
            if (town == null) {
                reasons.Add("The town '" + townId + "' is not loaded.");
            }
            else {
                TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
                if (smithy == null || !smithy.IsReceiverTown(townId)) {
                    reasons.Add("The town does not hold the active healthy smithy; run wae.setup_smithy first.");
                }
                Clan? townOwner = town.OwnerClan;
                Clan? playerClan2 = PlayerClan();
                if (townOwner == null || playerClan2 == null || townOwner != playerClan2) {
                    reasons.Add("The town is not owned by the player clan.");
                }
            }
            if (quota <= 0 || quota > int.MaxValue / 2) {
                reasons.Add("The quota must be positive and overflow-safe.");
            }
            return string.Join("; ", reasons);
        }

        /// <summary>Applies a validated assignment setup.</summary>
        /// <param name="villageId">The validated source village string ID.</param>
        /// <param name="townId">The validated receiver town string ID.</param>
        /// <param name="quota">The validated per-trip quota.</param>
        /// <returns>An empty string on success; otherwise the failure reason.</returns>
        internal string ApplySetup(string villageId, string townId, int quota) {
            string refusal = ValidateSetup(villageId, townId, quota);
            if (refusal.Length > 0) {
                return refusal;
            }
            bool sameAddress = string.Equals(_villageId, villageId, StringComparison.Ordinal)
                && string.Equals(_receiverTownId, townId, StringComparison.Ordinal);
            if (sameAddress && _quota == quota) {
                return "";
            }
            _villageId = villageId;
            _receiverTownId = townId;
            _itemId = ReservedItemId;
            _quota = quota;
            _enabled = true;
            return "";
        }

        /// <summary>Disables new reservations following the availability policy (plan §14.5).</summary>
        /// <returns>A description of what the disabling did to the current state.</returns>
        internal string Disable() {
            if (string.IsNullOrEmpty(_villageId)) {
                return "No assignment exists.";
            }
            _enabled = false;
            if (SupplyRules.DisableReleases(_phase)) {
                _phase = SupplyPhase.NoShipment;
                _shipmentId = 0;
                _carrierPartyId = "";
                _loadedDay = 0;
                return "Assignment disabled; the Loaded reservation was released, the physical cargo stays with the villagers.";
            }
            return "Assignment disabled; the existing trip keeps its state and address.";
        }

        /// <summary>Observes the native loading call before it changes anything (plan §14.2).</summary>
        /// <param name="village">The village argument of the native call.</param>
        /// <param name="party">The carrier argument of the native call.</param>
        /// <returns>The loading context when the call may reserve; null when the mod ignores it.</returns>
        /// <remarks>
        /// An exclusion happens before the call, so both sides stay untouched; the context is
        /// local to this one call, never a shared snapshot of all villages.
        /// </remarks>
        internal SupplyLoadingContext? BeginLoading(Village? village, MobileParty? party) {
            if (village == null || party == null || !_enabled || !string.IsNullOrEmpty(_fault)) {
                return null;
            }
            if (_phase != SupplyPhase.NoShipment) {
                return null;
            }
            if (!party.IsVillager || party.MapEvent != null) {
                return null;
            }
            VillagerPartyComponent? component = party.VillagerPartyComponent;
            if (component == null || component.Village != village) {
                return null;
            }
            if (!string.Equals(SettlementAddress(village), _villageId, StringComparison.Ordinal)) {
                return null;
            }
            ItemObject? item = FindItem(ReservedItemId);
            if (item == null) {
                return null;
            }
            EquipmentElement pair = new(item);
            return new SupplyLoadingContext(SettlementAddress(village), party.StringId,
                CountPair(village.Settlement.ItemRoster, pair), CountPair(party.Party.ItemRoster, pair));
        }

        /// <summary>Reconciles one native loading call and reserves from its real result.</summary>
        /// <param name="context">The pre-call context, or null when ignored.</param>
        /// <param name="village">The village argument after the call.</param>
        /// <param name="party">The carrier argument after the call.</param>
        internal void EndLoading(SupplyLoadingContext? context, Village? village, MobileParty? party) {
            if (context == null || village == null || party == null) {
                return;
            }
            ItemObject? item = FindItem(ReservedItemId);
            if (item == null) {
                Fault("SupplyLoading: the reserved item is no longer loaded.");
                return;
            }
            if (!string.Equals(party.StringId, context.CarrierPartyId, StringComparison.Ordinal)) {
                Fault("SupplyLoading: the carrier changed during the native loading; the transfer is uncertain.");
                return;
            }
            EquipmentElement pair = new(item);
            int villageIronAfter = CountPair(village.Settlement.ItemRoster, pair);
            int carrierIronAfter = CountPair(party.Party.ItemRoster, pair);
            SupplyReservationOutcome outcome = SupplyRules.ComputeReservation(context.VillageIronBefore,
                villageIronAfter, context.CarrierIronBefore, carrierIronAfter, _quota, out int reserved);
            if (outcome == SupplyReservationOutcome.Wait) {
                return;
            }
            if (outcome == SupplyReservationOutcome.Uncertain) {
                Fault("SupplyLoading: the village and carrier deltas disagree; the numbers are "
                    + context.VillageIronBefore + "/" + CountPair(village.Settlement.ItemRoster, pair)
                    + " village and " + context.CarrierIronBefore + "/" + CountPair(party.Party.ItemRoster, pair)
                    + " carrier. Load the original test save.");
                return;
            }
            _phase = SupplyPhase.Loaded;
            _shipmentId = _nextShipmentId;
            _nextShipmentId++;
            _carrierPartyId = context.CarrierPartyId;
            _loadedDay = CurrentDay();
            Trace("Shipment " + _shipmentId + " reserved " + reserved + " " + ReservedItemId
                + " on carrier " + _carrierPartyId + " on day " + _loadedDay
                + " (village iron " + context.VillageIronBefore + " -> " + villageIronAfter
                + ", carrier iron " + context.CarrierIronBefore + " -> " + carrierIronAfter + ").");
        }

        /// <summary>Confirms the proven departure of the reserved carrier.</summary>
        /// <param name="party">The party that left a settlement.</param>
        /// <param name="settlement">The settlement it left.</param>
        private void OnSettlementLeft(MobileParty party, Settlement settlement) {
            if (_phase != SupplyPhase.Loaded || party == null || settlement == null) {
                return;
            }
            Village? village = FindVillage(_villageId);
            if (village == null || settlement != village.Settlement
                || !string.Equals(party.StringId, _carrierPartyId, StringComparison.Ordinal)) {
                return;
            }
            _phase = SupplyPhase.InTransit;
            _departedDay = CurrentDay();
            Trace("Shipment " + _shipmentId + " left " + _villageId + " on day " + _departedDay + ".");
        }

        /// <summary>Guards the native villager sale of the reserved carrier (plan §14.4).</summary>
        /// <param name="settlement">The settlement being entered.</param>
        /// <param name="party">The villager party selling its cargo.</param>
        /// <returns>True when the native sale may run; false blocks this party's sale only.</returns>
        internal bool BeforeVillagerSale(Settlement? settlement, MobileParty? party) {
            if (settlement == null || party == null || _phase != SupplyPhase.InTransit) {
                return true;
            }
            TownSmithyCampaignBehavior? smithy = TownSmithyCampaignBehavior.Current();
            MobileParty? carrier = FindParty(_carrierPartyId);
            bool isOwn = carrier != null && carrier == party;
            ItemObject? item = FindItem(ReservedItemId);
            EquipmentElement pair = item != null ? new EquipmentElement(item) : default;
            bool reservePresent = item != null && CountPair(party.Party.ItemRoster, pair) >= _quota;
            Town? arrivalTown = FindTownBySettlement(settlement);
            bool receiverOk = smithy != null && smithy.IsReceiverTown(settlement.StringId ?? "")
                && settlement.IsTown && arrivalTown != null && !arrivalTown.IsUnderSiege;
            SupplyRules.DeliveryDecision decision = SupplyRules.DecideDelivery(isOwn,
                _phase == SupplyPhase.InTransit,
                string.Equals(settlement.StringId ?? "", _receiverTownId, StringComparison.Ordinal),
                receiverOk, smithy != null && smithy.IsActive, reservePresent);
            if (decision == SupplyRules.DeliveryDecision.NotOurs) {
                return true;
            }
            if (decision == SupplyRules.DeliveryDecision.Block) {
                // Plan §14.5: block only this party's sale; record the reason; never sell by tick.
                Fault("SupplyDelivery: the arrival of shipment " + _shipmentId + " at '"
                    + (settlement.StringId ?? "?") + "' is blocked; the reserve was not moved and the sale of "
                    + "this party is skipped.");
                return false;
            }
            int beforeCarrier = CountPair(party.Party.ItemRoster, pair);
            party.Party.ItemRoster.AddToCounts(pair, -_quota);
            int afterCarrier = CountPair(party.Party.ItemRoster, pair);
            if (afterCarrier != beforeCarrier - _quota) {
                Fault("SupplyDelivery: the carrier removal did not match the reserved count.");
                return false;
            }
            string addError = smithy != null ? smithy.AddInputStock(ReservedItemId, _quota) : "No smithy.";
            if (addError.Length > 0) {
                // Restore the carrier side so nothing vanishes between the two stocks.
                party.Party.ItemRoster.AddToCounts(pair, _quota);
                Fault("SupplyDelivery: the smithy refused the transfer: " + addError);
                return false;
            }
            if (smithy != null && smithy.ReadInputStock(ReservedItemId) < _quota) {
                party.Party.ItemRoster.AddToCounts(pair, _quota);
                Fault("SupplyDelivery: the smithy stock did not take the delivered count.");
                return false;
            }
            _phase = SupplyPhase.Delivered;
            Trace("Shipment " + _shipmentId + " delivered " + _quota + " " + ReservedItemId
                + " to the smithy stock of '" + _receiverTownId + "' before the native sale.");
            // Plan §14.4 step 8: a free smithy starts a cycle now; a refused start leaves the
            // delivered stock at the input and the hourly tick retries later.
            if (smithy != null) {
                string startRefusal = smithy.StartCycleAfterDelivery();
                if (startRefusal.Length > 0) {
                    Trace("Cycle start after delivery refused: " + startRefusal);
                }
            }
            return true;
        }

        /// <summary>Resolves a battle loot event against the reserved pair (plan §14.6).</summary>
        /// <param name="winner">The loot winner party.</param>
        /// <param name="defeated">The defeated party.</param>
        /// <param name="items">The distributed items.</param>
        private void OnLootDistributed(PartyBase winner, PartyBase defeated, ItemRoster items) {
            if (_phase != SupplyPhase.InTransit || defeated == null) {
                return;
            }
            MobileParty? carrier = FindParty(_carrierPartyId);
            if (carrier == null || defeated.MobileParty != carrier) {
                return;
            }
            ItemObject? item = FindItem(ReservedItemId);
            if (item == null) {
                Fault("SupplyLoss: the reserved item is no longer loaded while the carrier was looted.");
                return;
            }
            EquipmentElement pair = new(item);
            int taken = CountPair(items, pair);
            int remaining = CountPair(carrier.Party.ItemRoster, pair);
            SupplyRules.LossOutcome outcome = SupplyRules.ResolveLoss(_quota, taken, remaining);
            if (outcome == SupplyRules.LossOutcome.Keep) {
                return;
            }
            if (outcome == SupplyRules.LossOutcome.Lost) {
                _phase = SupplyPhase.Lost;
                Trace("Shipment " + _shipmentId + " lost its reserved pair to the battle loot of '"
                    + DescribeParty(winner) + "'.");
                return;
            }
            _phase = SupplyPhase.Uncertain;
            Fault("SupplyLoss: the loot event does not prove the outcome of shipment " + _shipmentId + ".");
        }

        /// <summary>Records the loss of delivery capability when the carrier is destroyed.</summary>
        /// <param name="party">The destroyed party.</param>
        /// <param name="owner">The party owner at destruction.</param>
        private void OnPartyDestroyed(MobileParty party, PartyBase owner) {
            if (_phase != SupplyPhase.InTransit && _phase != SupplyPhase.Loaded) {
                return;
            }
            if (party == null || !string.Equals(party.StringId, _carrierPartyId, StringComparison.Ordinal)) {
                return;
            }
            // Plan §14.6: destruction without winner data does not prove who got the ore.
            _phase = SupplyPhase.Uncertain;
            Fault("SupplyLoss: the carrier of shipment " + _shipmentId + " was destroyed; the cargo outcome "
                + "is unproven and no compensation follows.");
        }

        /// <summary>Observes the iron production of the selected village for T04 (plan §14.1).</summary>
        /// <param name="item">The produced item.</param>
        /// <param name="settlement">The producing settlement.</param>
        /// <param name="amount">The produced amount.</param>
        private void OnItemProduced(ItemObject item, Settlement settlement, int amount) {
            if (item == null || settlement == null || _villageId.Length == 0) {
                return;
            }
            Village? village = FindVillage(_villageId);
            if (village == null || settlement != village.Settlement
                || !string.Equals(item.StringId, ReservedItemId, StringComparison.Ordinal)) {
                return;
            }
            EquipmentElement pair = new(item);
            _producedDay = CurrentDay();
            _producedAmount = amount;
            _producedRemainder = CountPair(settlement.ItemRoster, pair);
            Trace("Production observation: " + amount + " " + ReservedItemId + " in '" + _villageId
                + "', remainder " + _producedRemainder + ", day " + _producedDay + ".");
        }

        /// <summary>Lists the iron-producing villages with their state for the setup choice.</summary>
        /// <returns>A multi-line read-only candidate report.</returns>
        internal string DescribeCandidates() {
            var text = new StringBuilder("Iron-producing villages:\n");
            MBReadOnlyList<Village>? villages = Village.All;
            if (villages == null) {
                return "The village list is unavailable.";
            }
            ItemObject? iron = FindItem(ReservedItemId);
            foreach (Village village in villages) {
                if (village == null || !IsIronProducer(village)) {
                    continue;
                }
                Town? bound = FindTownBySettlement(village.TradeBound);
                Settlement? settlement = village.Settlement;
                int stock = 0;
                if (iron != null && settlement != null) {
                    stock = CountPair(settlement.ItemRoster, new EquipmentElement(iron));
                }
                string owner = "none";
                if (settlement != null && settlement.OwnerClan != null) {
                    owner = settlement.OwnerClan.StringId ?? "none";
                }
                text.AppendLine("  " + SettlementAddress(village) + ": bound=" + SettlementAddress(bound)
                    + ", owner=" + owner
                    + ", ironStock=" + stock
                    + (string.Equals(SettlementAddress(village), _villageId, StringComparison.Ordinal)
                        ? " [assigned]" : ""));
            }
            return text.ToString();
        }

        /// <summary>Reports the assignment, the shipment, and the observations without changes.</summary>
        /// <returns>A multi-line read-only report.</returns>
        internal string Describe() {
            var text = new StringBuilder($"village={Display(_villageId)}; receiver={Display(_receiverTownId)}; "
                + $"quota={_quota}; enabled={_enabled}; phase={_phase}; shipment={_shipmentId}; "
                + $"carrier={Display(_carrierPartyId)}\n");
            if (!string.IsNullOrEmpty(_fault)) {
                text.AppendLine("SUPPLY FAULT: " + _fault);
            }
            if (_loadedDay > 0) {
                text.AppendLine($"loadedDay={_loadedDay}; departedDay={_departedDay}");
            }
            if (_producedDay > 0) {
                text.AppendLine($"production: day={_producedDay}, amount={_producedAmount}, "
                    + $"remainder={_producedRemainder}");
            }
            text.AppendLine("A disabled assignment never creates a new reserve; a load never re-dispatches.");
            foreach (string entry in _trace) {
                text.AppendLine(entry);
            }
            return text.ToString();
        }

        /// <summary>Checks whether the dialog purchase of the conversation party must be blocked.</summary>
        /// <returns>True when the conversation party is the active carrier with a live reservation.</returns>
        /// <remarks>
        /// Plan §14.6: the reserved carrier cannot sell its whole cargo in the dialog while the
        /// trip is active; other parties keep their normal trade conversations.
        /// </remarks>
        internal bool BlocksDialogPurchase() {
            if (_phase != SupplyPhase.Loaded && _phase != SupplyPhase.InTransit) {
                return false;
            }
            MobileParty? conversation = MobileParty.ConversationParty;
            return conversation != null && string.Equals(conversation.StringId, _carrierPartyId, StringComparison.Ordinal);
        }

        /// <summary>Snaps the reserved pair count of the conversation carrier before a robbery.</summary>
        /// <returns>The count before the consequence, or -1 when no observation applies.</returns>
        internal int SnapshotConversationCarrier() {
            if (_phase != SupplyPhase.Loaded && _phase != SupplyPhase.InTransit) {
                return -1;
            }
            MobileParty? conversation = MobileParty.ConversationParty;
            if (conversation == null
                || !string.Equals(conversation.StringId, _carrierPartyId, StringComparison.Ordinal)) {
                return -1;
            }
            ItemObject? item = FindItem(ReservedItemId);
            if (item == null) {
                return -1;
            }
            return CountPair(conversation.Party.ItemRoster, new EquipmentElement(item));
        }

        /// <summary>Resolves the robbery outcome against the before snapshot.</summary>
        /// <param name="beforeCount">The snapshot from the prefix, or -1 to ignore.</param>
        /// <remarks>
        /// Plan §14.6: a covered reserve stays; a proven removal of the last instances is Lost;
        /// anything ambiguous is Uncertain. The offer calculation never deducts anything.
        /// </remarks>
        internal void ResolveConversationLoot(int beforeCount) {
            if (beforeCount < 0 || (_phase != SupplyPhase.Loaded && _phase != SupplyPhase.InTransit)) {
                return;
            }
            MobileParty? conversation = MobileParty.ConversationParty;
            ItemObject? item = FindItem(ReservedItemId);
            if (conversation == null || item == null) {
                _phase = SupplyPhase.Uncertain;
                Fault("SupplyLoss: the robbery outcome of shipment " + _shipmentId + " cannot be observed.");
                return;
            }
            int remaining = CountPair(conversation.Party.ItemRoster, new EquipmentElement(item));
            int taken = beforeCount - remaining;
            SupplyRules.LossOutcome outcome = SupplyRules.ResolveLoss(_quota, Math.Max(taken, 0), remaining);
            if (outcome == SupplyRules.LossOutcome.Keep) {
                return;
            }
            if (outcome == SupplyRules.LossOutcome.Lost) {
                _phase = SupplyPhase.Lost;
                Trace("Shipment " + _shipmentId + " lost its reserved pair to the dialog robbery.");
                return;
            }
            _phase = SupplyPhase.Uncertain;
            Fault("SupplyLoss: the dialog robbery does not prove the outcome of shipment " + _shipmentId + ".");
        }

        /// <summary>Records a visible first failure and blocks further supply operations.</summary>
        /// <param name="error">The structured supply failure reason.</param>
        private void Fault(string error) {
            if (string.IsNullOrEmpty(_fault)) {
                _fault = error;
                InformationManager.DisplayMessage(new InformationMessage("WarAndEconomy: " + error));
            }
        }

        /// <summary>Keeps a bounded diagnostic trace.</summary>
        private readonly Queue<string> _trace = new();

        /// <summary>Enqueues one trace line with a bounded size.</summary>
        private void Trace(string message) {
            if (_trace.Count == 40) {
                _trace.Dequeue();
            }
            _trace.Enqueue(message);
        }

        /// <summary>Checks whether one village type produces the reserved item.</summary>
        private static bool IsIronProducer(Village village) {
            VillageType? type = village.VillageType;
            MBReadOnlyList<ValueTuple<ItemObject, float>>? productions = type?.Productions;
            if (productions == null) {
                return false;
            }
            foreach (ValueTuple<ItemObject, float> production in productions) {
                ItemObject? item = production.Item1;
                if (item != null && string.Equals(item.StringId, ReservedItemId, StringComparison.Ordinal)) {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Counts one exact element pair in a roster.</summary>
        private static int CountPair(ItemRoster roster, EquipmentElement pair) {
            return EquipmentPrototypeCampaignBehavior.Count(roster, pair);
        }

        /// <summary>Reads the settlement string ID of one fief component.</summary>
        /// <param name="fief">The village or town component, or null.</param>
        /// <returns>The settlement string ID, or an empty string when unavailable.</returns>
        /// <remarks>
        /// In 1.5.7 the fief component <c>StringId</c> is the component ID (for example
        /// <c>town_comp_B1</c>); every command, report, and saved address uses the settlement ID
        /// (<c>town_B1</c>) read through <c>fief.Settlement</c>.
        /// </remarks>
        private static string SettlementAddress(SettlementComponent? fief) {
            if (fief == null) {
                return "";
            }
            Settlement? settlement = fief.Settlement;
            if (settlement == null || settlement.StringId == null) {
                return "";
            }
            return settlement.StringId;
        }

        /// <summary>Finds one loaded village by its settlement string ID.</summary>
        /// <remarks>
        /// In 1.5.7 <c>Village</c> is a fief component whose own <c>StringId</c> is the component ID
        /// (for example <c>village_comp_B1_3</c>); commands and reports use the settlement ID
        /// (<c>village_B1_3</c>), so the match goes through <c>village.Settlement</c>.
        /// </remarks>
        private static Village? FindVillage(string villageId) {
            if (villageId.Length == 0) {
                return null;
            }
            MBReadOnlyList<Village>? villages = Village.All;
            if (villages == null) {
                return null;
            }
            foreach (Village village in villages) {
                if (village == null) {
                    continue;
                }
                Settlement? settlement = village.Settlement;
                if (settlement != null && string.Equals(settlement.StringId, villageId, StringComparison.Ordinal)) {
                    return village;
                }
            }
            return null;
        }

        /// <summary>Finds one loaded town by its settlement string ID.</summary>
        /// <remarks>
        /// As with villages, the match goes through the town settlement because the fief
        /// component carries its own component ID.
        /// </remarks>
        private static Town? FindTown(string townId) {
            if (townId.Length == 0) {
                return null;
            }
            MBReadOnlyList<Town>? towns = Town.AllTowns;
            if (towns == null) {
                return null;
            }
            foreach (Town town in towns) {
                if (town == null) {
                    continue;
                }
                Settlement? settlement = town.Settlement;
                if (settlement != null && string.Equals(settlement.StringId, townId, StringComparison.Ordinal)) {
                    return town;
                }
            }
            return null;
        }

        /// <summary>Finds the town fief behind one settlement reference.</summary>
        /// <param name="settlement">The settlement to resolve, or null.</param>
        /// <returns>The town whose settlement matches; null for villages and castles.</returns>
        /// <remarks>
        /// In 1.5.7 <c>Town</c> is a fief component, not a <see cref="Settlement"/> subclass,
        /// so the trade-bound and arrival checks resolve the town through its settlement.
        /// </remarks>
        private static Town? FindTownBySettlement(Settlement? settlement) {
            if (settlement == null) {
                return null;
            }
            MBReadOnlyList<Town>? towns = Town.AllTowns;
            if (towns == null) {
                return null;
            }
            foreach (Town town in towns) {
                if (town != null && town.Settlement == settlement) {
                    return town;
                }
            }
            return null;
        }

        /// <summary>Finds one loaded party by its unique string ID.</summary>
        private static MobileParty? FindParty(string partyId) {
            if (partyId.Length == 0) {
                return null;
            }
            MBReadOnlyList<MobileParty>? parties = MobileParty.All;
            if (parties == null) {
                return null;
            }
            foreach (MobileParty party in parties) {
                if (party != null && string.Equals(party.StringId, partyId, StringComparison.Ordinal)) {
                    return party;
                }
            }
            return null;
        }

        /// <summary>Finds one loaded item by its stable string ID.</summary>
        private static ItemObject? FindItem(string itemId) {
            Game? game = Game.Current;
            MBObjectManager? manager = game?.ObjectManager;
            return manager != null ? manager.GetObject<ItemObject>(itemId) : null;
        }

        /// <summary>Reads the player clan of the current campaign.</summary>
        private static Clan? PlayerClan() {
            Clan? clan = Clan.PlayerClan;
            return clan;
        }

        /// <summary>Resolves the current campaign registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetRegistry() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Displays an empty control string with the console's explicit token.</summary>
        private static string Display(string value) {
            return string.IsNullOrEmpty(value) ? "none" : value;
        }

        /// <summary>Reads the current whole campaign day from the monotonic campaign clock.</summary>
        /// <returns>The floored elapsed days since the campaign start; zero before a campaign exists.</returns>
        /// <remarks>
        /// <c>ElapsedDaysUntilNow</c> measures the span between the receiver and now, so the day
        /// counter must read it from the campaign time model's <c>CampaignStartTime</c>; reading it
        /// from <c>CampaignTime.Now</c> is always zero (found in the 2026-12-22 in-game run).
        /// </remarks>
        private static int CurrentDay() {
            Campaign? campaign = Campaign.Current;
            GameModels? models = campaign != null ? campaign.Models : null;
            CampaignTimeModel? timeModel = models != null ? models.CampaignTimeModel : null;
            if (timeModel == null) {
                return 0;
            }
            return (int)Math.Floor(timeModel.CampaignStartTime.ElapsedDaysUntilNow);
        }

        /// <summary>Describes one party for diagnostics without requiring a mobile party.</summary>
        /// <param name="party">The party to describe, or null.</param>
        /// <returns>The party string ID, name, or a question mark.</returns>
        private static string DescribeParty(PartyBase? party) {
            if (party == null) {
                return "?";
            }
            MobileParty? mobile = party.MobileParty;
            if (mobile != null && !string.IsNullOrEmpty(mobile.StringId)) {
                return mobile.StringId;
            }
            TaleWorlds.Localization.TextObject? name = party.Name;
            return name != null ? name.ToString() : "?";
        }
    }

    /// <summary>The local before-snapshot of one native loading call.</summary>
    /// <remarks>
    /// Plan §14.2: the context belongs to one call, never to a shared snapshot of all villages.
    /// </remarks>
    internal sealed class SupplyLoadingContext {
        /// <summary>Creates one loading context.</summary>
        /// <param name="villageId">The village string ID of the call.</param>
        /// <param name="carrierPartyId">The carrier string ID of the call.</param>
        /// <param name="villageIronBefore">The village pair count before the call.</param>
        /// <param name="carrierIronBefore">The carrier pair count before the call.</param>
        internal SupplyLoadingContext(string villageId, string carrierPartyId,
            int villageIronBefore, int carrierIronBefore) {
            VillageId = villageId;
            CarrierPartyId = carrierPartyId;
            VillageIronBefore = villageIronBefore;
            CarrierIronBefore = carrierIronBefore;
        }

        /// <summary>The village string ID of the call.</summary>
        internal string VillageId { get; }

        /// <summary>The carrier string ID of the call.</summary>
        internal string CarrierPartyId { get; }

        /// <summary>The village pair count before the call.</summary>
        internal int VillageIronBefore { get; }

        /// <summary>The carrier pair count before the call.</summary>
        internal int CarrierIronBefore { get; }
    }
}