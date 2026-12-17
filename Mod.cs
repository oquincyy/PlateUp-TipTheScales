using KitchenMods;
using UnityEngine;

namespace TipTheScales
{
    public sealed class TipTheScalesMod : IModInitializer
    {
        internal const string Name = "Tip The Scales";
        internal const string Version = "0.4.2";
        // PreferenceSystem stores the settings file under this ID.
        internal const string Id = "TipTheScales";
        internal const string LogPrefix = "[" + Name + "]";

        public void PostActivate(Mod mod)
        {
            ServicePreferences.Register();
            Debug.Log($"{LogPrefix} v{Version} loaded.");
        }

        public void PreInject() { }

        public void PostInject() { }
    }
}
