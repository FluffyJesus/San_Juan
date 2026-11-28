using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SanJuanShip
{
    /// The donor's game masts / stays / winches moved onto the San Juan rig (export\sanjuan_rig.txt), for both main
    /// variants. Masts: origin at our mast top, local +Z = our mast axis (donor mast meshes hang along -Z).
    /// Stays: origin at the masthead end, -Z towards the bowsprit; mastHeight scaled with the length.
    internal static class Rig
    {
        public static void Apply(Transform boat, Transform model, float wl, string dir, System.Action<string> L)
        {
            var path = Path.Combine(dir, "sanjuan_rig.txt");
            if (!File.Exists(path)) { L("rig: no sanjuan_rig.txt"); return; }
            var P = new Dictionary<string, Vector3>();
            var ci = CultureInfo.InvariantCulture;
            foreach (var line in File.ReadAllLines(path))
            {
                var t = line.Split(' ');
                if (t.Length < 4) continue;
                P[t[0]] = new Vector3(float.Parse(t[1], ci), float.Parse(t[2], ci), float.Parse(t[3], ci));
            }
            Vector3 W = new Vector3(0, wl, 0);

            MoveMast(boat, model, "structure/mast_main_0", P, "main_R", W, L);
            MoveMast(boat, model, "structure/mast_main_1", P, "main_V", W, L);
            MoveMast(boat, model, "structure/mast_mizzen_1__raked", P, "mizzen", W, L);
            MoveStay(boat, model, "forestay_main0-bowsprit", P, "forestay1_R", W, L);
            MoveStay(boat, model, "forestay_main0top-bowsprit", P, "forestay2_R", W, L);
            MoveStay(boat, model, "forestay_main1-bowsprit", P, "forestay1_V", W, L);
            MoveStay(boat, model, "forestay_main1top-bowsprit", P, "forestay2_V", W, L);

            // deck winches (main / mizzen sheets and centre ropes, jib sheets of both forestays)
            var map = new List<string[]> {
                new[] { "rope_winch_mainmast_left", "winch_main_left" }, new[] { "rope_winch_mainmast_right", "winch_main_right" },
                new[] { "rope_winch_mainmast_center", "winch_main_center0" }, new[] { "rope_winch_mainmast_center (1)", "winch_main_center1" },
                new[] { "rope_winch_mainmast_center (2)", "winch_main_center2" }, new[] { "rope_winch_mainmast_center (3)", "winch_main_center3" },
                new[] { "rope_winch_mizzen_left", "winch_mizzen_left" }, new[] { "rope_winch_mizzen_right", "winch_mizzen_right" },
                new[] { "rope_winch_mizzen_center", "winch_mizzen_center0" }, new[] { "rope_winch_mizzen_center (1)", "winch_mizzen_center1" },
                new[] { "rope_winch_middlestay_left 0", "winch_fore_left" }, new[] { "rope_winch_middlestay_right 0", "winch_fore_right" },
                new[] { "rope_winch_middlestay_left 1", "winch_fore_left" }, new[] { "rope_winch_middlestay_right 1", "winch_fore_right" } };
            foreach (var kv in map)
            {
                var w = Find(model, kv[0]); Vector3 p;
                if (w == null || !P.TryGetValue(kv[1], out p)) { L("winch " + kv[0] + ": " + (w == null ? "not in donor" : "no point")); continue; }
                w.position = boat.TransformPoint(p + W);
            }
            // the inner forestays' own jib-sheet winches: 0.65 m aft of the outer ones
            foreach (var kv in Options.Winches)
            {
                if (!kv.Key.Contains("middlestay")) continue;      // reef winch clones ride on the main mast
                Vector3 p;
                string key = kv.Key.Contains("_left") ? "winch_fore_left" : "winch_fore_right";
                if (P.TryGetValue(key, out p)) kv.Value.position = boat.TransformPoint(p + W + new Vector3(0, 0, -0.65f));
            }
            L("rig: masts, stays and winches placed");
        }

        private static void MoveMast(Transform boat, Transform model, string path, Dictionary<string, Vector3> P, string key, Vector3 W, System.Action<string> L)
        {
            var t = model.Find(path); Vector3 top, ax;
            if (t == null || !P.TryGetValue(key + "_top", out top) || !P.TryGetValue(key + "_axis", out ax)) { L("mast " + path + ": missing"); return; }
            Orient(boat, t, top + W, ax.normalized);
            L("mast " + path + " -> " + key + " head " + (top + W).ToString("F2") + " axis " + ax.ToString("F3"));
            SyncWalk(t, L);
        }

        private static void MoveStay(Transform boat, Transform model, string path, Dictionary<string, Vector3> P, string key, Vector3 W, System.Action<string> L)
        {
            var t = Find(model, path); Vector3 a, b;
            if (t == null || !P.TryGetValue(key + "_top", out a) || !P.TryGetValue(key + "_bottom", out b)) { L("stay " + path + ": missing"); return; }
            var mf = t.GetComponent<MeshFilter>();
            float donorLen = mf && mf.sharedMesh ? mf.sharedMesh.bounds.size.z : 0f;
            Orient(boat, t, a + W, (a - b).normalized);
            var m = t.GetComponent<Mast>(); float len = (a - b).magnitude;
            if (m && donorLen > 1f) m.mastHeight *= len / donorLen;
            L("stay " + path + " -> " + key + " length " + len.ToString("0.00") + (m ? " mastHeight " + m.mastHeight.ToString("0.00") : ""));
            SyncWalk(t, L);
        }

        private static void Orient(Transform boat, Transform t, Vector3 posRoot, Vector3 dirRoot)
        {
            Quaternion qRoot = Quaternion.Inverse(boat.rotation) * t.rotation;
            Vector3 cur = qRoot * Vector3.forward;
            Quaternion qNew = Quaternion.FromToRotation(cur, dirRoot) * qRoot;
            t.position = boat.TransformPoint(posRoot);
            t.rotation = boat.rotation * qNew;
        }

        private static void SyncWalk(Transform t, System.Action<string> L)
        {
            var m = t.GetComponent<Mast>();
            if (m && m.walkColMast) { m.walkColMast.localPosition = t.localPosition; m.walkColMast.localRotation = t.localRotation; }
            else L("  (no walkColMast for " + t.name + ")");
        }

        public static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { var r = Find(root.GetChild(i), name); if (r) return r; }
            return null;
        }
    }
}
