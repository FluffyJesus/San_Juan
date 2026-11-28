using System;
using System.IO;
using UnityEngine;

namespace SanJuanShip
{
    /// The Unity-built geometry bundle (unity\SanJuanUnity\Bundles\sanjuan, copied next to the plugin).
    /// Prefabs SJ_VISUAL / SJ_WALK / SJ_HULL: root -> 'frame' (180 deg about Y) -> one child per Blender object.
    /// Missing bundle -> null (the builder falls back to the OBJ export).
    internal static class SJBundle
    {
        private static AssetBundle bundle; private static bool tried;
        public static AssetBundle Get(Action<string> log)
        {
            if (tried) return bundle;
            tried = true;
            var path = Path.Combine(Plugin.Dir, "sanjuan");
            if (!File.Exists(path)) { log("bundle: not found (" + path + "), using OBJ"); return null; }
            bundle = AssetBundle.LoadFromFile(path);
            log(bundle ? "bundle: loaded " + string.Join(", ", bundle.GetAllAssetNames()) : "bundle: LoadFromFile failed, using OBJ");
            return bundle;
        }
    }
}
