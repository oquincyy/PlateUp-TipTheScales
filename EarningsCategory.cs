using KitchenData;
using KitchenMods;
using Unity.Entities;
using UnityEngine;

namespace TipTheScales
{
    public sealed class EarningsCategory : SystemBase, IModSystem
    {
        // A stable FNV-1a ID for plateup.tipthescales.earnings.
        internal const int MoneyId = -814405248;
        private static MoneyTrackerText label;
        private GameData registeredData;
        private int identifier;

        protected override void OnUpdate() => GetIdentifier();

        internal int GetIdentifier()
        {
            var data = GameData.Main;
            if (!ReferenceEquals(data, registeredData))
            {
                registeredData = data;
                identifier = Register(data);
            }

            return identifier;
        }

        private static int Register(GameData data)
        {
            if (data?.Objects == null)
                return 0;

            if (data.Objects.TryGetValue(MoneyId, out var existing))
            {
                if (label != null && ReferenceEquals(existing, label))
                    return MoneyId;

                Debug.LogWarning($"{TipTheScalesMod.LogPrefix} Earnings category ID {MoneyId} is already in use. Adjustments will appear in the game's default earnings category.");
                return 0;
            }

            if (label == null)
                label = CreateLabel();

            data.Objects.Add(MoneyId, label);
            return MoneyId;
        }

        private static MoneyTrackerText CreateLabel()
        {
            // The native GameDataObject initializer draws a random ID during creation.
            var randomState = Random.state;
            try
            {
                var category = ScriptableObject.CreateInstance<MoneyTrackerText>();
                category.ID = MoneyId;
                category.Name = TipTheScalesMod.Name;
                category.name = TipTheScalesMod.Name;
                category.hideFlags = HideFlags.HideAndDontSave;
                return category;
            }
            finally
            {
                Random.state = randomState;
            }
        }
    }
}
