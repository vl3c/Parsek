using System;
using System.Collections.Generic;
using System.IO;
using KSP.UI.Screens.Settings.Controls;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Parsek menus key: the press decision, the binding store in Parsek's settings
    /// file, and the stock Settings > Input row added by <see cref="StockInputSettingsPatches"/>.
    /// </summary>
    [Collection("Sequential")]
    public class ParsekToggleKeyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> tempDirs = new List<string>();

        public ParsekToggleKeyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekSettingsPersistence.ResetForTesting();
            ParsekKeyBindings.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekKeyBindings.ResetForTesting();
            ParsekSettingsPersistence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            foreach (string dir in tempDirs)
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        private string NewTempSettingsPath()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-togglekey-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            tempDirs.Add(dir);
            return Path.Combine(dir, "settings.cfg");
        }

        private static KeyBinding Binding(KeyCode primary, KeyCode secondary = KeyCode.None)
            => new KeyBinding(primary, secondary);

        // ---- the press decision ----

        [Fact]
        public void Decide_NoPress_IsNone()
        {
            Assert.Equal(ToggleKeyOutcome.None,
                ParsekToggleKeyInput.Decide(false, true, true, true, true, true, true));
        }

        [Fact]
        public void Decide_PlainPress_Toggles()
        {
            Assert.Equal(ToggleKeyOutcome.Toggle,
                ParsekToggleKeyInput.Decide(true, true, false, false, false, false, false));
        }

        [Fact]
        public void Decide_NoToolbar_Skips()
        {
            Assert.Equal(ToggleKeyOutcome.SkipNoToolbar,
                ParsekToggleKeyInput.Decide(true, false, false, false, false, false, false));
        }

        [Fact]
        public void Decide_TextFieldFocused_SkipsBeforeEverythingElse()
        {
            Assert.Equal(ToggleKeyOutcome.SkipTextField,
                ParsekToggleKeyInput.Decide(true, true, true, true, true, true, true));
        }

        [Fact]
        public void Decide_PauseMenuOpen_Skips()
        {
            Assert.Equal(ToggleKeyOutcome.SkipPauseMenu,
                ParsekToggleKeyInput.Decide(true, true, false, true, false, false, false));
        }

        [Fact]
        public void Decide_UiHiddenByF2_Skips()
        {
            Assert.Equal(ToggleKeyOutcome.SkipUiHidden,
                ParsekToggleKeyInput.Decide(true, true, false, false, true, false, false));
        }

        [Fact]
        public void Decide_EvaKerbalWithParachuteKey_StockWins()
        {
            Assert.Equal(ToggleKeyOutcome.SkipEvaParachute,
                ParsekToggleKeyInput.Decide(true, true, false, false, false, true, true));
        }

        [Fact]
        public void Decide_EvaKerbalWithOtherKey_Toggles()
        {
            Assert.Equal(ToggleKeyOutcome.Toggle,
                ParsekToggleKeyInput.Decide(true, true, false, false, false, true, false));
        }

        [Fact]
        public void Decide_ParachuteKeyWithoutEva_Toggles()
        {
            Assert.Equal(ToggleKeyOutcome.Toggle,
                ParsekToggleKeyInput.Decide(true, true, false, false, false, false, true));
        }

        [Fact]
        public void Decide_KeyOfAModForTheKerbal_ModWins()
        {
            Assert.Equal(ToggleKeyOutcome.SkipModKey,
                ParsekToggleKeyInput.Decide(true, true, false, false, false, true, false, true));
            Assert.Equal(ToggleKeyOutcome.SkipModKey,
                ParsekToggleKeyInput.Decide(true, true, false, false, false, false, false, true));
        }

        [Fact]
        public void HasKey_MatchesEitherSide_NeverNone()
        {
            Assert.True(ParsekKeyBindings.HasKey(Binding(KeyCode.Y), KeyCode.Y));
            Assert.True(ParsekKeyBindings.HasKey(Binding(KeyCode.K, KeyCode.Y), KeyCode.Y));
            Assert.False(ParsekKeyBindings.HasKey(Binding(KeyCode.K), KeyCode.Y));
            Assert.False(ParsekKeyBindings.HasKey(Binding(KeyCode.Y), KeyCode.None));
            Assert.False(ParsekKeyBindings.HasKey(null, KeyCode.Y));
        }

        // ---- the binding ----

        [Fact]
        public void Default_IsY_WithNoSecondary()
        {
            KeyBinding b = ParsekKeyBindings.CreateDefault();
            Assert.Equal(KeyCode.Y, b.primary.code);
            Assert.True(b.secondary.isNone);
            Assert.Equal("Y/None", ParsekKeyBindings.Describe(b));
        }

        [Fact]
        public void IsBound_FalseOnlyWhenBothSidesAreNone()
        {
            Assert.True(ParsekKeyBindings.IsBound(Binding(KeyCode.P)));
            Assert.True(ParsekKeyBindings.IsBound(Binding(KeyCode.None, KeyCode.K)));
            Assert.False(ParsekKeyBindings.IsBound(Binding(KeyCode.None)));
            Assert.False(ParsekKeyBindings.IsBound(null));
        }

        [Fact]
        public void SharesKey_MatchesEitherSideAgainstEitherSide()
        {
            KeyBinding parachute = new KeyBinding(KeyCode.P, ControlTypes.EVA_INPUT);
            Assert.True(ParsekKeyBindings.SharesKey(Binding(KeyCode.P), parachute));
            Assert.True(ParsekKeyBindings.SharesKey(Binding(KeyCode.Y, KeyCode.P), parachute));
            Assert.True(ParsekKeyBindings.SharesKey(Binding(KeyCode.Y), Binding(KeyCode.None, KeyCode.Y)));
            Assert.False(ParsekKeyBindings.SharesKey(Binding(KeyCode.Y), parachute));
        }

        [Fact]
        public void SharesKey_UnboundSidesNeverMatch()
        {
            Assert.False(ParsekKeyBindings.SharesKey(Binding(KeyCode.None), Binding(KeyCode.None)));
            Assert.False(ParsekKeyBindings.SharesKey(Binding(KeyCode.P), null));
        }

        [Theory]
        [InlineData(false, null, null, "Y", "None", false)]   // default, never stored: nothing written
        [InlineData(false, null, null, "K", "None", true)]    // first change: written
        [InlineData(false, null, null, "Y", "K", true)]       // a secondary added: written
        [InlineData(true, "K", "None", "K", "None", false)]   // unchanged: nothing written
        [InlineData(true, "K", "None", "Y", "None", true)]    // back to default after a change: written
        public void ShouldStore_WritesOnlyAChange(bool stored, string sp, string ss, string p, string s, bool expected)
        {
            Assert.Equal(expected, ParsekKeyBindings.ShouldStore(stored, sp, ss, p, s));
        }

        [Fact]
        public void NormalizeKeyText_EmptyReadsAsNone()
        {
            Assert.Equal("None", ParsekSettingsPersistence.NormalizeKeyText(null));
            Assert.Equal("None", ParsekSettingsPersistence.NormalizeKeyText(""));
            Assert.Equal("P", ParsekSettingsPersistence.NormalizeKeyText(" P "));
        }

        // ---- the store ----

        [Fact]
        public void Persist_DefaultNeverBound_WritesNothing()
        {
            string path = NewTempSettingsPath();
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(path);

            ParsekKeyBindings.Persist("test");

            Assert.False(File.Exists(path));
            Assert.False(ParsekSettingsPersistence.TryGetStoredToggleMenusKey(out _, out _));
        }

        [Fact]
        public void Persist_ChangedKey_RoundTripsThroughTheFile()
        {
            string path = NewTempSettingsPath();
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(path);
            ParsekKeyBindings.EnsureLoaded();
            ParsekKeyBindings.TOGGLE_MENUS = Binding(KeyCode.K, KeyCode.F8);

            ParsekKeyBindings.Persist("test");

            Assert.True(File.Exists(path));
            Assert.Contains(logLines, l => l.Contains("[ToggleKey]") && l.Contains("Parsek menus key saved: K/F8"));

            // A new session reads it back.
            ParsekSettingsPersistence.ForgetLoadedStateForTesting();
            ParsekKeyBindings.ResetForTesting();
            KeyBinding loaded = ParsekKeyBindings.Current;
            Assert.Equal(KeyCode.K, loaded.primary.code);
            Assert.Equal(KeyCode.F8, loaded.secondary.code);
            Assert.Contains(logLines, l => l.Contains("[ToggleKey]") && l.Contains("Parsek menus key loaded: K/F8"));
        }

        [Fact]
        public void Persist_UnboundKey_IsKeptUnbound()
        {
            string path = NewTempSettingsPath();
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(path);
            ParsekKeyBindings.EnsureLoaded();
            ParsekKeyBindings.TOGGLE_MENUS = Binding(KeyCode.None);

            ParsekKeyBindings.Persist("test");

            ParsekSettingsPersistence.ForgetLoadedStateForTesting();
            ParsekKeyBindings.ResetForTesting();
            Assert.False(ParsekKeyBindings.IsBound(ParsekKeyBindings.Current));
        }

        [Fact]
        public void ResetToDefault_ThenPersist_StoresY()
        {
            string path = NewTempSettingsPath();
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(path);
            ParsekKeyBindings.EnsureLoaded();
            ParsekKeyBindings.TOGGLE_MENUS = Binding(KeyCode.K);
            ParsekKeyBindings.Persist("test");

            ParsekKeyBindings.ResetToDefault("test-reset");
            ParsekKeyBindings.Persist("test");

            Assert.True(ParsekSettingsPersistence.TryGetStoredToggleMenusKey(out string p, out string s));
            Assert.Equal("Y", p);
            Assert.Equal("None", s);
            Assert.Contains(logLines, l => l.Contains("[ToggleKey]") && l.Contains("reset to the default Y"));
        }

        [Fact]
        public void StoredKey_IsNotAParsekFootprint()
        {
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(NewTempSettingsPath());
            ParsekSettingsPersistence.RecordToggleMenusKey("Y", "None");

            Assert.False(ParsekSettingsPersistence.HasAnyStoredValue());
        }

        // ---- the stock Settings row ----

        private static SettingsInput.InputSettings StockLikeTree()
        {
            SettingsInput.InputSetting Row(string name, string setting)
                => new SettingsInput.InputSetting { name = name, settingName = setting };
            return new SettingsInput.InputSettings
            {
                tabs = new[]
                {
                    new SettingsInput.InputTab
                    {
                        name = "Flight",
                        keyBindings = new[]
                        {
                            new SettingsInput.InputGroup { name = "Rotation", settings = new[] { Row("Pitch Down", "PITCH_DOWN") } },
                        },
                        axisBindings = new SettingsInput.InputGroup[0],
                    },
                    new SettingsInput.InputTab
                    {
                        name = "General",
                        keyBindings = new[]
                        {
                            new SettingsInput.InputGroup { name = "UI", settings = new[] { Row("Show/Hide Flight UI", "TOGGLE_UI") } },
                        },
                        axisBindings = new SettingsInput.InputGroup[0],
                    },
                },
            };
        }

        [Fact]
        public void TryAddParsekGroup_AddsTheRowToTheTabWithTheFlightUiRow()
        {
            var tree = StockLikeTree();

            string tab = StockInputSettingsPatches.TryAddParsekGroup(tree);

            Assert.Equal("General", tab);
            SettingsInput.InputGroup[] groups = tree.tabs[1].keyBindings;
            Assert.Equal(2, groups.Length);
            Assert.Equal("Parsek", groups[1].name);
            Assert.False(groups[1].useModes);
            Assert.Single(groups[1].settings);
            Assert.Equal("Show/Hide Parsek", groups[1].settings[0].name);
            Assert.Equal(ParsekKeyBindings.ToggleMenusSettingName, groups[1].settings[0].settingName);
            Assert.Single(tree.tabs[0].keyBindings);
        }

        [Fact]
        public void TryAddParsekGroup_SecondCall_AddsNothing()
        {
            var tree = StockLikeTree();
            StockInputSettingsPatches.TryAddParsekGroup(tree);

            Assert.Null(StockInputSettingsPatches.TryAddParsekGroup(tree));
            Assert.Equal(2, tree.tabs[1].keyBindings.Length);
        }

        [Fact]
        public void TryAddParsekGroup_NoAnchorRow_AddsNothing()
        {
            var tree = StockLikeTree();
            tree.tabs[1].keyBindings[0].settings[0].settingName = "SOMETHING_ELSE";

            Assert.Null(StockInputSettingsPatches.TryAddParsekGroup(tree));
            Assert.Single(tree.tabs[1].keyBindings);
            Assert.Null(StockInputSettingsPatches.TryAddParsekGroup(null));
        }

        [Fact]
        public void StockAccessorLookup_FindsThePublicStaticKeyBindingField()
        {
            // Stock's AccessorBase.Create (decompiled KSP 1.12.5) resolves the member with
            // objType.GetMember(name, Public | Static) and wraps a FieldInfo in a FieldAccessor;
            // it logs through UnityEngine.Debug, which cannot run headless, so the same lookup
            // is made here.
            System.Reflection.MemberInfo[] members = typeof(ParsekKeyBindings).GetMember(
                ParsekKeyBindings.ToggleMenusFieldName,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

            Assert.Single(members);
            var field = Assert.IsAssignableFrom<System.Reflection.FieldInfo>(members[0]);
            Assert.Equal(typeof(KeyBinding), field.FieldType);
            Assert.False(field.IsInitOnly);
        }
    }
}
