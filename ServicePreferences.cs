using System;
using System.Linq;
using KitchenMods;
using UnityEngine;

namespace TipTheScales
{
    /// <summary>Supplies the host's current settings. Falls back to the defaults without PreferenceSystem.</summary>
    internal static class ServicePreferences
    {
        internal const string SeatingKey = "seatingTipPercent";
        internal const string FoodKey = "foodTipPercent";
        internal const string StreakTipKey = "streakTipPercent";
        internal const string StreakTablesKey = "maxStreakTables";
        internal const string LatePenaltyKey = "lateFoodPenaltyPercent";
        internal const string LateThresholdKey = "lateFoodThresholdPercent";

        private const string PreferenceSystemAssembly = "PreferenceSystem-Workshop.dll";

        private static Func<string, int> readInt;

        internal static bool HasMenu => readInt != null;

        internal static void Register()
        {
            if (!IsPreferenceSystemInstalled())
            {
                Debug.Log($"{TipTheScalesMod.LogPrefix} PreferenceSystem is not installed. Using the default settings.");
                return;
            }

            try
            {
                // Kept in its own class so this assembly never touches PreferenceSystem types when it is absent.
                readInt = PreferenceMenu.Register();
                Debug.Log($"{TipTheScalesMod.LogPrefix} PreferenceSystem menu registered.");
            }
            catch (Exception exception)
            {
                readInt = null;
                LogFallback(exception);
            }
        }

        internal static ServiceSettings Current()
        {
            var reader = readInt;
            if (reader == null)
                return ServiceSettings.Defaults;

            try
            {
                return new ServiceSettings(reader(SeatingKey), reader(FoodKey),
                    reader(StreakTipKey), reader(StreakTablesKey), reader(LatePenaltyKey), reader(LateThresholdKey));
            }
            catch (Exception exception)
            {
                readInt = null;
                LogFallback(exception);
                return ServiceSettings.Defaults;
            }
        }

        private static bool IsPreferenceSystemInstalled()
        {
            return ModPreload.Mods.Any(mod => mod.State != ModState.FailedDuringLoad
                && mod.GetPacks<AssemblyModPack>().Any(pack => pack.Asm != null && pack.Name == PreferenceSystemAssembly));
        }

        private static void LogFallback(Exception exception)
        {
            Debug.LogWarning($"{TipTheScalesMod.LogPrefix} Using the default settings. PreferenceSystem reported: {exception.GetBaseException().Message}");
        }
    }
}
