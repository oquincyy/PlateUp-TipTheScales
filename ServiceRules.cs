using System;

namespace TipTheScales
{
    internal sealed class ServiceSettings
    {
        internal const int DefaultSeatingTipRate = 5;
        internal const int DefaultFoodTipRate = 10;
        internal const int DefaultStreakTipRate = 2;
        internal const int DefaultMaxStreakTables = 6;
        internal const int DefaultLatePenaltyRate = 5;
        internal const int DefaultLateThreshold = 10;
        internal const int MaxTipRatePerCheck = 10;
        internal const int StreakBonusStartsAt = 3;   // The bonus begins with the third fast table in a row.
        internal const int MinStreakTables = 5;
        internal const int MaxStreakTablesAllowed = 15;
        internal const int MaxLatePenaltyRate = 30;
        internal const int MinLateThreshold = 5;
        internal const int MaxLateThreshold = 30;

        internal static readonly ServiceSettings Defaults = new ServiceSettings(
            DefaultSeatingTipRate, DefaultFoodTipRate,
            DefaultStreakTipRate, DefaultMaxStreakTables, DefaultLatePenaltyRate, DefaultLateThreshold);

        internal readonly int SeatingTipRate;
        internal readonly int FoodTipRate;
        internal readonly int StreakTipRate;
        internal readonly int MaxStreakTables;
        internal readonly int LatePenaltyRate;
        internal readonly int LateThreshold;   // Percent of patience left below which a plate is late.

        internal ServiceSettings(int seating, int food, int streakTipRate, int maxStreakTables, int latePenaltyRate, int lateThreshold)
        {
            SeatingTipRate = Clamp(seating, 0, MaxTipRatePerCheck);
            FoodTipRate = Clamp(food, 0, MaxTipRatePerCheck);
            StreakTipRate = Clamp(streakTipRate, 0, MaxTipRatePerCheck);
            MaxStreakTables = Clamp(maxStreakTables, MinStreakTables, MaxStreakTablesAllowed);
            LatePenaltyRate = Clamp(latePenaltyRate, 0, MaxLatePenaltyRate);
            LateThreshold = Clamp(lateThreshold, MinLateThreshold, MaxLateThreshold);
        }

        private static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(value, max));
    }

    /// <summary>What one table earned or lost when it left.</summary>
    internal readonly struct Settlement
    {
        internal readonly int RatePercent;   // Signed: tips are positive, penalties negative.
        internal readonly long ExactHundredths;
        internal readonly int Coins;
        internal readonly long JarHundredths;
        internal readonly int Streak;

        internal Settlement(int ratePercent, long exactHundredths, int coins, long jarHundredths, int streak)
        {
            RatePercent = ratePercent;
            ExactHundredths = exactHundredths;
            Coins = coins;
            JarHundredths = jarHundredths;
            Streak = streak;
        }
    }

    /// <summary>
    /// Scores tables for one service day. Coins are whole numbers but most bills are only a few coins,
    /// so each exact amount goes into a tip jar and only whole coins are paid or charged.
    /// The leftover fraction carries to the next table that day.
    /// </summary>
    internal sealed class ServiceLedger
    {
        /// <summary>
        /// PlateUp's patience bar starts shaking and flashing red once patience drops below half
        /// (CustomerIndicatorView: Patience &lt; 0.5 while draining). Service before that is fast.
        /// </summary>
        internal const float WarningThreshold = 0.5f;
        internal const int MaxTipRate = 30;

        private int fastTables;
        private long jarHundredths;

        internal int Streak => fastTables;

        internal Settlement Settle(ServiceSettings settings, long bill, int balance,
            float? seatingPatience, float? foodPatience)
        {
            if (bill <= 0)
                return new Settlement(0, 0, 0, jarHundredths, fastTables);

            bool late = foodPatience < settings.LateThreshold / 100f;
            bool fast = !late && foodPatience >= WarningThreshold && settings.FoodTipRate > 0;
            fastTables = fast ? Math.Min(fastTables + 1, settings.MaxStreakTables) : 0;

            int rate;
            if (late)
            {
                rate = -settings.LatePenaltyRate;
            }
            else
            {
                rate = 0;
                if (seatingPatience >= WarningThreshold)
                    rate += settings.SeatingTipRate;
                if (fast)
                    rate += settings.FoodTipRate + StreakSteps(fastTables) * settings.StreakTipRate;
                rate = Math.Min(MaxTipRate, rate);
            }

            // Percent of the bill is exact in hundredths of a coin.
            long exact = bill * rate;
            jarHundredths += exact;

            long coins = jarHundredths / 100;   // Whole coins, rounded toward zero.
            if (coins < 0)
                coins = -Math.Min(-coins, Math.Max(0, balance));   // The wallet never goes below zero.
            else
                coins = Math.Min(coins, int.MaxValue - (long)Math.Max(0, balance));

            jarHundredths -= coins * 100;
            if (jarHundredths <= -100)
                jarHundredths %= 100;   // Forgive what an empty wallet could not cover.

            return new Settlement(rate, exact, (int)coins, jarHundredths, fastTables);
        }

        /// <summary>Fast tables 1 and 2 earn no bonus; the third earns one step, the fourth two, and so on.</summary>
        internal static int StreakSteps(int fastTables) => Math.Max(0, fastTables - (ServiceSettings.StreakBonusStartsAt - 1));
    }
}
