using System;
using System.Linq;
using System.Runtime.CompilerServices;
using PreferenceSystem;

namespace TipTheScales
{
    /// <summary>
    /// The only code that uses PreferenceSystem. PreferenceSystem types appear in method bodies only,
    /// so the mod still loads when PreferenceSystem is not installed.
    /// </summary>
    internal static class PreferenceMenu
    {
        private const string SettingsApplyInfo = "Host only. Changes apply to the next table that leaves.";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Func<string, int> Register()
        {
            int[] tipRates = Enumerable.Range(0, ServiceSettings.MaxTipRatePerCheck + 1).ToArray();
            int[] streakTables = Enumerable.Range(ServiceSettings.MinStreakTables,
                ServiceSettings.MaxStreakTablesAllowed - ServiceSettings.MinStreakTables + 1).ToArray();
            int[] penaltyRates = Enumerable.Range(0, ServiceSettings.MaxLatePenaltyRate / 5 + 1)
                .Select(step => step * 5).ToArray();
            int[] lateThresholds = penaltyRates.Where(value => value >= ServiceSettings.MinLateThreshold
                && value <= ServiceSettings.MaxLateThreshold).ToArray();

            var manager = new PreferenceSystemManager(TipTheScalesMod.Id, TipTheScalesMod.Name);

            // Each page stays short: the menu does not scroll and long pages run off the screen.
            manager.AddInfo(SettingsApplyInfo);

            manager.AddSubmenu("Tips", "Tips");
            AddPercentOption(manager, "Seating tip", "Paid if seated before the queue bar shakes (50%).",
                ServicePreferences.SeatingKey, ServiceSettings.DefaultSeatingTipRate, tipRates);
            AddPercentOption(manager, "Food tip", "Paid if every plate arrives before the bar shakes (50%).",
                ServicePreferences.FoodKey, ServiceSettings.DefaultFoodTipRate, tipRates);
            manager.SubmenuDone();

            manager.AddSubmenu("Streak", "Streak");
            manager.AddInfo("Fast table: every plate arrives before the bar shakes.");
            AddOption(manager, "Streak bonus", "Extra tip per fast table in a row, from the 3rd on.",
                ServicePreferences.StreakTipKey, ServiceSettings.DefaultStreakTipRate, tipRates, value => $"+{value}%");
            AddOption(manager, "Max streak tables", "Fast tables beyond this add no further bonus.",
                ServicePreferences.StreakTablesKey, ServiceSettings.DefaultMaxStreakTables, streakTables,
                value => $"{value} tables");
            manager.SubmenuDone();

            manager.AddSubmenu("Late food penalty", "Penalty");
            AddPercentOption(manager, "Late food penalty", "Share of the bill charged when any plate is late.",
                ServicePreferences.LatePenaltyKey, ServiceSettings.DefaultLatePenaltyRate, penaltyRates);
            AddOption(manager, "Late food threshold", "A plate is late if it arrives below this patience.",
                ServicePreferences.LateThresholdKey, ServiceSettings.DefaultLateThreshold, lateThresholds,
                value => $"Below {value}%");
            manager.SubmenuDone();

            manager.AddSpacer();
            manager.AddResetPreferencesButton("Reset to defaults", null, true,
                "Reset every Tip The Scales setting to its default?");

            manager.RegisterMenu(PreferenceSystemManager.MenuType.MainMenu);
            manager.RegisterMenu(PreferenceSystemManager.MenuType.PauseMenu);
            return manager.Get<int>;
        }

        private static void AddPercentOption(PreferenceSystemManager manager, string label, string info,
            string key, int defaultValue, int[] values)
        {
            AddOption(manager, label, info, key, defaultValue, values, value => $"{value}%");
        }

        private static void AddOption(PreferenceSystemManager manager, string label, string info,
            string key, int defaultValue, int[] values, Func<int, string> format)
        {
            string[] labels = values.Select(value => value == 0 ? "Off" : format(value)).ToArray();
            manager.AddLabel(label);
            manager.AddInfo(info);
            manager.AddOption(key, defaultValue, values, labels);
        }
    }
}
