using WarAndEconomy.Economy.FirstChain;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure pre-write validation of the smithy output collection.</summary>
    public class SmithyCollectRulesTests {
        /// <summary>All preconditions pass with a positive in-range count.</summary>
        [Fact]
        public void Validate_AllGood_Passes() {
            Assert.Equal("", SmithyCollectRules.Validate(true, true, true, true, 3, 2));
        }

        /// <summary>An inactive smithy refuses before any other check matters.</summary>
        [Fact]
        public void Validate_InactiveSmithy_Refuses() {
            Assert.Contains("not active", SmithyCollectRules.Validate(false, true, true, true, 3, 1));
        }

        /// <summary>The player must be physically in the smithy town.</summary>
        [Fact]
        public void Validate_NotInTown_Refuses() {
            Assert.Contains("physically", SmithyCollectRules.Validate(true, false, true, true, 3, 1));
        }

        /// <summary>A foreign town refuses the collection.</summary>
        [Fact]
        public void Validate_ForeignTown_Refuses() {
            Assert.Contains("not owned", SmithyCollectRules.Validate(true, true, false, true, 3, 1));
        }

        /// <summary>An open temporary-inventory screen refuses the collection.</summary>
        [Fact]
        public void Validate_ScreenBusy_Refuses() {
            Assert.Contains("screen", SmithyCollectRules.Validate(true, true, true, false, 3, 1));
        }

        /// <summary>A non-positive or oversized count refuses before the first change.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(4)]
        public void Validate_BadCount_Refuses(int count) {
            string reason = SmithyCollectRules.Validate(true, true, true, true, 3, count);
            Assert.NotEqual("", reason);
        }
    }
}