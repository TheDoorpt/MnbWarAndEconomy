using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using TaleWorlds.CampaignSystem;

namespace WarAndEconomy.Tests {
    /// <summary>Implements the documented managed IDataStore contract over a plain dictionary.</summary>
    /// <remarks>
    /// The store reproduces only the public read/write behavior of the game datastore: a missing
    /// key returns false on load, and stored values keep their runtime type. It does not exercise
    /// the native serializer or type registration.
    /// </remarks>
    internal sealed class MemoryDataStore : IDataStore {
        private readonly Dictionary<string, object?> _values;

        /// <summary>Creates a saving or loading datastore over the supplied values.</summary>
        /// <param name="values">The dictionary used as the backing record.</param>
        /// <param name="saving">True when storing, false when loading.</param>
        internal MemoryDataStore(Dictionary<string, object?> values, bool saving) {
            _values = values;
            IsSaving = saving;
        }

        /// <summary>True when the store is writing.</summary>
        public bool IsSaving { get; }

        /// <summary>True when the store is reading.</summary>
        public bool IsLoading => !IsSaving;

        /// <summary>Reads and writes fields with the same missing-key behavior as the game's datastore.</summary>
        /// <typeparam name="T">The field type.</typeparam>
        /// <param name="key">The record key.</param>
        /// <param name="data">The field value.</param>
        /// <returns>False on load when the key is absent; true otherwise.</returns>
        public bool SyncData<T>(string key, [MaybeNull] ref T data) {
            if (IsSaving) {
                _values.Add(key, data);
                return true;
            }
            if (!_values.TryGetValue(key, out object? value)) {
                return false;
            }
            if (value is T typed) {
                data = typed;
            }
            else if (value == null && default(T) == null) {
                data = default;
            }
            else {
                throw new InvalidOperationException("Stored field type does not match " + key);
            }
            return true;
        }
    }
}
