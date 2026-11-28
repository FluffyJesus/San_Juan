using System.IO;
using UnityEngine;

namespace SanJuanShip
{
    /// Unity-project check: the test bundle (built in unity\SanJuanUnity with the game's DLLs in Assets/Plugins) holds a
    /// prefab with game components (Mast, BoatPartOption). If they resolve to the game's classes with our values,
    /// the "game DLLs in the project" route works. Result -> bundle_test.txt next to the dll.
    internal static class BundleTest
    {
        public static void Run()
        {
            string res;
            try
            {
                var path = Path.Combine(Plugin.Dir, "sanjuan_test");
                if (!File.Exists(path)) return;
                var ab = AssetBundle.LoadFromFile(path);
                var go = ab.LoadAsset<GameObject>("Assets/SanJuan/SJ_TEST.prefab");
                var inst = Object.Instantiate(go);
                inst.SetActive(false);
                var m = inst.GetComponent<Mast>();
                var o = inst.GetComponent<BoatPartOption>();
                var names = new System.Collections.Generic.List<string>();
                foreach (var c in inst.GetComponents<Component>()) names.Add(c == null ? "MISSING SCRIPT" : c.GetType().FullName + " [" + c.GetType().Assembly.GetName().Name + "]");
                res = "components: " + string.Join(", ", names.ToArray()) + "\n" +
                      "Mast: " + (m ? "OK mastHeight=" + m.mastHeight + " orderIndex=" + m.orderIndex : "NOT RESOLVED") + "\n" +
                      "BoatPartOption: " + (o ? "OK optionName='" + o.optionName + "'" : "NOT RESOLVED");
                Object.Destroy(inst);
                ab.Unload(true);
            }
            catch (System.Exception e) { res = "error: " + e; }
            File.WriteAllText(Path.Combine(Plugin.Dir, "bundle_test.txt"), res);
            Plugin.Log.LogInfo("SanJuan bundle test: " + res.Replace("\n", " | "));
        }
    }
}
