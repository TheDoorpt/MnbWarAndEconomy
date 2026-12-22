using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Buildings;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;
using TaleWorlds.ObjectSystem;
using TaleWorlds.SaveSystem;
using TaleWorlds.MountAndBlade;
using WarAndEconomy.Equipment;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>Persists and validates the test smithy state of the first economic chain.</summary>
    /// <remarks>
    /// Plan §13: the setup validates before it mutates, the load verifies the saved building
    /// without adding another one, and a running cycle keeps its own frozen snapshot. Recipe
    /// binding reads the module XML once and never re-reads it per tick.
    /// </remarks>
    public sealed class TownSmithyCampaignBehavior : CampaignBehaviorBase {
        private const int CurrentSchema = 1;
        private const string ModuleId = "WarAndEconomy";
        private const string RecipeFileName = "production_recipes.xml";

        private int _schema = CurrentSchema;
        private SmithyPhase _phase = SmithyPhase.Empty;
        private string _townId = "";
        private string _recipeId = "";
        private readonly List<SmithyStockEntry> _inputStock = new();
        private readonly List<SmithyStockEntry> _outputStock = new();
        private bool _cycleActive;
        private string _cycleRecipeId = "";
        private int _cycleStartDay;
        private int _cycleDurationDays;
        private readonly List<SmithyStockEntry> _cycleInputs = new();
        private readonly List<SmithyStockEntry> _cycleOutputs = new();
        private long _cycleId;
        private string _fault = "";
        private SmithyRecipeBinder.Result? _recipeBinding;
        private string _recipePath = "";
        private string _recipeSchema = "";
        private readonly SmithyProductionService _production = new();
        private readonly SmithyStockWorldAdapter _stockWorld;
        private bool _pendingWorldVerification;

        /// <summary>Creates the behavior and binds its stock world adapter.</summary>
        public TownSmithyCampaignBehavior() {
            _stockWorld = new SmithyStockWorldAdapter(this);
        }

        /// <summary>Resolves the current campaign behavior without keeping stale references.</summary>
        /// <returns>The behavior, or null outside a campaign.</returns>
        internal static TownSmithyCampaignBehavior? Current() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<TownSmithyCampaignBehavior>() : null;
        }

        /// <summary>The stable string ID of the smithy town, or empty when none is set.</summary>
        internal string TownId => _townId;

        /// <summary>Registers the hourly production tick and the town menu entries.</summary>
        public override void RegisterEvents() {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.OnGameLoadFinishedEvent.AddNonSerializedListener(this, OnGameLoadFinished);
        }

        /// <summary>Verifies the world-dependent parts of a loaded record once the world is ready.</summary>
        /// <remarks>
        /// The native <see cref="CampaignBehaviorBase.SyncData"/> runs before the settlement and
        /// item worlds are populated (an in-game load reported an empty town list), so the building
        /// and cycle checks are deferred to this event, which the game raises after the world is
        /// initialized (plan §13.1 step 4).
        /// </remarks>
        private void OnGameLoadFinished() {
            if (!_pendingWorldVerification) {
                return;
            }
            _pendingWorldVerification = false;
            if (_phase != SmithyPhase.Active || !string.IsNullOrEmpty(_fault)) {
                return;
            }
            EnsureSavedBuilding();
            VerifyCycleSnapshot();
        }

        /// <summary>Registers the smithy town menu entries once per launched session.</summary>
        /// <param name="starter">The campaign game starter of the launched session.</param>
        private static void OnSessionLaunched(CampaignGameStarter starter) {
            SmithyMenuBootstrapper.Register(starter);
        }

        /// <summary>Runs at most one completion and one start per tick, in the fixed order.</summary>
        /// <remarks>
        /// Plan §15.3: complete first, then start, each once per call, with no catch-up loop;
        /// an idle smithy never accumulates a historical backlog.
        /// </remarks>
        private void OnHourlyTick() {
            if (!IsActive) {
                return;
            }
            int today = CurrentDay();
            string error;
            if (_production.IsRunning && _production.TryComplete(today, _stockWorld, out error)) {
                Trace("Cycle " + _production.CycleId + " completed on day " + today + ".");
                SyncCycleFields();
            }
            if (!_production.IsRunning) {
                SmithyRecipe? recipe = ResolveStartRecipe();
                if (recipe != null && _production.TryStart(recipe, today, _stockWorld, out error)) {
                    Trace("Cycle " + _production.CycleId + " started on day " + today + ".");
                    SyncCycleFields();
                }
            }
        }

        /// <summary>Whether the smithy is set up and healthy enough for the building filter.</summary>
        internal bool IsActive => _phase == SmithyPhase.Active && string.IsNullOrEmpty(_fault);

        /// <summary>Saves or loads the flat smithy record and validates the loaded state.</summary>
        /// <param name="dataStore">The engine data store.</param>
        public override void SyncData(IDataStore dataStore) {
            SmithyStateRecord record = new() {
                Schema = _schema,
                Phase = _phase,
                TownId = _townId,
                RecipeId = _recipeId,
                InputStock = new List<SmithyStockEntry>(_inputStock),
                OutputStock = new List<SmithyStockEntry>(_outputStock),
                CycleActive = _cycleActive,
                CycleRecipeId = _cycleRecipeId,
                CycleStartDay = _cycleStartDay,
                CycleDurationDays = _cycleDurationDays,
                CycleInputs = new List<SmithyStockEntry>(_cycleInputs),
                CycleOutputs = new List<SmithyStockEntry>(_cycleOutputs),
                CycleId = _cycleId,
                Fault = _fault,
            };
            if (dataStore.SyncData("smithy", ref record)) {
                if (dataStore.IsLoading) {
                    ApplyLoaded(record);
                }
            }
            else if (dataStore.IsLoading) {
                _phase = SmithyPhase.Empty;
                _townId = "";
                _recipeId = "";
                _inputStock.Clear();
                _outputStock.Clear();
                _cycleActive = false;
                _cycleRecipeId = "";
                _cycleStartDay = 0;
                _cycleDurationDays = 0;
                _cycleInputs.Clear();
                _cycleOutputs.Clear();
                _cycleId = 0;
                _production.Restore(null, 0);
                _fault = "";
            }
        }

        /// <summary>Validates a loaded record and blocks operations on inconsistency.</summary>
        /// <param name="record">The loaded flat record.</param>
        private void ApplyLoaded(SmithyStateRecord record) {
            _recipeBinding = null;
            if (record.Schema != CurrentSchema) {
                _fault = "SmithySchema: unsupported schema " + record.Schema + ".";
                return;
            }
            _schema = record.Schema;
            _phase = record.Phase;
            _townId = record.TownId ?? "";
            _recipeId = record.RecipeId ?? "";
            _inputStock.Clear();
            if (record.InputStock != null) {
                _inputStock.AddRange(record.InputStock);
            }
            _outputStock.Clear();
            if (record.OutputStock != null) {
                _outputStock.AddRange(record.OutputStock);
            }
            _cycleActive = record.CycleActive;
            _cycleRecipeId = record.CycleRecipeId ?? "";
            _cycleStartDay = record.CycleStartDay;
            _cycleDurationDays = record.CycleDurationDays;
            _cycleInputs.Clear();
            if (record.CycleInputs != null) {
                _cycleInputs.AddRange(record.CycleInputs);
            }
            _cycleOutputs.Clear();
            if (record.CycleOutputs != null) {
                _cycleOutputs.AddRange(record.CycleOutputs);
            }
            _cycleId = record.CycleId;
            _fault = record.Fault ?? "";
            if (!string.IsNullOrEmpty(_fault)) {
                return;
            }
            if (_phase == SmithyPhase.Empty) {
                if (_townId.Length > 0 || _recipeId.Length > 0 || _cycleActive) {
                    _fault = "SmithyState: an empty phase cannot carry a town, a recipe, or a cycle.";
                }
                _production.Restore(null, 0);
                return;
            }
            if (_phase != SmithyPhase.Active || _townId.Length == 0 || _recipeId.Length == 0) {
                _fault = "SmithyState: the active phase requires a town and a recipe.";
                return;
            }
            if (_cycleActive && _cycleDurationDays <= 0) {
                _fault = "SmithyCycle: a running cycle requires a positive frozen duration.";
                return;
            }
            if (_cycleActive) {
                var inputs = new List<SmithyRecipeItem>();
                foreach (SmithyStockEntry entry in _cycleInputs) {
                    inputs.Add(new SmithyRecipeItem(entry.ItemId, entry.Count));
                }
                var outputs = new List<SmithyRecipeItem>();
                foreach (SmithyStockEntry entry in _cycleOutputs) {
                    outputs.Add(new SmithyRecipeItem(entry.ItemId, entry.Count));
                }
                try {
                    _production.Restore(new SmithyCycleSnapshot(_cycleRecipeId, inputs, outputs,
                        _cycleStartDay, _cycleDurationDays), _cycleId);
                }
                catch (ArgumentException exception) {
                    _fault = "SmithyCycle: " + exception.Message;
                }
            }
            else {
                _production.Restore(null, _cycleId);
            }
            if (!string.IsNullOrEmpty(_fault)) {
                return;
            }
            // The building and cycle checks need the populated town and item worlds, which the
            // native load does not provide yet; defer them to OnGameLoadFinishedEvent.
            _pendingWorldVerification = true;
        }

        /// <summary>Ensures exactly one smithy building exists in the saved town after a load.</summary>
        /// <remarks>
        /// Plan §13.1 step 4 asked to verify the saved building without adding another one. The
        /// first in-game round trip proved the engine does not persist a <see cref="Building"/>
        /// whose <see cref="BuildingType"/> is registered at runtime (a vanilla building level
        /// survives the same save/load, the mod's does not), so the authoritative record (the
        /// active phase, the town, and the recipe) re-creates the single missing building here.
        /// A duplicated or unresolvable state still faults instead of being repaired.
        /// </remarks>
        private void EnsureSavedBuilding() {
            Town? town = FindTown(_townId);
            if (town == null) {
                _fault = "SmithyTown: the saved town '" + _townId + "' is not loaded.";
                return;
            }
            BuildingType? type = SmithyBuildingTypes.EnsureRegistered();
            if (type == null) {
                _fault = "SmithyType: the smithy building type is unavailable.";
                return;
            }
            int matches = 0;
            foreach (Building building in town.Buildings) {
                if (building != null && building.BuildingType != null
                    && building.BuildingType.StringId == SmithyBuildingTypes.SmithyTypeId) {
                    matches++;
                }
            }
            if (matches > 1) {
                _fault = "SmithyBuilding: expected at most one saved smithy in '" + _townId
                    + "', found " + matches + ". Load the original test save.";
                return;
            }
            if (matches == 0) {
                try {
                    town.Buildings.Add(new Building(type, town, 0f, 1));
                    Trace("SmithyBuilding: the engine dropped the runtime-registered smithy on load; "
                        + "re-created the single building in '" + _townId + "'.");
                }
                catch (Exception exception) {
                    _fault = "SmithyBuilding: the smithy building could not be re-created in '" + _townId
                        + "': " + exception.Message;
                }
            }
        }

        /// <summary>Verifies the frozen cycle references against the loaded item catalog (plan §13.4).</summary>
        private void VerifyCycleSnapshot() {
            if (!_cycleActive) {
                return;
            }
            foreach (SmithyStockEntry entry in _cycleInputs.Concat(_cycleOutputs)) {
                if (!ItemExists(entry.ItemId)) {
                    // Forbidden completion: no substitution, no automatic input return.
                    _fault = "SmithyCycle: the item '" + entry.ItemId + "' of the running cycle no longer resolves; "
                        + "the cycle cannot complete. Load the original test save.";
                    return;
                }
            }
        }

        /// <summary>Checks whether the building filter allows the smithy for one town.</summary>
        /// <param name="town">The candidate town from the native filter.</param>
        /// <returns>True only for the active phase, the selected town, and a real town.</returns>
        internal bool IsSmithyFilterAllowed(Town? town) {
            if (!IsActive || town == null || !town.IsTown) {
                return false;
            }
            Settlement? settlement = town.Settlement;
            return settlement != null && string.Equals(settlement.StringId, _townId, StringComparison.Ordinal);
        }

        /// <summary>Adds delivered items to the smithy input stock.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <param name="count">The positive delivered count.</param>
        /// <returns>An empty string on success; otherwise the refusal reason.</returns>
        /// <remarks>
        /// Plan §14.4 step 6: the transfer adds exactly what it removed from the carrier; the
        /// caller verifies both sides before confirming the delivery.
        /// </remarks>
        internal string AddInputStock(string itemId, int count) {
            if (!IsActive) {
                return "The smithy is not active or has a fault.";
            }
            if (count <= 0) {
                return "The delivered count must be positive.";
            }
            if (!ItemExists(itemId)) {
                return "The delivered item '" + itemId + "' is not loaded.";
            }
            foreach (SmithyStockEntry entry in _inputStock) {
                if (string.Equals(entry.ItemId, itemId, StringComparison.Ordinal)) {
                    entry.Count += count;
                    return "";
                }
            }
            _inputStock.Add(new SmithyStockEntry(itemId, count));
            return "";
        }

        /// <summary>Reads the available count of one item in the input stock.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <returns>The available count; zero when absent.</returns>
        internal int ReadInputStock(string itemId) {
            foreach (SmithyStockEntry entry in _inputStock) {
                if (string.Equals(entry.ItemId, itemId, StringComparison.Ordinal)) {
                    return entry.Count;
                }
            }
            return 0;
        }

        /// <summary>Reads the available count of one item in the output stock.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <returns>The available count; zero when absent.</returns>
        internal int ReadOutputStock(string itemId) {
            return CountIn(_outputStock, itemId);
        }

        /// <summary>The persisted output stock entries for the collection preview.</summary>
        internal IReadOnlyList<SmithyStockEntry> OutputStockEntries => _outputStock;

        /// <summary>Checks whether one settlement is the smithy town.</summary>
        /// <param name="settlement">The settlement to check.</param>
        /// <returns>True when the settlement is the active smithy town.</returns>
        internal bool IsTownSettlement(Settlement? settlement) {
            if (settlement == null) {
                return false;
            }
            Town? town = FindTownBySettlement(settlement);
            if (town == null) {
                return false;
            }
            Settlement? townSettlement = town.Settlement;
            return townSettlement != null
                && string.Equals(townSettlement.StringId, _townId, StringComparison.Ordinal);
        }

        /// <summary>Checks whether the smithy town belongs to the player clan.</summary>
        /// <returns>True when the town owner is the player clan.</returns>
        internal bool TownOwnedByPlayerClan() {
            Town? town = FindTown(_townId);
            Clan? playerClan = Clan.PlayerClan;
            return town != null && playerClan != null && town.OwnerClan == playerClan;
        }

        /// <summary>Allocates the next collect request ID.</summary>
        /// <returns>The fresh request ID.</returns>
        internal long NextCollectRequestId() {
            _nextCollectRequestId++;
            return _nextCollectRequestId;
        }

        /// <summary>Checks whether a collect request already transferred its items.</summary>
        /// <param name="requestId">The request ID to check.</param>
        /// <returns>True when the request was applied; a repeat adds nothing.</returns>
        internal bool IsCollectApplied(long requestId) {
            return _appliedCollectRequests.Contains(requestId);
        }

        private long _nextCollectRequestId;
        private readonly HashSet<long> _appliedCollectRequests = new();

        /// <summary>Transfers one exact output pair to the main party through the shared transfer.</summary>
        /// <param name="key">The exact item/modifier pair to collect.</param>
        /// <param name="count">The positive count to move.</param>
        /// <param name="requestId">The unique request ID; a repeated ID never transfers twice.</param>
        /// <param name="error">The refusal or failure diagnostic.</param>
        /// <returns>The transfer outcome category.</returns>
        /// <remarks>
        /// Plan §15.6: every precondition refuses before the first change, and the transfer is
        /// verified and compensated on both sides as one operation.
        /// </remarks>
        internal ItemTransferResult CollectOutput(ItemStackKey key, int count, long requestId, out string error) {
            error = "";
            if (IsCollectApplied(requestId)) {
                return ItemTransferResult.Rejected;
            }
            MobileParty? party = MobileParty.MainParty;
            Settlement? current = party?.CurrentSettlement;
            string reason = SmithyCollectRules.Validate(IsActive, IsTownSettlement(current),
                TownOwnedByPlayerClan(), IsScreenFreeForCollect(), ReadOutputStock(key.ItemId), count);
            if (reason.Length > 0) {
                if (reason.StartsWith("Another screen", StringComparison.Ordinal)) {
                    reason += " [" + SmithyCollectFlow.DescribeScreenBlock() + "]";
                }
                error = reason;
                return ItemTransferResult.Rejected;
            }
            if (party == null) {
                error = "No active main party.";
                return ItemTransferResult.Rejected;
            }
            ItemObject? item = FindItem(key.ItemId);
            if (item == null) {
                error = "The collected item is not loaded.";
                return ItemTransferResult.Rejected;
            }
            var sourceStacks = new List<InventoryStack>();
            foreach (SmithyStockEntry entry in _outputStock) {
                if (entry.Count > 0) {
                    sourceStacks.Add(new InventoryStack(ItemStackKey.Create(entry.ItemId, ""), entry.Count,
                        false, sourceStacks.Count));
                }
            }
            InventorySnapshot source;
            InventorySnapshot destination;
            try {
                source = InventorySnapshot.FromStacks(sourceStacks);
                destination = InventorySnapshot.FromStacks(BuildPartyStacks(party));
            }
            catch (ArgumentException exception) {
                error = "The inventory snapshots are inconsistent: " + exception.Message;
                return ItemTransferResult.Rejected;
            }
            if (!ItemTransfer.TryPlan(source, destination, key, count,
                out ItemTransferPlan? plan, out error) || plan == null) {
                return ItemTransferResult.Rejected;
            }
            EquipmentElement pair = BuildElement(key, item);
            ItemTransferResult result = ItemTransfer.Apply(plan,
                (side, pairKey) => side == ItemTransferSide.Source
                    ? CountIn(_outputStock, pairKey.ItemId)
                    : EquipmentPrototypeCampaignBehavior.Count(party.Party.ItemRoster, pair),
                (side, pairKey, delta) => {
                    if (side == ItemTransferSide.Source) {
                        ChangeIn(_outputStock, pairKey.ItemId, delta);
                    }
                    else {
                        party.Party.ItemRoster.AddToCounts(pair, delta);
                    }
                },
                out error);
            if (result == ItemTransferResult.Success) {
                _appliedCollectRequests.Add(requestId);
            }
            return result;
        }

        /// <summary>Checks that no mission, battle, encounter, or non-map screen is active.</summary>
        private static bool ScreenFree() {
            Game? game = Game.Current;
            MobileParty? party = MobileParty.MainParty;
            return game != null && party != null && Mission.Current == null && party.MapEvent == null
                && PlayerEncounter.Current == null && game.GameStateManager.ActiveState is MapState;
        }

        /// <summary>Checks the screen state while allowing the encounter of the smithy town itself.</summary>
        /// <returns>True when no blocking screen is active, or the active encounter belongs to the smithy town.</returns>
        /// <remarks>
        /// Entering a town through the map movement creates a <see cref="PlayerEncounter"/> that stays
        /// active while the town menu is open; that encounter belongs to the smithy town and must not
        /// block collecting its own output (2026-12-22 in-game run: EncounterActive:PlayerEncounter).
        /// </remarks>
        internal bool IsScreenFreeForCollect() {
            if (ScreenFree()) {
                return true;
            }
            PlayerEncounter? encounter = PlayerEncounter.Current;
            if (encounter == null) {
                return false;
            }
            string townId = TownId;
            Settlement? encounterSettlement = PlayerEncounter.EncounterSettlement;
            return townId.Length > 0 && encounterSettlement != null
                && string.Equals(encounterSettlement.StringId, townId, StringComparison.Ordinal);
        }

        /// <summary>Builds the party inventory stacks with lock state for the snapshot.</summary>
        private static List<InventoryStack> BuildPartyStacks(MobileParty party) {
            var stacks = new List<InventoryStack>();
            var locks = new HashSet<string>(StringComparer.Ordinal);
            Campaign? campaign = Campaign.Current;
            IViewDataTracker? tracker = campaign?.GetCampaignBehavior<IViewDataTracker>();
            if (tracker?.GetInventoryLocks() != null) {
                foreach (string lockId in tracker.GetInventoryLocks()) {
                    locks.Add(lockId);
                }
            }
            foreach (ItemRosterElement entry in party.Party.ItemRoster) {
                EquipmentElement element = entry.EquipmentElement;
                ItemObject? item = element.Item;
                if (item == null || entry.Amount <= 0) {
                    continue;
                }
                ItemModifier? modifier = element.ItemModifier;
                string modifierId = modifier != null && !string.IsNullOrEmpty(modifier.StringId)
                    && !string.Equals(modifier.StringId, "none", StringComparison.Ordinal)
                    ? modifier.StringId : "";
                ItemStackKey key = ItemStackKey.Create(item.StringId, modifierId);
                if (stacks.Exists(stack => stack.Key == key)) {
                    continue;
                }
                stacks.Add(new InventoryStack(key, entry.Amount, locks.Contains(item.StringId + modifierId),
                    stacks.Count));
            }
            return stacks;
        }

        /// <summary>Builds the live element of one exact key from the loaded item.</summary>
        private static EquipmentElement BuildElement(ItemStackKey key, ItemObject item) {
            if (key.ModifierId.Length == 0) {
                return new EquipmentElement(item);
            }
            Game? game = Game.Current;
            ItemModifier? modifier = game?.ObjectManager?.GetObject<ItemModifier>(key.ModifierId);
            return modifier != null ? new EquipmentElement(item, modifier) : new EquipmentElement(item);
        }

        /// <summary>Finds one loaded item by its stable string ID.</summary>
        private static ItemObject? FindItem(string itemId) {
            Game? game = Game.Current;
            return game?.ObjectManager != null ? game.ObjectManager.GetObject<ItemObject>(itemId) : null;
        }

        /// <summary>Describes the smithy town for the collection summary.</summary>
        /// <returns>The town string ID or the empty token.</returns>
        internal string DescribeTown() {
            return Display(_townId);
        }

        /// <summary>Checks whether one town is the active receiver of the chain.</summary>
        /// <param name="townId">The town string ID to check.</param>
        /// <returns>True when the smithy is active in this town and healthy.</returns>
        internal bool IsReceiverTown(string townId) {
            return IsActive && string.Equals(_townId, townId, StringComparison.Ordinal);
        }

        /// <summary>Starts one cycle after a successful delivery when the smithy is free.</summary>
        /// <returns>An empty string when the cycle started; otherwise the refusal reason.</returns>
        /// <remarks>
        /// Plan §14.4 step 8: a refused start leaves the delivered stock at the input; the
        /// hourly tick retries the start later, never a delivery rollback.
        /// </remarks>
        internal string StartCycleAfterDelivery() {
            if (!IsActive) {
                return "The smithy is not active.";
            }
            SmithyRecipe? recipe = ResolveStartRecipe();
            if (recipe == null) {
                return "No valid recipe to start.";
            }
            return _production.TryStart(recipe, CurrentDay(), _stockWorld, out string error) ? "" : error;
        }

        /// <summary>Copies the production service state into the persisted cycle fields.</summary>
        private void SyncCycleFields() {
            SmithyCycleSnapshot? snapshot = _production.Snapshot;
            _cycleId = _production.CycleId;
            _cycleActive = snapshot != null;
            _cycleRecipeId = snapshot?.RecipeId ?? "";
            _cycleStartDay = snapshot?.StartDay ?? 0;
            _cycleDurationDays = snapshot?.DurationDays ?? 0;
            _cycleInputs.Clear();
            _cycleOutputs.Clear();
            if (snapshot != null) {
                foreach (SmithyRecipeItem input in snapshot.Inputs) {
                    _cycleInputs.Add(new SmithyStockEntry(input.ItemId, input.Count));
                }
                foreach (SmithyRecipeItem output in snapshot.Outputs) {
                    _cycleOutputs.Add(new SmithyStockEntry(output.ItemId, output.Count));
                }
            }
        }

        /// <summary>Resolves the configured recipe for a new start from the bound set.</summary>
        /// <returns>The recipe, or null when the set is invalid or the ID is unknown.</returns>
        private SmithyRecipe? ResolveStartRecipe() {
            SmithyRecipeBinder.Result bound = GetRecipes();
            if (bound.Errors.Count > 0) {
                return null;
            }
            foreach (SmithyRecipe recipe in bound.Recipes) {
                if (string.Equals(recipe.RecipeId, _recipeId, StringComparison.Ordinal)) {
                    return recipe;
                }
            }
            return null;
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

        /// <summary>Reads the available count of one item in a stock list.</summary>
        private static int CountIn(List<SmithyStockEntry> stock, string itemId) {
            foreach (SmithyStockEntry entry in stock) {
                if (string.Equals(entry.ItemId, itemId, StringComparison.Ordinal)) {
                    return entry.Count;
                }
            }
            return 0;
        }

        /// <summary>Applies a signed delta to one stock list, removing exhausted entries.</summary>
        private static void ChangeIn(List<SmithyStockEntry> stock, string itemId, int delta) {
            foreach (SmithyStockEntry entry in stock) {
                if (string.Equals(entry.ItemId, itemId, StringComparison.Ordinal)) {
                    entry.Count += delta;
                    if (entry.Count <= 0) {
                        stock.Remove(entry);
                    }
                    return;
                }
            }
            if (delta > 0) {
                stock.Add(new SmithyStockEntry(itemId, delta));
            }
        }

        private readonly Queue<string> _trace = new();

        /// <summary>Enqueues one bounded diagnostic trace line.</summary>
        private void Trace(string message) {
            if (_trace.Count == 40) {
                _trace.Dequeue();
            }
            _trace.Enqueue(message);
        }

        /// <summary>Validates the whole setup without changing any state (plan §18 P6).</summary>
        /// <param name="townId">The requested town string ID.</param>
        /// <param name="recipeId">The requested recipe ID; empty selects the only bound recipe.</param>
        /// <returns>An empty string when the setup may apply; otherwise the refusal reasons.</returns>
        internal string ValidateSetup(string townId, string recipeId) {
            var reasons = new List<string>();
            if (_phase == SmithyPhase.Active) {
                bool sameTown = string.Equals(_townId, townId, StringComparison.Ordinal);
                bool sameRecipe = recipeId.Length == 0 || string.Equals(_recipeId, recipeId, StringComparison.Ordinal);
                if (sameTown && sameRecipe) {
                    return "";
                }
                reasons.Add("The smithy is already set up for '" + _townId + "' with recipe '" + _recipeId + "'.");
                return string.Join("; ", reasons);
            }
            if (!string.IsNullOrEmpty(_fault)) {
                reasons.Add("The smithy requires recovery: " + _fault);
                return string.Join("; ", reasons);
            }
            IndividualEquipmentCampaignBehavior? registry = GetRegistry();
            if (registry == null || !registry.IsProfileActive) {
                reasons.Add("The first-chain profile is not active.");
            }
            Town? town = FindTown(townId);
            if (town == null) {
                reasons.Add("The town '" + townId + "' is not loaded.");
            }
            else if (!town.IsTown) {
                reasons.Add("The smithy requires a real town, not a castle or village.");
            }
            else {
                foreach (Building building in town.Buildings) {
                    if (building != null && building.BuildingType != null
                        && building.BuildingType.StringId == SmithyBuildingTypes.SmithyTypeId) {
                        reasons.Add("The town already holds a smithy building.");
                        break;
                    }
                }
            }
            if (SmithyBuildingTypes.EnsureRegistered() == null) {
                reasons.Add("The smithy building type is unavailable.");
            }
            SmithyRecipe? recipe = ResolveRecipe(recipeId, out string recipeError);
            if (recipe == null) {
                reasons.Add(recipeError);
            }
            return string.Join("; ", reasons);
        }

        /// <summary>Applies a validated setup: adds the single building and publishes the phase.</summary>
        /// <param name="townId">The validated town string ID.</param>
        /// <param name="recipeId">The validated recipe ID; empty selects the only bound recipe.</param>
        /// <returns>An empty string on success; otherwise the failure reason.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the setup was not validated first.</exception>
        internal string ApplySetup(string townId, string recipeId) {
            string refusal = ValidateSetup(townId, recipeId);
            if (refusal.Length > 0) {
                return refusal;
            }
            if (_phase == SmithyPhase.Active) {
                return "";
            }
            Town? town = FindTown(townId);
            BuildingType? type = SmithyBuildingTypes.EnsureRegistered();
            SmithyRecipe? recipe = ResolveRecipe(recipeId, out _);
            if (town == null || type == null || recipe == null) {
                return "Setup lost a prerequisite between validation and application.";
            }
            Building? added = null;
            try {
                added = new Building(type, town, 0f, 1);
                town.Buildings.Add(added);
            }
            catch (Exception exception) {
                return "The building could not be added: " + exception.Message;
            }
            _phase = SmithyPhase.Active;
            Settlement? townSettlement = town.Settlement;
            if (townSettlement == null || string.IsNullOrEmpty(townSettlement.StringId)) {
                return "The town lost its settlement between validation and application.";
            }
            _townId = townSettlement.StringId;
            _recipeId = recipe.RecipeId;
            return "";
        }

        /// <summary>Reports the smithy state, the recipe binding, and any fault without changing data.</summary>
        /// <returns>A multi-line read-only report.</returns>
        internal string Describe() {
            var text = new StringBuilder($"schema={_schema}; phase={_phase}; town={Display(_townId)}; "
                + $"recipe={Display(_recipeId)}; cycleActive={_cycleActive}\n");
            if (!string.IsNullOrEmpty(_fault)) {
                text.AppendLine("SMITHY FAULT: " + _fault);
            }
            text.AppendLine("Recipe file: " + (_recipePath.Length > 0 ? _recipePath : "not read yet")
                + "; schema=" + Display(_recipeSchema));
            SmithyRecipeBinder.Result? binding = _recipeBinding;
            if (binding != null) {
                text.AppendLine("Bound recipes: " + binding.Recipes.Count + "; errors: " + binding.Errors.Count);
                foreach (string error in binding.Errors) {
                    text.AppendLine("  " + error);
                }
            }
            text.AppendLine("Input stock: " + DescribeStock(_inputStock));
            text.AppendLine("Output stock: " + DescribeStock(_outputStock));
            if (_cycleActive) {
                text.AppendLine($"Cycle '{_cycleRecipeId}': start={_cycleStartDay}, duration={_cycleDurationDays}, "
                    + "inputs=" + DescribeStock(_cycleInputs) + ", outputs=" + DescribeStock(_cycleOutputs));
            }
            text.AppendLine($"Production: cycleId={_cycleId}; running={_production.IsRunning}; "
                + $"recoveryRequired={_production.IsRecoveryRequired}");
            text.AppendLine(DescribeWorkshopFilter());
            foreach (string entry in _trace) {
                text.AppendLine(entry);
            }
            return text.ToString();
        }

        /// <summary>Reads and binds the module recipe XML once, caching the whole result.</summary>
        /// <returns>The bound recipe set; empty when the file or binding failed.</returns>
        /// <remarks>
        /// Plan §13.3: the file is found in the module directory, numbers parse independently of
        /// the OS culture, and only a whole validated set is published.
        /// </remarks>
        internal SmithyRecipeBinder.Result GetRecipes() {
            if (_recipeBinding != null) {
                return _recipeBinding;
            }
            _recipeBinding = BindRecipes(out _recipePath, out _recipeSchema);
            return _recipeBinding;
        }

        /// <summary>Reads the module file and runs both loader steps.</summary>
        /// <param name="path">The resolved file path for diagnostics.</param>
        /// <param name="schema">The declared schema version for diagnostics.</param>
        /// <returns>The bound result; errors on any failure.</returns>
        private static SmithyRecipeBinder.Result BindRecipes(out string path, out string schema) {
            path = "";
            schema = "";
            string fullPath;
            try {
                fullPath = Path.Combine(ModuleHelper.GetModuleFullPath(ModuleId), "ModuleData", RecipeFileName);
            }
            catch (Exception exception) {
                return new SmithyRecipeBinder.Result(Array.Empty<SmithyRecipe>(),
                    new List<string> { "The module directory is unavailable: " + exception.Message });
            }
            path = fullPath;
            if (!File.Exists(fullPath)) {
                return new SmithyRecipeBinder.Result(Array.Empty<SmithyRecipe>(),
                    new List<string> { "The recipe file was not found: " + fullPath });
            }
            string text;
            try {
                text = File.ReadAllText(fullPath);
            }
            catch (Exception exception) {
                return new SmithyRecipeBinder.Result(Array.Empty<SmithyRecipe>(),
                    new List<string> { "The recipe file could not be read: " + exception.Message });
            }
            SmithyRecipeParseResult parsed = SmithyRecipeParser.Parse(text);
            schema = parsed.SchemaVersion;
            SmithyRecipeBinder.Result bound = SmithyRecipeBinder.Bind(parsed, SmithyBuildingTypes.SmithyTypeId,
                ItemExists, FirstChainProfile.TestSwordItemId);
            return bound;
        }

        /// <summary>Resolves one recipe by ID from the bound set.</summary>
        /// <param name="recipeId">The requested recipe ID; empty selects the only recipe.</param>
        /// <param name="error">The structured refusal reason, empty on success.</param>
        /// <returns>The recipe, or null when it cannot be resolved.</returns>
        private SmithyRecipe? ResolveRecipe(string recipeId, out string error) {
            error = "";
            SmithyRecipeBinder.Result bound = GetRecipes();
            if (bound.Errors.Count > 0) {
                error = "The recipe set is invalid: " + string.Join("; ", bound.Errors);
                return null;
            }
            if (recipeId.Length == 0) {
                if (bound.Recipes.Count != 1) {
                    error = "An explicit recipeId is required; the file holds " + bound.Recipes.Count + " recipes.";
                    return null;
                }
                return bound.Recipes[0];
            }
            foreach (SmithyRecipe recipe in bound.Recipes) {
                if (string.Equals(recipe.RecipeId, recipeId, StringComparison.Ordinal)) {
                    return recipe;
                }
            }
            error = "The recipe '" + recipeId + "' is not in the bound set.";
            return null;
        }

        /// <summary>Finds one loaded town by its settlement string ID.</summary>
        /// <param name="townId">The settlement string ID, or empty.</param>
        /// <returns>The town, or null.</returns>
        /// <remarks>
        /// In 1.5.7 <c>Town</c> is a fief component whose own <c>StringId</c> is the component ID
        /// (for example <c>town_comp_B1</c>); commands and reports use the settlement ID
        /// (<c>town_B1</c>), so the match goes through <c>town.Settlement</c>.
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
        internal static Town? FindTownForSettlement(Settlement? settlement) {
            return FindTownBySettlement(settlement);
        }

        /// <summary>Finds the town fief whose settlement matches the reference.</summary>
        /// <param name="settlement">The settlement to resolve, or null.</param>
        /// <returns>The matching town, or null.</returns>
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

        private int _workshopFilterCount;
        private int _workshopFilterRemoved;

        /// <summary>Records one workshop filter event for the read-only report.</summary>
        /// <param name="workshop">The filtered workshop.</param>
        /// <param name="removed">The number of removed protected units.</param>
        /// <param name="incomeBefore">The income before the filter.</param>
        /// <param name="incomeAfter">The income after the filter.</param>
        internal void NoteWorkshopFilter(Workshop workshop, int removed, int incomeBefore, int incomeAfter) {
            _workshopFilterCount++;
            _workshopFilterRemoved += removed;
            Trace("Workshop filter: settlement '" + (workshop.Settlement != null ? workshop.Settlement.StringId ?? "?" : "?")
                + "' removed " + removed + " protected units; income " + incomeBefore + " -> " + incomeAfter + ".");
        }

        /// <summary>Records an overflow guard skip for the read-only report.</summary>
        /// <param name="workshop">The workshop whose filtered result overflowed.</param>
        internal void NoteWorkshopFilterOverflow(Workshop workshop) {
            Trace("Workshop filter overflow: settlement '"
                + (workshop.Settlement != null ? workshop.Settlement.StringId ?? "?" : "?")
                + "' kept the native results; the guard never breaks the cycle.");
        }

        /// <summary>Reports the workshop filter counters for the diagnostics report.</summary>
        /// <returns>The filter event and unit counts.</returns>
        internal string DescribeWorkshopFilter() {
            return $"workshopFilter: events={_workshopFilterCount}; removedUnits={_workshopFilterRemoved}";
        }

        /// <summary>Checks whether one item ID resolves in the loaded catalog.</summary>
        private static bool ItemExists(string itemId) {
            Game? game = Game.Current;
            MBObjectManager? manager = game?.ObjectManager;
            return manager != null && manager.GetObject<ItemObject>(itemId) != null;
        }

        /// <summary>Resolves the current campaign registry behavior.</summary>
        private static IndividualEquipmentCampaignBehavior? GetRegistry() {
            Campaign? campaign = Campaign.Current;
            return campaign != null ? campaign.GetCampaignBehavior<IndividualEquipmentCampaignBehavior>() : null;
        }

        /// <summary>Formats one stock list for diagnostics.</summary>
        private static string DescribeStock(IReadOnlyList<SmithyStockEntry> stock) {
            if (stock.Count == 0) {
                return "empty";
            }
            var text = new StringBuilder();
            foreach (SmithyStockEntry entry in stock) {
                if (text.Length > 0) {
                    text.Append(", ");
                }
                text.Append(entry.ItemId).Append('x').Append(entry.Count);
            }
            return text.ToString();
        }

        /// <summary>Displays an empty control string with the console's explicit token.</summary>
        private static string Display(string value) {
            return string.IsNullOrEmpty(value) ? "none" : value;
        }

        /// <summary>The stock world adapter binding the production service to the saved stocks.</summary>
        private sealed class SmithyStockWorldAdapter : ISmithyStockWorld {
            private readonly TownSmithyCampaignBehavior _owner;

            /// <summary>Creates the adapter for one behavior.</summary>
            /// <param name="owner">The owning behavior with its stock lists.</param>
            internal SmithyStockWorldAdapter(TownSmithyCampaignBehavior owner) {
                _owner = owner;
            }

            /// <inheritdoc/>
            public int ReadInput(string itemId) {
                return CountIn(_owner._inputStock, itemId);
            }

            /// <inheritdoc/>
            public int ReadOutput(string itemId) {
                return CountIn(_owner._outputStock, itemId);
            }

            /// <inheritdoc/>
            public void ChangeInput(string itemId, int delta) {
                ChangeIn(_owner._inputStock, itemId, delta);
            }

            /// <inheritdoc/>
            public void ChangeOutput(string itemId, int delta) {
                ChangeIn(_owner._outputStock, itemId, delta);
            }
        }
    }
}