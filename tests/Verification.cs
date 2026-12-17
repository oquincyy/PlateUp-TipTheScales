using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Kitchen;
using Kitchen.Modules;
using KitchenData;
using KitchenMods;
using TipTheScales;
using TMPro;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

// In-game test mod for Tip The Scales. It builds isolated ECS worlds, so no save or run is touched.
// Install next to the mod, start PlateUp with -tipthescales-test, read Player.log, then remove it.
namespace TipTheScalesTests
{
    public sealed class VerificationMod : IModInitializer
    {
        public void PostActivate(Mod mod)
        {
            if (Environment.GetCommandLineArgs().Contains("-tipthescales-test"))
                VerificationRunner.Run();
        }

        public void PreInject() { }
        public void PostInject() { }
    }

    internal static class VerificationRunner
    {
        private const string Tag = "[TipTheScalesTests]";

        internal static async void Run()
        {
            // Scoring cases use the default settings, not whatever the host has saved in PreferenceSystem.
            object live = null;
            Func<string, int> defaults = Default;
            try
            {
                await WaitForBaseGame();
                live = ReaderField.GetValue(null);
                ReaderField.SetValue(null, defaults);
                RunCategoryRegistration();
                RunScoring();
                RunTipJar();
                RunSeatingAndPlates();
                RunRatesAndStreaks();
                RunPracticeAndClient();
                ReaderField.SetValue(null, live);
                RunPreferences();
                ReaderField.SetValue(null, defaults);
                await RunEarningsScreen();
                Debug.Log($"{Tag} PASS: All in-game verification cases passed.");
                Application.Quit(0);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{Tag} FAIL: {exception}");
                Application.Quit(1);
            }
            finally
            {
                if (live != null)
                    ReaderField.SetValue(null, live);
            }
        }

        private static void RunScoring()
        {
            using var fixture = new Fixture(1, 100);
            var two = fixture.Seat(0.95f, 2);
            var three = fixture.Seat(0.95f, 3);
            Verify(fixture.Balance == 100 && fixture.Popups.Length == 0, "Seating records patience without a payout");

            fixture.PrepareCourse(two, 0.9f, 40, -0.5f);
            fixture.PrepareCourse(three, 0.9f, 60, -0.5f);
            fixture.PayPreparedCourses();
            Verify(fixture.Balance == 150 && fixture.LastTrackTotal == 0, "PlateUp pays the two discounted courses at service");

            fixture.Leave(two, completed: true);
            Verify(fixture.Balance == 153 && fixture.LastTrackTotal == 3 && fixture.Popups.Count(amount => amount == 3) == 1,
                $"15% of a real 20-coin bill pays 3 at departure (balance {fixture.Balance}, record {fixture.LastTrackTotal})");
            fixture.Leave(three, completed: true);
            Verify(fixture.Balance == 157 && fixture.LastTrackTotal == 7, "15% of 30 pays 4 and keeps 0.50 in the jar (no streak bonus before the 3rd table)");
            fixture.Tick();
            Verify(fixture.Balance == 157 && fixture.LastTrackTotal == 7, "A completed visit settles once");

            var walkout = fixture.Seat(0.95f, 2);
            fixture.PayCourse(walkout, 0.9f, 20);
            fixture.Leave(walkout, completed: false);
            Verify(fixture.Balance == 177 && fixture.LastTrackTotal == 7, "A walkout is never scored");

            var free = fixture.Seat(0.95f, 2);
            fixture.PayCourse(free, 0.08f, 40, noPayment: true);
            fixture.Leave(free, completed: true);
            Verify(fixture.Balance == 177 && fixture.LastTrackTotal == 7, "A zero bill is never scored");

            using var multiple = new Fixture(1, 100);
            var table = multiple.Seat(0.95f, 3);
            multiple.PayCourse(table, 0.09f, 18, -0.5f, refillAfterDelivery: true);
            multiple.PayCourse(table, 0.9f, 22, -0.5f);
            multiple.Leave(table, completed: true);
            Verify(multiple.Balance == 119 && multiple.LastTrackTotal == -1, "A 9% handoff before the refill charges 5% of the combined 20-coin bill");
            Verify(!multiple.Popups.Any(amount => amount < 0), "Fines never use the stock double-minus popup");
            Verify(fixture.PopupPositions.Length > 0 && fixture.PopupPositions.All(p => p.Rotation.Equals(Unity.Mathematics.quaternion.identity)),
                "Tip popups face the camera even when the table is rotated");
            Verify(fixture.PopupPositions.Any(p => p.Position == new Vector3(3, 0, 3)), "The tip popup appears at the table");

            var atThreshold = multiple.Seat(0.40f);
            multiple.PayCourse(atThreshold, 0.10f, 20, refillAfterDelivery: true);
            multiple.Leave(atThreshold, completed: true);
            Verify(multiple.Balance == 139 && multiple.LastTrackTotal == -1, "Exactly 10% is not late");
            Debug.Log($"{Tag} PASS: real bills, price modifiers, simultaneous courses, departure timing, 10% threshold, walkouts.");
        }

        private static void RunTipJar()
        {
            // The bug from the first play test: 1-2 coin bills never tipped and a late one lost 50%.
            using var fixture = new Fixture(1, 100);
            AssertTable(fixture, 0.95f, 2, 0, "15% of 2 coins goes in the jar (0.30)");
            AssertTable(fixture, 0.95f, 2, 0, "15% of 2 coins brings the jar to 0.60");
            AssertTable(fixture, 0.95f, 2, 0, "17% of 2 coins (first streak step) brings the jar to 0.94");
            AssertTable(fixture, 0.95f, 2, 1, "19% of 2 coins tips the jar over: 1 coin paid, 0.32 kept");
            Verify(fixture.Popups.Count(amount => amount == 1) == 1, "The coin that is paid gets the usual popup");
            AssertTable(fixture, 0.05f, 2, 0, "A late 2-coin table costs 0.10, not a whole coin");
            AssertTable(fixture, 0.05f, 20, 0, "A late 20-coin table first uses up the jar (+0.22 - 1.00 = -0.78)");
            AssertTable(fixture, 0.05f, 20, -1, "The next late 20-coin table charges a whole coin (-1.78 -> -1, jar -0.78)");
            AssertTable(fixture, 0.95f, 5, 0, "A fast table first repays the jar (-0.78 + 0.75 = -0.03)");

            using var dayReset = new Fixture(1, 100);
            AssertTable(dayReset, 0.95f, 2, 0, "Jar holds 0.30");
            dayReset.Day = 2;
            AssertTable(dayReset, 0.95f, 2, 0, "A new day starts an empty jar");
            AssertTable(dayReset, 0.95f, 2, 0, "Jar holds 0.60 on day 2");

            WithRates(new Dictionary<string, int> { ["lateFoodPenaltyPercent"] = 30 }, () =>
            {
                using var wallet = new Fixture(1, 100);
                for (int i = 0; i < 3; i++)
                    AssertTable(wallet, 0.08f, 100, -30, "Each late 100-coin table costs 30 with no daily cap");
                var lowWallet = wallet.Seat(0.95f);
                wallet.PayCourse(lowWallet, 0.08f, 100);
                wallet.Balance = 2;
                wallet.Leave(lowWallet, completed: true);
                Verify(wallet.Balance == 0 && wallet.LastTrackTotal == -92, "The wallet stops at zero");
                AssertTable(wallet, 0.95f, 100, 15, "Debt the wallet could not cover is forgiven, so the next 15% tip is paid in full");
            });
            Debug.Log($"{Tag} PASS: fractional tip jar, no lost small tips, proportional small fines, daily reset, wallet floor.");
        }

        private static void RunSeatingAndPlates()
        {
            WithRates(new Dictionary<string, int>
            {
                ["seatingTipPercent"] = 10, ["foodTipPercent"] = 0
            }, () =>
            {
                using var fixture = new Fixture(1, 100);
                var walkIn = fixture.Seat(0.10f, 2, queued: false);
                fixture.PayCourse(walkIn, 0.5f, 100);
                fixture.Leave(walkIn, completed: true);
                Verify(fixture.LastTrackTotal == 10, $"A group seated without queueing earns the seating tip ({fixture.LastTrackTotal})");

                var slowQueue = fixture.Seat(0.49f, 2);
                fixture.PayCourse(slowQueue, 0.5f, 100);
                fixture.Leave(slowQueue, completed: true);
                Verify(fixture.LastTrackTotal == 10, "A group seated after the queue bar starts shaking earns no seating tip");

                var onTime = fixture.Seat(0.5f, 2);
                fixture.PayCourse(onTime, 0.5f, 100);
                fixture.Leave(onTime, completed: true);
                Verify(fixture.LastTrackTotal == 20, "A group seated at exactly 50% (no warning yet) earns the seating tip");

                // The play-test bug: at the start of a run nobody had waited, but seating logged n/a and paid nothing.
                var firstOfRun = fixture.Seat(0.95f, 2, idleQueue: true);
                fixture.PayCourse(firstOfRun, 0.5f, 100);
                fixture.Leave(firstOfRun, completed: true);
                Verify(fixture.LastTrackTotal == 30, $"An idle, never-started queue counts as perfect seating ({fixture.LastTrackTotal})");
            });

            using var plates = new Fixture(1, 100);
            var party = plates.Seat(0.95f, 3);
            plates.PayCourse(party, 0.95f, 20, earlierPlate: 0.05f);
            plates.Leave(party, completed: true);
            Verify(plates.LastTrackTotal == -1, $"A late first plate is penalized even when the last plate is fast ({plates.LastTrackTotal})");

            // Only seating and food are scored: a table that sat a long time but got its food fast still tips.
            using var slowSeated = new Fixture(1, 100);
            var lingering = slowSeated.Seat(0.95f, 2);
            slowSeated.Manager.SetComponentData(lingering, new CPatience(PatienceReason.Seating, 0.05f, 1f));
            slowSeated.Tick();   // Nearly out of patience while waiting to order.
            slowSeated.PayCourse(lingering, 0.9f, 100);
            slowSeated.Leave(lingering, completed: true);
            Verify(slowSeated.LastTrackTotal == 15, $"Low patience while seated (ordering, eating) is not scored ({slowSeated.LastTrackTotal})");

            WithRates(new Dictionary<string, int> { ["lateFoodThresholdPercent"] = 30 }, () =>
            {
                using var threshold = new Fixture(1, 100);
                AssertTable(threshold, 0.25f, 20, -1, "With a 30% threshold, a plate at 25% is late");
                AssertTable(threshold, 0.30f, 20, 1, "With a 30% threshold, a plate at exactly 30% is not late (seating tip only)");
            });
            using var warning = new Fixture(1, 100);
            AssertTable(warning, 0.5f, 100, 15, "A plate at exactly 50% beats the warning and earns the food tip");
            AssertTable(warning, 0.49f, 100, 5, "A plate below 50% (bar shaking) earns no food tip");

            using var defaultThreshold = new Fixture(1, 100);
            AssertTable(defaultThreshold, 0.25f, 20, 1, "With the default 10% threshold, a plate at 25% is not late (seating tip only)");
            Debug.Log($"{Tag} PASS: walk-in seating, slowest plate decides, only seating and food scored, adjustable late threshold.");
        }

        private static void RunRatesAndStreaks()
        {
            foreach (int day in new[] { 1, 6, 11, 16 })
            {
                using var fixture = new Fixture(day, 100);
                AssertTable(fixture, 0.09f, 20, -1, $"The penalty stays 5% on day {day}");
                AssertTable(fixture, 0.95f, 20, 3, $"The fresh tip stays 15% on day {day}");
            }

            WithRates(new Dictionary<string, int>
            {
                ["seatingTipPercent"] = 0, ["foodTipPercent"] = 4,
                ["streakTipPercent"] = 3, ["maxStreakTables"] = 5
            }, () =>
            {
                using var fixture = new Fixture(1, 100);
                var multiCourse = fixture.Seat(0.95f, 2);
                fixture.PayCourse(multiCourse, 0.9f, 40);
                fixture.PayCourse(multiCourse, 0.9f, 60);
                fixture.Leave(multiCourse, completed: true);
                Verify(fixture.LastTrackTotal == 4, "Two fast courses count as one fast table");

                AssertTable(fixture, 0.95f, 100, 4, "The second fast table earns no streak bonus yet");
                AssertTable(fixture, 0.95f, 100, 7, "The third fast table starts the streak bonus");
                AssertTable(fixture, 0.95f, 100, 10, "The fourth fast table adds another step");
                AssertTable(fixture, 0.95f, 100, 13, "The fifth fast table reaches the cap");
                AssertTable(fixture, 0.95f, 100, 13, "Streak stays capped at 5 tables");
                AssertTable(fixture, 0.49f, 100, 0, "A table just past the 50% warning is not fast and resets the streak");
                AssertTable(fixture, 0.95f, 100, 4, "The streak restarts");
                fixture.Day = 2;
                AssertTable(fixture, 0.95f, 100, 4, "A new day resets the streak");
            });

            WithRates(new Dictionary<string, int>
            {
                ["seatingTipPercent"] = 0, ["foodTipPercent"] = 1,
                ["streakTipPercent"] = 1, ["maxStreakTables"] = 15
            }, () =>
            {
                using var fixture = new Fixture(1, 100);
                for (int index = 1; index <= 16; index++)
                    AssertTable(fixture, 0.95f, 100, 1 + Math.Max(0, Math.Min(index, 15) - 2), $"Streak table {index} with a 15-table cap");
            });

            WithRates(new Dictionary<string, int>
            {
                ["seatingTipPercent"] = 0, ["foodTipPercent"] = 1,
                ["streakTipPercent"] = 1, ["maxStreakTables"] = 3
            }, () =>
            {
                using var fixture = new Fixture(1, 100);
                int[] expected = { 1, 1, 2, 3, 4, 4 };
                for (int index = 0; index < expected.Length; index++)
                    AssertTable(fixture, 0.95f, 100, expected[index], $"An old saved max of 3 is treated as 5 (table {index + 1})");
            });

            WithRates(new Dictionary<string, int>
            {
                ["seatingTipPercent"] = 10, ["foodTipPercent"] = 10,
                ["streakTipPercent"] = 10, ["maxStreakTables"] = 15
            }, () =>
            {
                using var fixture = new Fixture(1, 100);
                AssertTable(fixture, 0.95f, 100, 20, "Both checks at 10% pay 20%");
                AssertTable(fixture, 0.95f, 100, 20, "Second fast table: still 20%");
                AssertTable(fixture, 0.95f, 100, 30, "Third fast table adds 10%");
                AssertTable(fixture, 0.95f, 100, 30, "The streak cannot exceed the 30% cap");
            });
            Debug.Log($"{Tag} PASS: fixed rates every day, streak bonus from the 3rd fast table, 5- and 15-table caps, old saved max clamped, 30% cap.");
        }

        private static void AssertTable(Fixture fixture, float foodPatience, int bill, int expected, string message)
        {
            int start = fixture.LastTrackTotal;
            var group = fixture.Seat(0.95f, 2);
            fixture.PayCourse(group, foodPatience, bill);
            fixture.Leave(group, completed: true);
            int actual = fixture.LastTrackTotal - start;
            Verify(actual == expected, $"{message}: expected {expected}, received {actual}");
        }

        private static FieldInfo ReaderField => typeof(SettleService).Assembly.GetType("TipTheScales.ServicePreferences")
            .GetField("readInt", BindingFlags.NonPublic | BindingFlags.Static);

        private static void WithRates(Dictionary<string, int> rates, Action test)
        {
            var field = ReaderField;
            var getter = (Func<string, int>)field.GetValue(null);
            try
            {
                Func<string, int> testReader = key => rates.TryGetValue(key, out int value) ? value
                    : getter != null ? getter(key) : Default(key);
                field.SetValue(null, testReader);
                test();
            }
            finally
            {
                field.SetValue(null, getter);
            }
        }

        private static int Default(string key)
        {
            switch (key)
            {
                case "seatingTipPercent": return 5;
                case "foodTipPercent": return 10;
                case "streakTipPercent": return 2;
                case "maxStreakTables": return 6;
                case "lateFoodPenaltyPercent": return 5;
                case "lateFoodThresholdPercent": return 10;
                default: throw new ArgumentException(key);
            }
        }

        private static void RunPracticeAndClient()
        {
            using var practice = new Fixture(1, 100);
            practice.Manager.CreateEntity(typeof(SPracticeMode));
            var group = practice.Seat(1f, 3);
            practice.PayCourse(group, 1f, 20);
            practice.Leave(group, completed: true);
            Verify(practice.Balance == 120 && practice.LastTrackTotal == 0 && practice.Popups.Length == 1,
                "Practice mode only shows the vanilla payment");

            using var client = new Fixture(1, 100, host: false);
            group = client.Seat(1f, 3);
            client.PayCourse(group, 1f, 20);
            client.Leave(group, completed: true);
            Verify(client.Popups.Length == 0 && client.LastTrackTotal == 0, "A world without the host markers cannot score");
            Debug.Log($"{Tag} PASS: practice and client-world guards.");
        }

        private static void RunPreferences()
        {
            var field = ReaderField;
            var getter = (Func<string, int>)field.GetValue(null);
            Verify(getter != null, "PreferenceSystem was detected without reflection and the menu registered");

            var manager = getter.Target;
            var managerType = manager.GetType();
            Verify((string)managerType.GetField("MOD_NAME").GetValue(manager) == "Tip The Scales", "Exact PreferenceSystem title");
            Verify((string)managerType.GetField("MOD_GUID").GetValue(manager) == "TipTheScales", "Clean settings ID");

            VerifyMenuPages(manager);

            var set = managerType.GetMethod("Set").MakeGenericMethod(typeof(int));
            string[] keys = { "seatingTipPercent", "foodTipPercent", "streakTipPercent", "maxStreakTables", "lateFoodPenaltyPercent", "lateFoodThresholdPercent" };
            var previous = keys.ToDictionary(key => key, key => getter(key));
            try
            {
                foreach (var key in keys)
                    set.Invoke(manager, new object[] { key, Default(key) });

                using var game = new Fixture(1, 0);
                AssertTable(game, 0.95f, 100, 15, "Default settings pay 15%");
                set.Invoke(manager, new object[] { "foodTipPercent", 1 });
                AssertTable(game, 0.95f, 100, 6, "A changed setting applies to the very next table (5+1, no streak bonus before the 3rd table)");

                field.SetValue(null, null);
                using var defaults = new Fixture(16, 0);
                AssertTable(defaults, 0.95f, 100, 15, "Without PreferenceSystem the defaults apply");
            }
            finally
            {
                field.SetValue(null, getter);
                foreach (var pair in previous)
                    set.Invoke(manager, new object[] { pair.Key, pair.Value });
            }

            Debug.Log($"{Tag} PASS: title, settings ID, short pages, ranges, one-line descriptions, live settings, defaults fallback.");
        }

        private static void VerifyMenuPages(object manager)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var events = manager.GetType().Assembly.GetType("PreferenceSystem.Event.Events");
            var callbacks = (Delegate)events.GetField("PreferenceMenu_MainMenu_CreateSubmenusEvent").GetValue(null);

            var pages = new Dictionary<string, System.Collections.IList>();
            foreach (var target in callbacks.GetInvocationList().Select(callback => callback.Target).Where(target => target != null))
            {
                var fields = target.GetType().GetFields(all).Select(f => f.GetValue(target)).ToArray();
                var key = fields.OfType<Type>().FirstOrDefault(type => type.Name.StartsWith("TipTheScales"));
                var items = fields.OfType<System.Collections.IList>().FirstOrDefault();
                if (key != null && items != null)
                    pages[key.Name] = items;
            }

            Verify(pages.Keys.OrderBy(k => k).SequenceEqual(new[] { "TipTheScales", "TipTheScales_Penalty", "TipTheScales_Streak", "TipTheScales_Tips" }),
                $"Expected four pages, found {string.Join(", ", pages.Keys)}");

            var options = new Dictionary<string, (string Label, string Info, List<int> Values)>();
            foreach (var page in pages)
            {
                var rows = page.Value.Cast<object>().Select(item => (Kind: item.GetType().GetField("Item1").GetValue(item).ToString(),
                    Data: item.GetType().GetField("Item2").GetValue(item))).ToList();
                int shown = rows.Count + 1; // Every page also gets a Back button.
                Verify(shown <= 10, $"Page {page.Key} has {shown} rows; pages must stay at 10 or fewer to fit the screen");
                Debug.Log($"{Tag} Page '{page.Key}': {shown} rows ({string.Join(", ", rows.Select(r => r.Kind))}, Back).");

                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].Kind == "Info")
                    {
                        string text = (string)rows[i].Data.GetType().GetField("Text").GetValue(rows[i].Data);
                        Verify(text.Length < 60 && !text.Contains("\n"), $"One short line: '{text}' ({text.Length})");
                    }
                    if (rows[i].Kind != "IntOption")
                        continue;
                    var data = rows[i].Data;
                    string key = (string)data.GetType().GetField("Key").GetValue(data);
                    var values = (List<int>)data.GetType().GetField("Values").GetValue(data);
                    string label = (string)rows[i - 2].Data.GetType().GetField("Text").GetValue(rows[i - 2].Data);
                    string info = (string)rows[i - 1].Data.GetType().GetField("Text").GetValue(rows[i - 1].Data);
                    options[key] = (label, info, values);
                    Debug.Log($"{Tag}   {label}: {info} Choices {string.Join(", ", values)}.");
                }
            }

            var percent = Enumerable.Range(0, 11).ToList();
            Verify(options["seatingTipPercent"].Values.SequenceEqual(percent) && options["foodTipPercent"].Values.SequenceEqual(percent)
                && options["streakTipPercent"].Values.SequenceEqual(percent)
                && options["maxStreakTables"].Values.SequenceEqual(Enumerable.Range(5, 11))
                && options["lateFoodPenaltyPercent"].Values.SequenceEqual(new[] { 0, 5, 10, 15, 20, 25, 30 })
                && options["lateFoodThresholdPercent"].Values.SequenceEqual(new[] { 5, 10, 15, 20, 25, 30 })
                && !options.ContainsKey("wholeVisitTipPercent"), "All six setting ranges, and no whole-visit tip");
        }

        private static void RunCategoryRegistration()
        {
            var original = GameData.Main;
            var randomState = UnityEngine.Random.state;
            try
            {
                using var world = new World("Tip The Scales category registration");
                var system = world.GetOrCreateSystem<EarningsCategory>();
                var ownData = new GameData(1);
                GameData.Main = ownData;

                UnityEngine.Random.InitState(831);
                float expectedRandom = UnityEngine.Random.value;
                UnityEngine.Random.InitState(831);
                system.Update();
                Verify(UnityEngine.Random.value == expectedRandom, "Registering the label preserves the game's RNG sequence");
                Verify(ownData.TryGet<MoneyTrackerText>(Fixture.TipId, out var label) && label.Name == "Tip The Scales",
                    "The registered category has the exact mod name");

                var occupiedData = new GameData(1);
                var existing = original.Objects.Values.First(value => value != null);
                occupiedData.Objects.Add(Fixture.TipId, existing);
                GameData.Main = occupiedData;
                system.Update();
                var identifier = typeof(EarningsCategory).GetMethod("GetIdentifier", BindingFlags.Instance | BindingFlags.NonPublic);
                Verify(ReferenceEquals(occupiedData.Objects[Fixture.TipId], existing) &&
                    (int)identifier.Invoke(system, null) == 0, "An ID collision preserves the other entry and uses the native fallback");

                var replacement = new GameData(1);
                GameData.Main = replacement;
                system.Update();
                Verify(replacement.TryGet<MoneyTrackerText>(Fixture.TipId, out var registered) && ReferenceEquals(label, registered),
                    "A newly built game-data registry gets the same label");
            }
            finally
            {
                UnityEngine.Random.state = randomState;
                GameData.Main = original;
            }
            Debug.Log($"{Tag} PASS: category name, lifecycle, collision fallback and unchanged RNG.");
        }

        private static async Task WaitForBaseGame()
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (GameData.Main?.GlobalLocalisation == null || ModuleDirectory.Main == null
                || ViewStateCommunicator.Main == null)
            {
                if (DateTime.UtcNow >= deadline)
                    throw new InvalidOperationException("The stock UI did not initialize for verification.");

                await Task.Delay(50);
            }
        }

        private static async Task RunEarningsScreen()
        {
            using var earned = new Fixture(1, 100);
            earned.AddNativeEarnings(13);
            var fast = earned.Seat(0.9f, 2);
            earned.PayCourse(fast, 0.9f, 40, -0.5f);
            earned.Leave(fast, completed: true);
            var earnedData = earned.CloseDay();
            Verify(earnedData.Base == 36, "Native earnings include 13 ordinary coins, a 20-coin bill and one 3-coin tip");
            await VerifyPopup(earnedData, earned.Record, "Tip The Scales", 3, earned.Balance - 100);

            using var penalized = new Fixture(6, 100);
            penalized.AddNativeEarnings(13);
            var slow = penalized.Seat(0.9f, 3);
            penalized.PayCourse(slow, 0.09f, 20, refillAfterDelivery: true);
            penalized.Leave(slow, completed: true);
            var penalizedData = penalized.CloseDay();
            Verify(penalizedData.Base == 32, "Native earnings include the 20-coin bill and subtract the fixed one-coin penalty");
            await VerifyPopup(penalizedData, penalized.Record, "Tip The Scales", -1, penalized.Balance - 100);

            using var even = new Fixture(1, 100);
            fast = even.Seat(0.9f, 2);
            even.PayCourse(fast, 0.9f, 20);
            even.Leave(fast, completed: true);
            slow = even.Seat(0.9f, 3);
            even.PayCourse(slow, 0.09f, 60);
            even.Leave(slow, completed: true);
            var evenData = even.CloseDay();
            Verify(evenData.Base == 80, "Offsetting adjustments leave the combined actual bills intact");
            await VerifyPopup(evenData, even.Record, "Tip The Scales", 0, even.Balance - 100);

            var objects = GameData.Main.Objects;
            var category = objects[Fixture.TipId];
            objects.Remove(Fixture.TipId);
            try
            {
                string other = GameData.Main.GlobalLocalisation["MONEY_OTHER"];
                await VerifyPopup(penalizedData, penalized.Record, other, 32, penalized.Balance - 100);
            }
            finally
            {
                objects.Add(Fixture.TipId, category);
            }
            Debug.Log($"{Tag} PASS: actual daily rows +3, -1 and 0 and the unmodded fallback.");
        }

        private static async Task VerifyPopup(CPopupEndDayData data, CMoneyTrackRecord record,
            string expectedLabel, int expectedCoins, int expectedTotal)
        {
            var root = new GameObject("Tip The Scales native earnings verification");
            try
            {
                var view = root.AddComponent<EndOfDayPopupView>();
                view.Initialise();
                view.UpdateData((IViewData)new EndOfDayPopupView.ViewData
                {
                    PopupData = data,
                    Inputs = new List<PlayerInputData>(),
                    Identifiers = record.Identifiers,
                    Amounts = record.Amounts
                });
                var rows = root.GetComponentsInChildren<MoneyDisplayRow>(includeInactive: true);
                foreach (var row in rows)
                    row.FinishNow();

                string totalLabel = GameData.Main.GlobalLocalisation["MONEY_TOTAL"];
                var labelField = typeof(LabelElement).GetField("Label", BindingFlags.Instance | BindingFlags.NonPublic);
                var valueField = typeof(MoneyDisplayRow).GetField("Value", BindingFlags.Instance | BindingFlags.NonPublic);
                string Label(MoneyDisplayRow row) => ((TextMeshPro)labelField.GetValue(row)).text;
                string Value(MoneyDisplayRow row) => ((TextMeshPro)valueField.GetValue(row)).text;

                var match = rows.Single(row => Label(row) == expectedLabel);
                var total = rows.Single(row => Label(row) == totalLabel);
                var deadline = DateTime.UtcNow.AddSeconds(3);
                do
                {
                    await Task.Delay(30);
                } while ((Value(match) != expectedCoins.ToString() || Value(total) != expectedTotal.ToString())
                    && DateTime.UtcNow < deadline);

                Verify(Value(match) == expectedCoins.ToString(),
                    $"Native row '{expectedLabel}' displayed '{Value(match)}' rather than '{expectedCoins}'");
                Verify(Value(total) == expectedTotal.ToString(),
                    $"Native earnings total displayed '{Value(total)}' rather than '{expectedTotal}'");
                Debug.Log($"{Tag} Native popup shows '{Label(match)}' = {Value(match)}, total = {Value(total)}.");
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
            }
        }

        private static void Verify(bool predicate, string message)
        {
            if (!predicate)
                throw new InvalidOperationException(message);
        }
    }

    public sealed class ScriptedTransition : SystemBase
    {
        internal Action<EntityCommandBuffer> Next;
        protected override void OnUpdate()
        {
            var action = Next;
            Next = null;
            if (action != null)
                action(World.GetExistingSystem<CustomerStateChangesBarrier>().CreateCommandBuffer());
        }
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly World world = new World("Tip The Scales isolated test");
        private readonly SimulationSystemGroup simulation;
        private readonly UpdateCustomerStatesGroup states;
        private readonly ScriptedTransition script;
        private readonly Entity money;
        private readonly Entity day;
        private readonly Entity queue;
        private readonly Entity table;
        private GroupHandleAwaitingOrder native;

        internal Fixture(int firstDay, int initialBalance, bool host = true)
        {
            simulation = world.GetOrCreateSystem<SimulationSystemGroup>();
            states = world.GetOrCreateSystem<UpdateCustomerStatesGroup>();
            script = world.GetOrCreateSystem<ScriptedTransition>();
            states.AddSystemToUpdateList(script);
            states.AddSystemToUpdateList(world.GetOrCreateSystem<CustomerStateChangesBarrier>());
            states.AddSystemToUpdateList(world.GetOrCreateSystem<SampleService>());
            states.SortSystems();

            simulation.AddSystemToUpdateList(world.GetOrCreateSystem<MoneyTracker>());
            simulation.AddSystemToUpdateList(world.GetOrCreateSystem<EndOfDayProgressionGroup>());
            simulation.AddSystemToUpdateList(world.GetOrCreateSystem<SettleService>());
            simulation.AddSystemToUpdateList(states);
            simulation.AddSystemToUpdateList(world.GetOrCreateSystem<CommitCompletedGroups>());
            simulation.AddSystemToUpdateList(world.GetOrCreateSystem<EarningsCategory>());
            simulation.AddSystemToUpdateList(world.GetOrCreateSystem<EndSimBarrier>());
            simulation.SortSystems();

            day = Manager.CreateEntity(typeof(SDay));
            Day = firstDay;
            if (host)
            {
                Manager.CreateEntity(typeof(SGameplayMarker));
                Manager.CreateEntity(typeof(SKitchenMarker));
                Manager.CreateEntity(typeof(SIsDayTime));
                money = Manager.CreateEntity(typeof(SMoney));
                Balance = initialBalance;
                var baseline = Manager.CreateEntity(typeof(SMoneyEarningsTracker));
                Manager.SetComponentData(baseline, new SMoneyEarningsTracker { OldAmount = initialBalance });
            }
            queue = Manager.CreateEntity(typeof(SQueueMarker), typeof(CPatience));
            table = Manager.CreateEntity(typeof(CPosition));
            // Turned 90 degrees, like most tables placed along a wall: popups must still face the camera.
            Manager.SetComponentData(table, new CPosition(new Vector3(3, 0, 3),
                Unity.Mathematics.quaternion.RotateY(Unity.Mathematics.math.PI / 2f)));
        }

        internal EntityManager Manager => world.EntityManager;
        internal SettleService Settlement => world.GetExistingSystem<SettleService>();
        internal int Day { set => Manager.SetComponentData(day, new SDay { Day = value }); }
        internal int Balance
        {
            get => Manager.GetComponentData<SMoney>(money).Amount;
            set => Manager.SetComponentData(money, new SMoney { Amount = value });
        }

        internal const int TipId = -814405248;
        internal CMoneyTrackRecord Record => world.GetExistingSystem<MoneyTracker>().GetRecord();
        internal int LastTrackTotal => Record.Get(TipId);

        internal int[] Popups
        {
            get
            {
                using var query = Manager.CreateEntityQuery(ComponentType.ReadOnly<CMoneyPopup>());
                using var data = query.ToComponentDataArray<CMoneyPopup>(Allocator.Temp);
                return data.ToArray().Select(popup => popup.Change).ToArray();
            }
        }

        internal CPosition[] PopupPositions
        {
            get
            {
                using var query = Manager.CreateEntityQuery(ComponentType.ReadOnly<CMoneyPopup>(), ComponentType.ReadOnly<CPosition>());
                using var data = query.ToComponentDataArray<CPosition>(Allocator.Temp);
                return data.ToArray();
            }
        }

        internal Entity Seat(float patience, int customerCount = 1, bool queued = true, bool idleQueue = false)
        {
            // An idle queue at the start of a run is an uninitialised timer (StartTime 0, inactive).
            Manager.SetComponentData(queue, idleQueue ? default : new CPatience(PatienceReason.Queue, patience, 1));
            var group = Manager.CreateEntity(typeof(CCustomerGroup), typeof(CPatience),
                typeof(CPosition), typeof(CGroupMealPhase));
            if (queued)
                Manager.AddComponent<CGroupQueue>(group);
            else
            {
                // A walk-in is first seen on the way to its table, before the assignment is visible.
                Manager.AddComponentData(group, new CAssignedTable { Table = Entity.Null });
            }
            Manager.SetComponentData(group, new CGroupMealPhase { Phase = MenuPhase.Main });
            Manager.SetComponentData(group, new CPatience(PatienceReason.Queue));
            Manager.AddBuffer<CGroupMember>(group);
            for (int i = 0; i < customerCount; i++)
            {
                var member = Manager.CreateEntity();
                Manager.GetBuffer<CGroupMember>(group).Add(member);
            }
            Tick(buffer =>
            {
                if (queued)
                    buffer.RemoveComponent<CGroupQueue>(group);
                buffer.AddComponent(group, new CAssignedTable { Table = table });
                buffer.SetComponent(group, new CPatience(PatienceReason.Seating, 1));
                buffer.SetComponent(queue, new CPatience(PatienceReason.Queue, 1));
            });
            return group;
        }

        internal void ExpectFood(Entity group, float patience)
        {
            if (Manager.HasComponent<CGroupEating>(group))
                Manager.RemoveComponent<CGroupEating>(group);
            if (!Manager.HasComponent<CGroupAwaitingOrder>(group))
                Manager.AddComponent<CGroupAwaitingOrder>(group);
            Manager.SetComponentData(group, new CPatience(PatienceReason.WaitForFood, patience, 1));
            Tick();
        }

        internal void PrepareCourse(Entity group, float patience, int price, float priceModifier = 0,
            bool refillAfterDelivery = false, bool noPayment = false, float? earlierPlate = null)
        {
            ExpectFood(group, refillAfterDelivery ? 0.95f : patience);
            var reward = new CGroupReward { Amount = price };
            var rules = new CCustomerSettings { Ordering = new OrderingValues { PriceModifier = priceModifier } };
            if (Manager.HasComponent<CGroupReward>(group))
                Manager.SetComponentData(group, reward);
            else
                Manager.AddComponentData(group, reward);
            if (Manager.HasComponent<CCustomerSettings>(group))
                Manager.SetComponentData(group, rules);
            else
                Manager.AddComponentData(group, rules);
            if (!Manager.HasComponent<CWaitingForItem>(group))
                Manager.AddBuffer<CWaitingForItem>(group);
            if (noPayment)
                Manager.AddComponentData(group, new CHalloweenOrder { State = TrickTreatStates.TrickNoPayment });

            CommitCompletedGroups.AddEvent(new EntityContext(Manager), group, 0, price);

            if (earlierPlate.HasValue)
            {
                // One plate of the party arrives first; PlateUp then starts a fresh timer for the rest.
                var partial = Manager.CreateEntity(typeof(CPartialOrderAcceptance));
                Manager.SetComponentData(group, new CPatience(PatienceReason.WaitForFood, earlierPlate.Value, 1f));
                Manager.SetComponentData(partial, new CPartialOrderAcceptance { Group = group });
                world.GetOrCreateSystem<SampleDeliveryPatience>().Update();
                Manager.DestroyEntity(partial);
            }

            // Exercise the real sampler before simulating PlateUp's accepted-delivery patience boost.
            var acceptance = Manager.CreateEntity(typeof(COrderAcceptance));
            Manager.SetComponentData(group, new CPatience(PatienceReason.WaitForFood, patience, 1f));
            Manager.SetComponentData(acceptance, new COrderAcceptance { Group = group });
            world.GetOrCreateSystem<SampleDeliveryPatience>().Update();
            Manager.DestroyEntity(acceptance);
            if (refillAfterDelivery)
                Manager.SetComponentData(group, new CPatience(PatienceReason.GetFoodDelivered, 1f));

            if (native != null)
                return;
            Manager.CreateEntity(typeof(SGameTime));
            world.GetOrCreateSystem<TwitchNameList>();
            native = world.GetOrCreateSystem<GroupHandleAwaitingOrder>();
            native.Enabled = false;
            states.AddSystemToUpdateList(native);
            states.SortSystems();
        }

        internal void PayPreparedCourses()
        {
            native.Enabled = true;
            Tick();
            native.Enabled = false;
        }

        internal void PayCourse(Entity group, float patience, int price, float priceModifier = 0,
            bool refillAfterDelivery = false, bool noPayment = false, float? earlierPlate = null)
        {
            PrepareCourse(group, patience, price, priceModifier, refillAfterDelivery, noPayment, earlierPlate);
            PayPreparedCourses();
        }

        internal void Leave(Entity group, bool completed)
        {
            Tick(buffer =>
            {
                buffer.SetComponent(group, new CGroupMealPhase { Phase = completed ? MenuPhase.Complete : MenuPhase.Main });
                buffer.AddComponent<CGroupStartLeaving>(group);
            });
        }

        internal void AddNativeEarnings(int coins)
        {
            Balance += coins;
            MoneyTracker.AddEvent(new EntityContext(Manager), 0, coins);
            Tick();
        }

        internal CPopupEndDayData CloseDay()
        {
            using var dayMarker = Manager.CreateEntityQuery(ComponentType.ReadOnly<SIsDayTime>());
            Manager.DestroyEntity(dayMarker);
            Manager.CreateEntity(typeof(SIsNightFirstUpdate));
            Manager.CreateEntity(typeof(SIsNightTime));
            world.GetOrCreateSystem<PopupUtilities>();
            world.GetOrCreateSystem<CreateEndOfDayPopup>().Update();
            world.GetExistingSystem<MoneyTracker>().Update();
            world.GetExistingSystem<EndSimBarrier>().Update();

            using var requests = Manager.CreateEntityQuery(ComponentType.ReadOnly<CPopupEndDayData>());
            return requests.GetSingleton<CPopupEndDayData>();
        }

        internal void Tick(Action<EntityCommandBuffer> mutation = null)
        {
            script.Next = mutation;
            simulation.Update();
        }

        public void Dispose() => world.Dispose();
    }
}
