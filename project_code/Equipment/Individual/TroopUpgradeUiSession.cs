using System;
using System.Collections.Generic;

namespace WarAndEconomy.Equipment.Individual {
    /// <summary>The steps of the minimal upgrade UI session.</summary>
    internal enum TroopUpgradeUiStep {
        /// <summary>The single supported target is shown first.</summary>
        Target,

        /// <summary>The list of available battle variants with the maximum feasible count.</summary>
        Variant,

        /// <summary>The quantity choice from 1 to the maximum.</summary>
        Quantity,

        /// <summary>The final summary with the explicit confirm and cancel buttons.</summary>
        Summary
    }

    /// <summary>The pure state machine of one upgrade UI session.</summary>
    /// <remarks>
    /// Plan §11.1: the session binds a campaign/profile ID, a window number, the step, the
    /// selected variant, the quantity, and the current preview. Closing, changing town, or
    /// loading invalidates it; a handler accepts only the current window-and-step pair, so a
    /// stale callback can never apply an operation (U28). The machine never touches the
    /// campaign; the game glue drives it and renders its state.
    /// </remarks>
    internal sealed class TroopUpgradeUiSession {
        private readonly string _campaignId;
        private readonly string _profileId;
        private int _windowNumber;
        private TroopUpgradeUiStep _step = TroopUpgradeUiStep.Target;
        private string? _selectedVariantSignature;
        private int _quantity = 1;
        private int _maxQuantity;
        private bool _closed;

        /// <summary>Creates one open session for a campaign and profile.</summary>
        /// <param name="campaignId">The control campaign identity string.</param>
        /// <param name="profileId">The activated profile ID.</param>
        /// <param name="windowNumber">The initial window number; must be positive.</param>
        /// <exception cref="ArgumentException">Thrown for missing IDs or a non-positive window number.</exception>
        internal TroopUpgradeUiSession(string campaignId, string profileId, int windowNumber) {
            if (string.IsNullOrWhiteSpace(campaignId)) {
                throw new ArgumentException("The campaign ID must not be empty.", nameof(campaignId));
            }
            if (string.IsNullOrWhiteSpace(profileId)) {
                throw new ArgumentException("The profile ID must not be empty.", nameof(profileId));
            }
            if (windowNumber < 1) {
                throw new ArgumentException("The window number must be positive.", nameof(windowNumber));
            }
            _campaignId = campaignId;
            _profileId = profileId;
            _windowNumber = windowNumber;
        }

        /// <summary>The control campaign identity of the session.</summary>
        internal string CampaignId => _campaignId;

        /// <summary>The activated profile ID of the session.</summary>
        internal string ProfileId => _profileId;

        /// <summary>The current window number; it changes when the session is re-shown.</summary>
        internal int WindowNumber => _windowNumber;

        /// <summary>The current step.</summary>
        internal TroopUpgradeUiStep Step => _step;

        /// <summary>The selected variant signature, or null before the variant step is confirmed.</summary>
        internal string? SelectedVariantSignature => _selectedVariantSignature;

        /// <summary>The currently chosen quantity.</summary>
        internal int Quantity => _quantity;

        /// <summary>The maximum feasible quantity shown on the variant step.</summary>
        internal int MaxQuantity => _maxQuantity;

        /// <summary>Whether the session was closed, invalidated, or completed.</summary>
        internal bool IsClosed => _closed;

        /// <summary>Moves from the target step to the variant list.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <param name="maxQuantity">The maximum feasible count for the selected target.</param>
        /// <returns>True when the transition was accepted.</returns>
        internal bool AcceptTarget(int windowNumber, TroopUpgradeUiStep step, int maxQuantity) {
            if (!Matches(windowNumber, TroopUpgradeUiStep.Target)) {
                return false;
            }
            if (maxQuantity < 0) {
                return false;
            }
            _maxQuantity = maxQuantity;
            _quantity = 1;
            _selectedVariantSignature = null;
            _step = TroopUpgradeUiStep.Variant;
            return true;
        }

        /// <summary>Selects one variant from the list and moves to the quantity step.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <param name="signature">The selected variant signature.</param>
        /// <param name="maxQuantity">The maximum feasible count for this variant.</param>
        /// <returns>True when the selection was accepted.</returns>
        internal bool AcceptVariant(int windowNumber, TroopUpgradeUiStep step, string signature, int maxQuantity) {
            if (!Matches(windowNumber, TroopUpgradeUiStep.Variant) || string.IsNullOrWhiteSpace(signature)) {
                return false;
            }
            if (maxQuantity < 0) {
                return false;
            }
            _selectedVariantSignature = signature;
            _maxQuantity = maxQuantity;
            _quantity = 1;
            _step = TroopUpgradeUiStep.Quantity;
            return true;
        }

        /// <summary>Chooses the quantity and moves to the summary step.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <param name="quantity">The requested quantity; clamped into 1..maxQuantity.</param>
        /// <returns>True when the quantity step was accepted.</returns>
        internal bool AcceptQuantity(int windowNumber, TroopUpgradeUiStep step, int quantity) {
            if (!Matches(windowNumber, TroopUpgradeUiStep.Quantity)) {
                return false;
            }
            if (quantity < 1) {
                quantity = 1;
            }
            if (_maxQuantity > 0 && quantity > _maxQuantity) {
                quantity = _maxQuantity;
            }
            _quantity = quantity;
            _step = TroopUpgradeUiStep.Summary;
            return true;
        }

        /// <summary>Goes back from the quantity step to the variant list, resetting quantity and plan.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <returns>True when the back transition was accepted.</returns>
        /// <remarks>
        /// Plan §11.1: going back resets the quantity and the current plan; the selected variant
        /// is re-confirmed explicitly, never carried into a silent commit.
        /// </remarks>
        internal bool AcceptQuantityBack(int windowNumber, TroopUpgradeUiStep step) {
            if (!Matches(windowNumber, TroopUpgradeUiStep.Quantity)) {
                return false;
            }
            _step = TroopUpgradeUiStep.Variant;
            _quantity = 1;
            _selectedVariantSignature = null;
            return true;
        }

        /// <summary>Goes back from the summary to the variant list, resetting quantity and plan.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <returns>True when the back transition was accepted.</returns>
        /// <remarks>
        /// Plan §11.1: going back resets the quantity and the current plan; the selected variant
        /// is re-confirmed explicitly, never carried into a silent commit.
        /// </remarks>
        internal bool AcceptBack(int windowNumber, TroopUpgradeUiStep step) {
            if (!Matches(windowNumber, TroopUpgradeUiStep.Summary)) {
                return false;
            }
            _step = TroopUpgradeUiStep.Variant;
            _quantity = 1;
            _selectedVariantSignature = null;
            return true;
        }

        /// <summary>Checks whether the confirm button may run for the current window and step.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <returns>True only for the current summary step of an open session with a full selection.</returns>
        internal bool CanConfirm(int windowNumber, TroopUpgradeUiStep step) {
            return Matches(windowNumber, TroopUpgradeUiStep.Summary)
                && !string.IsNullOrWhiteSpace(_selectedVariantSignature);
        }

        /// <summary>Marks the session completed after a successful or refused commit.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <returns>True when the completion was accepted.</returns>
        internal bool AcceptConfirm(int windowNumber, TroopUpgradeUiStep step) {
            if (!CanConfirm(windowNumber, step)) {
                return false;
            }
            _closed = true;
            return true;
        }

        /// <summary>Closes or invalidates the session; later callbacks are rejected.</summary>
        /// <remarks>
        /// Closing, a town change, and a campaign load all call this; the session identity is
        /// never reused, so a stale handler can never re-open it with an old window number.
        /// </remarks>
        internal void Close() {
            _closed = true;
        }

        /// <summary>Checks the current window-and-step pair against an incoming handler call.</summary>
        /// <param name="windowNumber">The window number the handler received.</param>
        /// <param name="step">The step the handler received.</param>
        /// <returns>True only for an open session with the exact current pair.</returns>
        private bool Matches(int windowNumber, TroopUpgradeUiStep step) {
            return !_closed && windowNumber == _windowNumber && step == _step;
        }
    }

    /// <summary>The registry of open upgrade UI sessions with one active session per campaign.</summary>
    /// <remarks>
    /// The registry is non-persistent: a campaign load clears it (plan §6.6 step 1), and a
    /// re-open replaces the previous session so an old window can never confirm twice.
    /// </remarks>
    internal sealed class TroopUpgradeUiSessionRegistry {
        private TroopUpgradeUiSession? _session;
        private int _nextWindowNumber = 1;

        /// <summary>Opens a new session, invalidating any previous one.</summary>
        /// <param name="campaignId">The control campaign identity string.</param>
        /// <param name="profileId">The activated profile ID.</param>
        /// <returns>The new open session with a fresh window number.</returns>
        internal TroopUpgradeUiSession Open(string campaignId, string profileId) {
            Close();
            TroopUpgradeUiSession session = new(campaignId, profileId, _nextWindowNumber);
            _nextWindowNumber++;
            _session = session;
            return session;
        }

        /// <summary>Returns the current session, or null when none is open.</summary>
        internal TroopUpgradeUiSession? Current => _session;

        /// <summary>Closes the current session; safe to call repeatedly.</summary>
        internal void Close() {
            if (_session != null) {
                _session.Close();
                _session = null;
            }
        }

        /// <summary>Clears the registry after a campaign load without touching other state.</summary>
        internal void Reset() {
            _session = null;
            _nextWindowNumber = 1;
        }
    }
}
