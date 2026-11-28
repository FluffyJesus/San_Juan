using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SanJuanShip
{
    /// Test build 1: clone of a donor boat (all game components) with the San Juan hull, decks and colliders.
    /// The donor's masts, sails, ropes and steering wheel stay; its hull visuals and walk colliders are switched off.
    internal static class Builder
    {
        public const string DonorName = "BOAT dhow large (30)";
        public static GameObject Boat, Walk;
        private static readonly StringBuilder log = new StringBuilder();

        // donor parts that stay visible / keep colliders (rig and controls)
        // stage 2: the donor's masts / stays / shrouds are hidden (ours are in the export); its winches, rope holders,
        // sail hinges and steering stay
        private static readonly Regex KeepVisual = new Regex(
            "winch|coiled|holder|steering|wheel|purchase|text|bell|lantern|SAIL_|sail_cloth",
            RegexOptions.IgnoreCase);
        private static readonly Regex KeepWalkCol = new Regex("mast|steering|wheel|winch|sail|stay|shroud|col$", RegexOptions.IgnoreCase);

        private static void L(string s) { log.AppendLine(s); }

        public static void Build(Transform world)
        {
            log.Length = 0;
            try { BuildInner(world); }
            catch (Exception e) { L("FAILED: " + e); Plugin.Log.LogError("SanJuan build failed: " + e); }
            File.WriteAllText(Path.Combine(Plugin.Dir, "build_log.txt"), log.ToString());
        }

        private static void BuildInner(Transform world)
        {
            var donor = world.Find(DonorName);
            if (donor == null) { L("donor not found: " + DonorName); return; }
            var refs = donor.GetComponent<BoatRefs>();
            var donorWalk = refs.walkCol;
            L("donor " + Dump.Path(donor) + ", walk " + (donorWalk ? Dump.Path(donorWalk) : "null") + ", model " + (refs.boatModel ? refs.boatModel.name : "null"));

            int index = Plugin.SceneIndex.Value;
            if (SaveLoadManager.instance != null && SaveLoadManager.instance.GetObject(index) != null)
            { L("sceneIndex " + index + " is taken by " + SaveLoadManager.instance.GetObject(index).name + " - abort"); return; }

            // --- clone inactive (Awake of SaveableObject etc. must not run before the index is changed)
            var hold = new GameObject("SanJuan hold"); hold.SetActive(false);
            Boat = UnityEngine.Object.Instantiate(donor.gameObject, hold.transform);
            Walk = UnityEngine.Object.Instantiate(donorWalk.gameObject, hold.transform);
            Boat.name = "BOAT SAN JUAN (" + index + ")";
            Walk.name = "WALK SAN JUAN";
            int remapped = Remap(Boat.transform, donor, Walk.transform, donorWalk) + Remap(Walk.transform, donor, Walk.transform, donorWalk);
            L("cross references remapped: " + remapped);

            var so = Boat.GetComponent<SaveableObject>(); so.sceneIndex = index;
            var pb = Boat.GetComponent<PurchasableBoat>(); if (pb) pb.price = Plugin.Price.Value;
            var br = Boat.GetComponent<BoatRefs>(); br.masts = new Mast[0];   // re-registered by Mast.Start
            Transform model = br.boatModel;
            float wl = Plugin.WaterlineY.Value;
            // frame of our export inside the model node: root-local (x, y + wl, z)
            Quaternion inv = Quaternion.Inverse(model.localRotation);
            Vector3 framePos = inv * (new Vector3(0, wl, 0) - model.localPosition);

            HideDonorVisuals(model);
            HideDonorWalk(Walk.transform);

            string dir = Plugin.ExportDir;
            var mats = Materials(Path.Combine(dir, "sanjuan_materials.json"));

            // --- visuals
            var vis = new GameObject("sanjuan_visual").transform;
            vis.SetParent(model, false); vis.localRotation = inv; vis.localPosition = framePos;
            var rudderParts = new HashSet<string> { "Rudder", "Tiller", "TillerKnob", "RudderHinges" };
            var points = Points(Path.Combine(dir, "sanjuan_points.json"));
            Transform rudderPivot = null;
            Vector3 axO, axD;
            if (points.TryGetValue("rudder_axis_origin", out axO) && points.TryGetValue("rudder_axis_dir", out axD))
            {
                rudderPivot = new GameObject("sanjuan_rudder_pivot").transform;
                rudderPivot.SetParent(vis, false);
                rudderPivot.localPosition = axO;
                rudderPivot.localRotation = Quaternion.LookRotation(axD, Vector3.back);   // local Z = rudder axis
            }
            int nv = 0; var visual = new Dictionary<string, GameObject>();
            var bundle = SJBundle.Get(L);
            if (bundle != null)
            {   // Unity-built geometry (FBX, origins kept): SJ_VISUAL root = our export frame
                var inst = UnityEngine.Object.Instantiate(bundle.LoadAsset<GameObject>("Assets/SanJuan/SJ_VISUAL.prefab"), vis, false);
                inst.name = "sanjuan_visual_bundle";
                var frame = inst.transform.Find("frame");
                foreach (Transform c in frame)
                {
                    c.gameObject.layer = model.gameObject.layer;
                    var mf = c.GetComponent<MeshFilter>(); if (mf) nv += mf.sharedMesh.vertexCount;
                    visual[c.name] = c.gameObject;
                }
                foreach (var kv in visual)
                    if (rudderParts.Contains(kv.Key) && rudderPivot != null) kv.Value.transform.SetParent(rudderPivot, true);
                L("visual parts from bundle: " + visual.Count + ", vertices " + nv);
            }
            else
            foreach (var p in ObjLoader.Load(Path.Combine(dir, "sanjuan_visual.obj")))
            {
                var go = new GameObject(p.Name);
                bool isRudder = rudderParts.Contains(p.Name) && rudderPivot != null;
                go.transform.SetParent(isRudder ? rudderPivot : vis, false);
                if (isRudder)
                {   // mesh is in the export frame: put the object back at the frame origin
                    go.transform.localRotation = Quaternion.Inverse(rudderPivot.localRotation);
                    go.transform.localPosition = go.transform.localRotation * -rudderPivot.localPosition;
                }
                go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
                var mr = go.AddComponent<MeshRenderer>();
                var ms = new Material[p.Materials.Count];
                for (int i = 0; i < ms.Length; i++) ms[i] = Mat(mats, p.Materials[i]);
                mr.sharedMaterials = ms;
                go.layer = model.gameObject.layer;
                nv += p.Mesh.vertexCount; visual[p.Name] = go;
            }
            L("visual parts loaded, vertices " + nv);

            // --- boarding steps (77): BoatLadder teleports the player to transform.position + 1.25 up -> the object
            // sits at the exported origin (inboard, deck - 0.2), its mesh shifted back; trigger box round the cleats
            foreach (var bl in Boat.GetComponentsInChildren<BoatLadder>(true)) bl.gameObject.SetActive(false);   // donor's
            foreach (var sfx in new[] { "S", "P" })
            {
                GameObject sg; Vector3 o;
                if (!visual.TryGetValue("BoardingSteps_" + sfx, out sg) || !points.TryGetValue("BoardingSteps_" + sfx, out o)) continue;
                var mf = sg.GetComponent<MeshFilter>();
                var mesh = mf.sharedMesh;
                if (bundle == null)
                {   // OBJ: mesh in the export frame -> move the object to its origin
                    var vv = mesh.vertices;
                    for (int i = 0; i < vv.Length; i++) vv[i] -= o;
                    mesh.vertices = vv; mesh.RecalculateBounds();
                    sg.transform.localPosition += o;
                }
                var bc = sg.AddComponent<BoxCollider>();
                bc.isTrigger = true; bc.center = mesh.bounds.center; bc.size = mesh.bounds.size + new Vector3(0.3f, 0.2f, 0.3f);
                sg.layer = 0;
                sg.AddComponent<BoatLadder>();
                L("boarding steps " + sfx + ": BoatLadder at " + o);
            }

            // --- rudder: the donor's hinge keeps the physics, our rudder follows as 'rudderGraphicsFix'
            foreach (var r in Boat.GetComponentsInChildren<Rudder>(true))
            {
                foreach (var rr in r.GetComponentsInChildren<Renderer>(true)) rr.enabled = false;
                if (rudderPivot)
                {
                    var follow = new GameObject("sanjuan_rudder_follow").transform;   // rotated by the Rudder script
                    follow.SetParent(rudderPivot.parent, false);
                    follow.localPosition = rudderPivot.localPosition; follow.localRotation = rudderPivot.localRotation;
                    while (rudderPivot.childCount > 0) rudderPivot.GetChild(0).SetParent(follow, false);
                    r.rudderGraphicsFix = follow;
                    if (Plugin.RudderSign.Value < 0) follow.gameObject.AddComponent<FlipAngle>();
                    L("rudder '" + r.name + "' drives our rudder about the raked axis");
                }
            }

            // --- masts, forestay, winches onto our rig
            Options.Build(Boat.transform, model, Walk.transform, visual, L);
            Rig.Apply(Boat.transform, model, wl, dir, L);

            // --- water clip mask + embark trigger from the convex hull
            Mesh hull = null, playerHull = null, clipMask = null;
            if (bundle != null)
            {   // mesh vertices are in the FBX frame (bow -Z): turn them 180 deg about Y into the export frame
                foreach (var hp in bundle.LoadAsset<GameObject>("Assets/SanJuan/SJ_HULL.prefab").GetComponentsInChildren<MeshFilter>(true))
                {
                    var hm = UnityEngine.Object.Instantiate(hp.sharedMesh);
                    var vv = hm.vertices;
                    for (int i = 0; i < vv.Length; i++) vv[i] = new Vector3(-vv[i].x, vv[i].y, -vv[i].z);
                    hm.vertices = vv; hm.RecalculateBounds(); hm.RecalculateNormals();
                    if (hp.name.StartsWith("HullPlayerConvex")) playerHull = hm; else if (hp.name.StartsWith("HullClipMask")) clipMask = hm; else hull = hm;
                }
                L("hull meshes: convex " + (hull ? hull.vertexCount : 0) + " v, player (cut below the deck) " + (playerHull ? playerHull.vertexCount : 0) + " v");
            }
            else
            {
                var hullParts = ObjLoader.Load(Path.Combine(dir, "sanjuan_hull.obj"));
                hull = hullParts.Count > 0 ? hullParts[0].Mesh : null;
            }
            if (hull)
            {
                foreach (var r in Boat.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var m = r.sharedMaterial;
                    if (m == null || m.shader == null || m.shader.name.IndexOf("Clip Surface", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    var t = r.transform;
                    t.localRotation = inv; t.localPosition = framePos; t.localScale = Vector3.one;
                    if (t.parent != model) { t.SetParent(model, false); t.localRotation = inv; t.localPosition = framePos; }
                    // hull-shaped water clip mask (below z 1.2), excluding stern/bow overhangs
                    mf.sharedMesh = clipMask ?? playerHull ?? hull;
                    L("clip mask '" + r.name + "' -> " + (clipMask ? "hull-shaped loft (80)" : "hull convex"));
                }
                // player collision from OUTSIDE (swimming): HullPlayerCollider copies its MeshCollider's mesh in Start
                // into a world object on layer 12 -> was still the narrower, lower dhow hull (player sank into our sides)
                foreach (var hp in Boat.GetComponentsInChildren<HullPlayerCollider>(true))
                {
                    var t = hp.transform;
                    if (t.parent != model) t.SetParent(model, true);
                    t.localRotation = inv; t.localPosition = framePos; t.localScale = Vector3.one;
                    var mc = hp.GetComponent<MeshCollider>(); mc.sharedMesh = playerHull ?? hull; mc.convex = true;
                    var mf = hp.GetComponent<MeshFilter>(); if (mf) mf.sharedMesh = playerHull ?? hull;
                    L("hull player collider '" + hp.name + "' -> our hull convex");
                }
                var embark = Scaled(hull, new Vector3(1.12f, 1.0f, 1.06f), 3.0f);
                foreach (var ec in Boat.GetComponentsInChildren<BoatEmbarkCollider>(true))
                {
                    var mc = ec.GetComponent<MeshCollider>();
                    if (!mc) continue;
                    var t = ec.transform;
                    if (t.parent != model) continue;
                    t.localRotation = inv; t.localPosition = framePos; t.localScale = Vector3.one;
                    mc.sharedMesh = embark; mc.convex = true;
                    var mf = ec.GetComponent<MeshFilter>(); if (mf) mf.sharedMesh = embark;
                    L("embark collider '" + ec.name + "' -> hull convex (scaled, top +3 m)");
                }
            }

            // --- world collision capsule of the boat
            var cap = Boat.GetComponent<CapsuleCollider>();
            if (cap) { cap.direction = 2; cap.radius = 3.3f; cap.height = 28.6f; cap.center = new Vector3(0, wl + 0.3f, -0.1f); }

            // --- walk colliders (static walk twin; its root = the model node frame)
            var wroot = new GameObject("sanjuan_walk").transform;
            wroot.SetParent(Walk.transform, false); wroot.localRotation = inv; wroot.localPosition = framePos;
            // PlayerEmbarkerNew.IsCurrentBoatWalkCol walks up the parents: EVERY node between a walk collider and the
            // 'WALK ...' root (tag WalkColBoat) must be on layer 8, else touching our deck never embarks the player
            wroot.gameObject.layer = Walk.layer;
            int nc = 0;
            if (bundle != null)
            {
                var wi = UnityEngine.Object.Instantiate(bundle.LoadAsset<GameObject>("Assets/SanJuan/SJ_WALK.prefab"), wroot, false);
                foreach (var t in wi.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Walk.layer;
                nc = wi.GetComponentsInChildren<MeshCollider>(true).Length;
                Options.AccessWalk(wi.transform);
            }
            else
            foreach (var p in ObjLoader.Load(Path.Combine(dir, "sanjuan_walk.obj")))
            {
                var go = new GameObject(p.Name);
                go.transform.SetParent(wroot, false);
                go.layer = Walk.layer;
                go.AddComponent<MeshCollider>().sharedMesh = p.Mesh;
                // *LadderClimb: plain planes, no Ratlines tag (PlayerClimb: Jump held -> slopeLimit 90, step 0.4)
                nc++;
            }
            L("walk colliders: " + nc);

            // --- place and activate
            Vector3 off = Plugin.SpawnOffset.Value;
            Vector3 pos = donor.position + donor.right * off.x + donor.forward * off.z;
            pos.y = donor.position.y;
            Walk.transform.SetParent(donorWalk.parent, false);
            Walk.transform.localPosition = new Vector3(-650f, 0f, -200f);
            Walk.transform.localRotation = Quaternion.identity;
            Boat.transform.SetParent(world, true);
            Boat.transform.position = pos;
            Boat.transform.rotation = donor.rotation;
            UnityEngine.Object.Destroy(hold);
            L("spawned at " + pos.ToString("F1") + " (donor " + donor.position.ToString("F1") + "), sceneIndex " + index);
            Plugin.Log.LogInfo("SanJuan built: " + Boat.name);
        }

        // ---------------------------------------------------------------------------------------------------
        private static void HideDonorVisuals(Transform model)
        {
            int off = 0, kept = 0;
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (KeepVisual.IsMatch(Dump.Path(r.transform).Substring(Dump.Path(model).Length))) { kept++; continue; }
                if (r.sharedMaterial && r.sharedMaterial.shader && r.sharedMaterial.shader.name.Contains("Clip Surface")) continue;
                r.enabled = false; off++;
            }
            L("donor renderers hidden " + off + ", kept (rig/controls) " + kept);
        }

        private static void HideDonorWalk(Transform walk)
        {
            int off = 0, kept = 0;
            foreach (var c in walk.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger || KeepWalkCol.IsMatch(Dump.Path(c.transform).Substring(Dump.Path(walk).Length))) { kept++; continue; }
                c.enabled = false; off++;
            }
            L("donor walk colliders off " + off + ", kept " + kept);
        }

        /// Fields of the clones that still point into the donor (boat <-> walk twin) are moved to the clones.
        private static int Remap(Transform scope, Transform donor, Transform walkClone, Transform donorWalk)
        {
            int n = 0;
            foreach (var c in scope.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (c == null) continue;
                for (var t = c.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!f.IsPublic && f.GetCustomAttributes(typeof(SerializeField), true).Length == 0) continue;
                        var ft = f.FieldType;
                        if (typeof(UnityEngine.Object).IsAssignableFrom(ft))
                        {
                            var o = f.GetValue(c) as UnityEngine.Object;
                            var m = Map(o, donor, walkClone, donorWalk);
                            if (m != null) { f.SetValue(c, m); n++; }
                        }
                        else if (ft.IsArray && typeof(UnityEngine.Object).IsAssignableFrom(ft.GetElementType()))
                        {
                            var a = f.GetValue(c) as Array;
                            if (a == null) continue;
                            for (int i = 0; i < a.Length; i++)
                            {
                                var m = Map(a.GetValue(i) as UnityEngine.Object, donor, walkClone, donorWalk);
                                if (m != null) { a.SetValue(m, i); n++; }
                            }
                        }
                        else if (ft.IsGenericType && ft.GetGenericTypeDefinition() == typeof(List<>) &&
                                 typeof(UnityEngine.Object).IsAssignableFrom(ft.GetGenericArguments()[0]))
                        {
                            var l = f.GetValue(c) as IList;
                            if (l == null) continue;
                            for (int i = 0; i < l.Count; i++)
                            {
                                var m = Map(l[i] as UnityEngine.Object, donor, walkClone, donorWalk);
                                if (m != null) { l[i] = m; n++; }
                            }
                        }
                    }
            }
            return n;
        }

        private static UnityEngine.Object Map(UnityEngine.Object o, Transform donor, Transform walkClone, Transform donorWalk)
        {
            if (!o) return null;
            Transform t = o is Component ? ((Component)o).transform : o is GameObject ? ((GameObject)o).transform : null;
            if (t == null) return null;
            Transform src, dst;
            if (t.IsChildOf(donorWalk)) { src = donorWalk; dst = walkClone; }
            else if (t.IsChildOf(donor)) { src = donor; dst = Boat.transform; }
            else return null;
            var path = new List<int>();
            for (var p = t; p != src; p = p.parent) path.Add(p.GetSiblingIndex());
            var q = dst;
            for (int i = path.Count - 1; i >= 0; i--) { if (path[i] >= q.childCount) return null; q = q.GetChild(path[i]); }
            if (o is GameObject) return q.gameObject;
            var comps = t.GetComponents(o.GetType()); var qc = q.GetComponents(o.GetType());
            int k = Array.IndexOf(comps, o);
            return k >= 0 && k < qc.Length ? qc[k] : null;
        }

        private static Mesh Scaled(Mesh m, Vector3 s, float raiseTop)
        {
            var v = m.vertices; var b = m.bounds;
            for (int i = 0; i < v.Length; i++)
            {
                var p = v[i] - new Vector3(b.center.x, b.min.y, b.center.z);
                p = Vector3.Scale(p, s);
                if (v[i].y > b.center.y) p.y += raiseTop;
                v[i] = p + new Vector3(b.center.x, b.min.y, b.center.z);
            }
            var r = new Mesh { name = m.name + "_embark", vertices = v, triangles = m.triangles };
            r.RecalculateNormals(); r.RecalculateBounds();
            return r;
        }

        // --- materials and points (tiny JSON readers for our own files)
        private static Dictionary<string, Color> Materials(string path)
        {
            var d = new Dictionary<string, Color>();
            var rx = new Regex("\"([^\"]+)\"\\s*:\\s*\\[\\s*([-0-9.eE]+)\\s*,\\s*([-0-9.eE]+)\\s*,\\s*([-0-9.eE]+)\\s*,\\s*([-0-9.eE]+)\\s*\\]");
            foreach (Match m in rx.Matches(File.ReadAllText(path)))
                d[m.Groups[1].Value] = new Color(F(m.Groups[2].Value), F(m.Groups[3].Value), F(m.Groups[4].Value), F(m.Groups[5].Value));
            return d;
        }

        private static Dictionary<string, Vector3> Points(string path)
        {
            var d = new Dictionary<string, Vector3>();
            var rx = new Regex("\"(rudder_axis_origin|rudder_axis_dir|BoardingSteps_[SP])\"\\s*:\\s*(?:\\{\\s*\"origin\"\\s*:\\s*)?\\[\\s*([-0-9.eE]+)\\s*,\\s*([-0-9.eE]+)\\s*,\\s*([-0-9.eE]+)\\s*\\]");
            foreach (Match m in rx.Matches(File.ReadAllText(path)))
                d[m.Groups[1].Value] = new Vector3(F(m.Groups[2].Value), F(m.Groups[3].Value), F(m.Groups[4].Value));
            return d;
        }

        private static float F(string s) { return float.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }

        private static readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();
        private static Material Mat(Dictionary<string, Color> cols, string name)
        {
            Material m;
            if (matCache.TryGetValue(name, out m) && m) return m;
            Color c;
            if (!cols.TryGetValue(name, out c)) c = new Color(0.5f, 0.4f, 0.3f, 1f);
            // Blender diffuse colours are linear; the game renders in gamma space
            var g = new Color(Mathf.LinearToGammaSpace(c.r), Mathf.LinearToGammaSpace(c.g), Mathf.LinearToGammaSpace(c.b), c.a);
            if (c.a < 0.99f)
            {
                var sh = Shader.Find("Legacy Shaders/Transparent/Diffuse") ?? Shader.Find("Standard");
                m = new Material(sh) { color = g };
            }
            else
            {
                m = new Material(Shader.Find("Standard")) { color = g };
                m.SetFloat("_Glossiness", 0.08f);
            }
            m.name = "sanjuan_" + name;
            matCache[name] = m;
            return m;
        }
    }

    /// Inverts the rudder graphics angle if our pivot turns the wrong way (config RudderSign = -1).
    internal class FlipAngle : MonoBehaviour
    {
        private Quaternion baseRot; private bool init;
        private void LateUpdate()
        {
            if (!init) { baseRot = transform.localRotation; init = true; }
            // the Rudder script sets base * Rz(angle); mirror the angle about the base
            Quaternion rel = Quaternion.Inverse(baseRot) * transform.localRotation;
            transform.localRotation = baseRot * Quaternion.Inverse(rel);
        }
    }
}
