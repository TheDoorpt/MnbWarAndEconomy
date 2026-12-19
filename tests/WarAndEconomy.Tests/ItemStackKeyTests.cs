using System;
using System.Collections.Generic;
using WarAndEconomy.Items;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Verifies the exact item/modifier key semantics used by the first economic chain.</summary>
    public class ItemStackKeyTests {
        /// <summary>A null or "none" modifier is normalized to the empty string.</summary>
        [Theory]
        [InlineData(null, "")]
        [InlineData("none", "")]
        [InlineData("", "")]
        [InlineData("well_crafted", "well_crafted")]
        public void Create_NormalizesMissingModifier(string? modifier, string expected) {
            ItemStackKey key = ItemStackKey.Create("iron", modifier);
            Assert.Equal(expected, key.ModifierId);
            Assert.Equal("iron", key.ItemId);
        }

        /// <summary>The lock string concatenates item and raw modifier for ordinal lock comparison.</summary>
        [Fact]
        public void ToLockString_ConcatenatesBothComponents() {
            ItemStackKey key = ItemStackKey.Create("simple_sabre_sword_t2", "beaten");
            Assert.Equal("simple_sabre_sword_t2beaten", key.ToLockString());
        }

        /// <summary>Different modifiers of the same base item are different keys.</summary>
        [Fact]
        public void Equality_DistinguishesModifiers() {
            ItemStackKey plain = ItemStackKey.Create("sword", "");
            ItemStackKey modified = ItemStackKey.Create("sword", "destruction");
            Assert.NotEqual(plain, modified);
            Assert.Equal(plain, ItemStackKey.Create("sword", null));
        }
    }
}
