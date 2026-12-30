using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SanJuanShip
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "sanjuan.ship";
        public const string Name = "SanJuanShip";
        public const string Version = "1.1.2";
        internal static ManualLogSource Log;
        internal static Plugin Instance;
        internal static string Dir => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<int> ShipIndex;
        internal static ConfigEntry<int> ShipPrice;
        internal static ConfigEntry<string> SpawnIsland;
        internal static ConfigEntry<Vector3> SpawnLocal;
        internal static ConfigEntry<float> SpawnHeading;
        internal static ConfigEntry<float> SpawnRootY;
        internal static ConfigEntry<string> MoorFront, MoorBack;
        internal static ConfigEntry<bool> TartessianSpawn;

        private void Awake()
        {
            Log = Logger;
            Instance = this;
            Enabled = Config.Bind("Ship", "Enabled", true, "Enable the San Juan ship mod");
            ShipIndex = Config.Bind("Ship", "SceneIndex", 260, "Save slot of the San Juan; mooring ropes use +1..+4, the anchor +5; San Juanito (its boat) +6, its ropes +7..+10, grapnel +11, launch coil +12");
            ShipPrice = Config.Bind("Ship", "Price", 100, "Purchase price of the San Juan (gold lions)");
            SpawnIsland = Config.Bind("Ship", "SpawnIsland", "WORLD", "Island node under _shifting world, or WORLD for direct coordinates (default: moored at Al'Nilem)");
            SpawnLocal = Config.Bind("Ship", "SpawnLocal", new Vector3(-49035.832f, -0.425f, -42965.609f), "Ship spawn coordinates (default: Al'Nilem pier)");
            SpawnHeading = Config.Bind("Ship", "SpawnHeading", 115.49f, "Ship spawn heading in degrees (default: Al'Nilem pier)");
            SpawnRootY = Config.Bind("Ship", "SpawnRootY", -1.6f, "Height of the boat root above sea level (when using an island node)");
            MoorFront = Config.Bind("Ship", "MoorFront", "island 2 A (AlNilem)/dock_mooring (4)",
                "Bow bollard at the spawn place, path under _shifting world (default: Al'Nilem pier); empty = none. Goes to the game's BoatMooringRopes.mooringFront");
            MoorBack = Config.Bind("Ship", "MoorBack", "island 2 A (AlNilem)/dock_mooring",
                "Stern bollard at the spawn place, path under _shifting world (default: Al'Nilem pier); empty = none. Goes to BoatMooringRopes.mooringBack");
            TartessianSpawn = Config.Bind("Ship", "TartessianSpawn", true,
                "When The Tartessian Isles mod is installed, spawn and moor the unpurchased San Juan at Puerto Monteblanco instead of Al'Nilem");
            Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, Guid);
            Log.LogInfo(Name + " " + Version + " loaded");
        }
    }

    [HarmonyPatch(typeof(FloatingOriginManager), "Start")]
    internal static class WorldStartPatch
    {
        private static void Prefix(FloatingOriginManager __instance)
        {
            if (__instance.name != "_shifting world" || !Plugin.Enabled.Value) return;
            ShipLoader.Build(__instance.transform);
            if (ShipLoader.Boat) YawlLoader.Build(__instance.transform, ShipLoader.Boat);        }
    }

    /// Expands SaveLoadManager.currentObjects so save slot 260..265 fits cleanly alongside other ship mods.
    [HarmonyPatch(typeof(SaveLoadManager), "Awake")]
    internal static class SaveArrayPatch
    {
        private static void Postfix(SaveLoadManager __instance)
        {
            var f = AccessTools.Field(typeof(SaveLoadManager), "currentObjects");
            var arr = (SaveableObject[])f.GetValue(__instance);
            int need = System.Math.Max(300, Plugin.ShipIndex.Value + 13);   // San Juan +0..+5, San Juanito +6..+12
            if (arr != null && arr.Length >= need) return;
            var n = new SaveableObject[need];
            if (arr != null) System.Array.Copy(arr, n, arr.Length);
            f.SetValue(__instance, n);
        }
    }
}
