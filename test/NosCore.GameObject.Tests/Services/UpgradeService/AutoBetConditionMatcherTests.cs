using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NosCore.Data.Dto;
using NosCore.GameObject.Services.UpgradeService;

namespace NosCore.GameObject.Tests.Services.UpgradeService
{
    [TestClass]
    public class AutoBetConditionMatcherTests
    {
        [TestMethod]
        public void AnEmptyPageIsNeverMet()
        {
            var page = new AutoBetPage();
            Assert.IsFalse(AutoBetConditionMatcher.PageMet(page, [Option(3, 1, 20)]));
        }

        [TestMethod]
        public void UnmatchedPageOneAndEmptyLaterPagesAreNotAMatch()
        {
            var state = new AutoBetSessionState();
            state.Pages[0].MinMatchCount = 3;
            state.Pages[0].Rows[0].Type = 1;
            state.Pages[0].Rows[0].Level = 3;
            state.Pages[0].Rows[1].Type = 2;
            state.Pages[0].Rows[1].Level = 4;
            state.Pages[0].Rows[1].MinValue = 30;
            state.Pages[0].Rows[2].Type = 34;
            state.Pages[0].Rows[2].Level = 12;
            state.Pages[0].Rows[2].MinValue = 40;

            var options = new List<EquipmentOptionDto> { Option(1, 16, 57), Option(9, 35, 11) };
            Assert.AreEqual(0, AutoBetConditionMatcher.FirstMatchedPage(state, options));
            Assert.IsFalse(AutoBetConditionMatcher.AnyPageMet(state, options));
        }

        [TestMethod]
        public void AllFilledRowsMustMatchWhenMinMatchCountIsUnset()
        {
            var page = new AutoBetPage();
            page.Rows[0].Type = 1;
            page.Rows[0].Level = 3;
            page.Rows[0].MinValue = 10;
            page.Rows[1].Type = 2;

            Assert.IsFalse(AutoBetConditionMatcher.PageMet(page, [Option(3, 1, 12)]));
            Assert.IsTrue(AutoBetConditionMatcher.PageMet(page, [Option(3, 1, 12), Option(1, 2, 4)]));
        }

        [TestMethod]
        public void APageCanStopWhenEnoughRowsMatch()
        {
            var page = new AutoBetPage { MinMatchCount = 1 };
            page.Rows[0].Type = 1;
            page.Rows[1].Type = 2;

            Assert.IsTrue(AutoBetConditionMatcher.PageMet(page, [Option(2, 2, 8)]));
        }

        [TestMethod]
        public void AnyPageMetStopsTheChain()
        {
            var state = new AutoBetSessionState();
            state.Pages[0].Rows[0].Type = 9;
            state.Pages[1].Rows[0].Type = 1;
            state.Pages[1].Rows[0].Level = 4;
            state.Pages[1].Rows[0].MinValue = 15;

            Assert.IsTrue(AutoBetConditionMatcher.AnyPageMet(state, [Option(4, 1, 18)]));
        }

        [TestMethod]
        public void LevelTypeAndMinimumValueMustAllMatch()
        {
            var row = new AutoBetCondition { Level = 3, Type = 1, MinValue = 10 };
            Assert.IsFalse(AutoBetConditionMatcher.Matches(Option(2, 1, 20), row));
            Assert.IsFalse(AutoBetConditionMatcher.Matches(Option(3, 2, 20), row));
            Assert.IsFalse(AutoBetConditionMatcher.Matches(Option(3, 1, 9), row));
            Assert.IsTrue(AutoBetConditionMatcher.Matches(Option(3, 1, 10), row));
        }

        [TestMethod]
        public void ANegativeMinimumMeansAnyValue()
        {
            var row = new AutoBetCondition { Level = 3, Type = 1, MinValue = -1 };
            Assert.IsTrue(AutoBetConditionMatcher.Matches(Option(3, 1, 1), row));
            Assert.IsFalse(AutoBetConditionMatcher.Matches(Option(2, 1, 99), row));
        }

        [TestMethod]
        public void TwoRequiredHitsAreNotMetByOneMatchingRow()
        {
            var page = new AutoBetPage { MinMatchCount = 2 };
            page.Rows[0].Type = 1;
            page.Rows[0].Level = 3;
            page.Rows[0].MinValue = 10;
            page.Rows[1].Type = 2;
            page.Rows[1].Level = 3;
            page.Rows[1].MinValue = 10;

            Assert.AreEqual(1, AutoBetConditionMatcher.CountHits(page, [Option(3, 1, 12)]));
            Assert.IsFalse(AutoBetConditionMatcher.PageMet(page, [Option(3, 1, 12)]));
            Assert.IsTrue(AutoBetConditionMatcher.PageMet(page, [Option(3, 1, 12), Option(3, 2, 11)]));
        }

        [TestMethod]
        public void MatchedSlotsListsOptionsThatSatisfyAMetPage()
        {
            var state = new AutoBetSessionState();
            state.Pages[0].Rows[0].Type = 1;
            state.Pages[0].Rows[0].Level = 3;
            state.Pages[0].Rows[0].MinValue = 10;

            var options = new List<EquipmentOptionDto> { Option(3, 1, 12), Option(1, 2, 4) };
            Assert.AreEqual("1,0,0,0,0", AutoBetConditionMatcher.PageFlags(state, options));
            Assert.AreEqual("1", AutoBetConditionMatcher.MatchedSlots(state, options));
        }

        [TestMethod]
        public void OneGearOptionCannotSatisfyTwoRows()
        {
            var page = new AutoBetPage();
            page.Rows[0].Type = 1;
            page.Rows[1].Type = 1;

            Assert.IsFalse(AutoBetConditionMatcher.PageMet(page, [Option(1, 1, 5)]));
        }

        private static EquipmentOptionDto Option(byte level, byte type, int value) => new()
        {
            Level = level,
            Type = type,
            Value = value,
        };
    }
}
