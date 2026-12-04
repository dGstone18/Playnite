using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Tests.Database
{
    // Exclusion filter support (fork addition).
    [TestFixture]
    public class GameLibraryExclusionFilterTests
    {
        private TempDirectory TempDirectory { get; set; }
        private GameDatabase GameDatabase { get; set; }

        private Game GameNone { get; set; }
        private Game GameA { get; set; }
        private Game GameB { get; set; }
        private Game GameBoth { get; set; }

        private Guid action;
        private Guid strategy;
        private Guid steamSource;
        private Guid notPlayed;
        private readonly Guid SteamPluginId = Guid.NewGuid();

        [OneTimeSetUp]
        public void Init()
        {
            TempDirectory = TempDirectory.Create();
            GameDatabase = new TestGameDatabase(TempDirectory.TempPath);
            GameDatabase.OpenDatabase();
            action = GameDatabase.Genres.Add("Action").Id;
            strategy = GameDatabase.Genres.Add("Strategy").Id;
            steamSource = GameDatabase.Sources.Add("Steam").Id;
            notPlayed = GameDatabase.CompletionStatuses.Add("Not played").Id;

            GameNone = new Game("Game None")
            {
                ReleaseDate = null,
                Playtime = 0,
                UserScore = null,
                PluginId = Guid.Empty,
                SourceId = Guid.Empty,
                CompletionStatusId = Constants.MaxGuidVal
            };

            GameA = new Game("Game Alpha")
            {
                ReleaseDate = new ReleaseDate(2015, 12, 9),
                Playtime = 0,
                UserScore = 11,
                PluginId = SteamPluginId,
                SourceId = steamSource,
                CompletionStatusId = notPlayed,
                GenreIds = new List<Guid> { action }
            };

            GameB = new Game("Game Beta")
            {
                ReleaseDate = new ReleaseDate(2023, 3, 26),
                Playtime = 5 * 3600,
                UserScore = 51,
                GenreIds = new List<Guid> { strategy }
            };

            GameBoth = new Game("Game Both")
            {
                ReleaseDate = new ReleaseDate(2025, 8, 26),
                Playtime = 50 * 3600,
                UserScore = 100,
                GenreIds = new List<Guid> { action, strategy }
            };

            GameDatabase.Games.Add(new[] { GameNone, GameA, GameB, GameBoth });
        }

        [OneTimeTearDown]
        public void Cleanup()
        {
            GameDatabase.Dispose();
            TempDirectory.Dispose();
        }

        private void AssertFiltered(FilterSettings settings, params Game[] expected)
        {
            var filtered = GameDatabase.GetFilteredGames(settings, false).Select(a => a.Name).OrderBy(a => a).ToList();
            CollectionAssert.AreEqual(expected.Select(a => a.Name).OrderBy(a => a).ToList(), filtered);
        }

        private static IdItemFilterItemProperties Exclude(params Guid[] ids)
        {
            return new IdItemFilterItemProperties(new List<Guid>(), ids.ToList());
        }

        [Test]
        public void ExcludedValueHidesGameButKeepsGamesWithNoValue()
        {
            AssertFiltered(new FilterSettings { Genre = Exclude(strategy) }, GameNone, GameA);
        }

        [Test]
        public void ExcludeIgnoresAndFilteringStyle()
        {
            AssertFiltered(new FilterSettings { Genre = Exclude(strategy), UseAndFilteringStyle = true }, GameNone, GameA);
        }

        [Test]
        public void IncludeAndExcludeCombine()
        {
            var genre = new IdItemFilterItemProperties(new List<Guid> { action }, new List<Guid> { strategy });
            AssertFiltered(new FilterSettings { Genre = genre }, GameA);
        }

        [Test]
        public void ExcludeNoneHidesGamesWithoutValue()
        {
            AssertFiltered(new FilterSettings { Genre = Exclude(Guid.Empty) }, GameA, GameB, GameBoth);
        }

        [Test]
        public void ExcludeSingleValueFields()
        {
            AssertFiltered(new FilterSettings { Source = Exclude(steamSource) }, GameNone, GameB, GameBoth);
            AssertFiltered(new FilterSettings { Library = Exclude(SteamPluginId) }, GameNone, GameB, GameBoth);
            // Only GameA has a completion status. GameNone uses MaxGuid, which also means "None". #4406
            AssertFiltered(new FilterSettings { CompletionStatuses = Exclude(Guid.Empty) }, GameA);
            AssertFiltered(new FilterSettings { CompletionStatuses = Exclude(notPlayed) }, GameNone, GameB, GameBoth);
        }

        [Test]
        public void ExcludeEnumAndScoreFields()
        {
            AssertFiltered(new FilterSettings
            {
                PlayTime = new EnumFilterItemProperties(new List<int>(), new List<int> { (int)PlaytimeCategory.NotPlayed })
            }, GameB, GameBoth);

            AssertFiltered(new FilterSettings
            {
                UserScore = new EnumFilterItemProperties(new List<int>(), new List<int> { (int)ScoreGroup.None, (int)ScoreGroup.O1x })
            }, GameB, GameBoth);
        }

        [Test]
        public void ExcludeReleaseYear()
        {
            AssertFiltered(new FilterSettings
            {
                ReleaseYear = new StringFilterItemProperties(new List<string>(), new List<string> { "2015", FilterSettings.MissingFieldString })
            }, GameB, GameBoth);
        }

        [Test]
        public void ExcludeWithText()
        {
            AssertFiltered(new FilterSettings { Genre = new IdItemFilterItemProperties("-strat") }, GameNone, GameA);
            AssertFiltered(new FilterSettings { Genre = new IdItemFilterItemProperties("act, -strat") }, GameA);
            AssertFiltered(new FilterSettings { Genre = new IdItemFilterItemProperties("act, −strat") }, GameA);
            AssertFiltered(new FilterSettings { Source = new IdItemFilterItemProperties("-steam") }, GameNone, GameB, GameBoth);
        }

        [Test]
        public void ExcludeTextParsing()
        {
            var filter = new IdItemFilterItemProperties("rpg, -horror,  - vr , -");
            CollectionAssert.AreEqual(new[] { "rpg" }, filter.Texts);
            CollectionAssert.AreEqual(new[] { "horror", "vr" }, filter.ExcludeTexts);
        }

        [Test]
        public void ExcludeOnlyFilterIsSet()
        {
            Assert.IsTrue(Exclude(strategy).IsSet);
            Assert.IsTrue(new EnumFilterItemProperties(null, new List<int> { 1 }).IsSet);
            Assert.IsTrue(new StringFilterItemProperties(null, new List<string> { "2015" }).IsSet);
            Assert.IsTrue(new FilterSettings { Genre = Exclude(strategy) }.IsActive);
        }

        [Test]
        public void ExcludesSurvivePresetRoundTrip()
        {
            var settings = new FilterSettings
            {
                Genre = new IdItemFilterItemProperties(new List<Guid> { action }, new List<Guid> { strategy }),
                Library = Exclude(SteamPluginId),
                PlayTime = new EnumFilterItemProperties(new List<int>(), new List<int> { 1 }),
                ReleaseYear = new StringFilterItemProperties(new List<string>(), new List<string> { "2015" })
            };

            var preset = settings.AsPresetSettings();
            CollectionAssert.AreEqual(new[] { strategy }, preset.Genre.ExcludeIds);
            CollectionAssert.AreEqual(new[] { SteamPluginId }, preset.Library.ExcludeIds);
            CollectionAssert.AreEqual(new[] { 1 }, preset.PlayTime.ExcludeValues);
            CollectionAssert.AreEqual(new[] { "2015" }, preset.ReleaseYear.ExcludeValues);

            var restored = FilterSettings.FromSdkFilterSettings(preset);
            Assert.IsTrue(restored.Genre.Equals(settings.Genre));
            CollectionAssert.AreEqual(new[] { SteamPluginId }, restored.Library.ExcludeIds);
            CollectionAssert.AreEqual(new[] { 1 }, restored.PlayTime.ExcludeValues);
            CollectionAssert.AreEqual(new[] { "2015" }, restored.ReleaseYear.ExcludeValues);

            var applied = new FilterSettings();
            applied.ApplyFilter(preset);
            CollectionAssert.AreEqual(new[] { strategy }, applied.Genre.ExcludeIds);

            // Applying a preset without excludes clears them.
            applied.ApplyFilter(new FilterSettings { Genre = new IdItemFilterItemProperties(action) }.AsPresetSettings());
            Assert.IsNull(applied.Genre.ExcludeIds);
        }

        [Test]
        public void ExcludesSurviveSettingsSerialization()
        {
            var settings = new FilterSettings { Genre = Exclude(strategy) };
            var json = Serialization.ToJson(settings);
            var restored = Serialization.FromJson<FilterSettings>(json);
            CollectionAssert.AreEqual(new[] { strategy }, restored.Genre.ExcludeIds);
        }
    }
}
