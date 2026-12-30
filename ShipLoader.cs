using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Audio;

namespace SanJuanShip
{
    /// Standalone San Juan loader (Unity prefab Assets/SanJuan/SANJUAN.prefab in the 'sanjuan' bundle):
    ///  - instantiates it under an inactive holder (SaveableObject registers its sceneIndex in Awake),
    ///  - fills the game-asset slots listed in SANJUAN_links.json from loaded game assets by name,
    ///  - attaches particle systems and masthead cloth flags,
    ///  - places it, moves its walk twin under 'walk cols' and its anchor under '_shifting world', activates it.
    internal static class ShipLoader
    {
        public static GameObject Boat;
        public static int PartCount;
        internal static float BetterDragRudderScale = 1f;
        static readonly StringBuilder log = new StringBuilder();
        internal static void L(string s) { log.AppendLine(s); }

        public static void Build(Transform world)
        {
            log.Length = 0;
            try { BuildInner(world); }
            catch (Exception e) { L("FAILED: " + e); Plugin.Log.LogError("SanJuan failed: " + e); }
        }

        static void BuildInner(Transform world)
        {
            var bundle = SJBundle.Get(L);
            if (bundle == null) { L("no bundle"); return; }
            var prefab = bundle.LoadAsset<GameObject>("Assets/SanJuan/SANJUAN.prefab");
            var linksTa = bundle.LoadAsset<TextAsset>("Assets/SanJuan/SANJUAN_links.json");
            var tagsTa = bundle.LoadAsset<TextAsset>("Assets/SanJuan/SANJUAN_tags.txt");
            if (prefab == null) { L("SANJUAN.prefab not in the bundle"); return; }
            int index = Plugin.ShipIndex.Value;
            if (SaveLoadManager.instance != null && SaveLoadManager.instance.GetObject(index) != null)
            { L("sceneIndex " + index + " is taken by " + SaveLoadManager.instance.GetObject(index).name + " - abort"); return; }

            var hold = new GameObject("SanJuan hold"); hold.SetActive(false);
            Boat = UnityEngine.Object.Instantiate(prefab, hold.transform);
            Boat.name = "BOAT SAN JUAN (" + index + ")";
            var so = Boat.GetComponent<SaveableObject>(); so.sceneIndex = index;
            // own save slots: mooring ropes index+1..+4 (prefab order FP, FS, AP, AS), anchor index+5
            int k = 1;
            foreach (var r in Boat.GetComponentsInChildren<PickupableBoatMooringRope>(true))
            { var rs = r.GetComponent<SaveableObject>(); if (rs) rs.sceneIndex = index + k++; }
            var an = Boat.transform.Find("anchor (san juan)");
            var asv = an ? an.GetComponent<SaveableObject>() : null; if (asv) asv.sceneIndex = index + 5;
            // user 2026-12-05: the anchor can be hooked on the bulwark by the cathead (builder 'SJ anchor stowed'), the
            // same mechanism as San Juanito's grapnel
            var ast = Boat.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "SJ anchor stowed");
            if (an && ast)
            {
                var st = an.gameObject.AddComponent<SJGrapnelStow>();
                st.point = ast; st.hint = "hang on the cathead";
                st.cable = Boat.GetComponentsInChildren<RopeControllerAnchor>(true).FirstOrDefault(c => c.name == "rope controller anchor");
            }
            else L("no 'SJ anchor stowed' point (re-run the layout menu, rebuild) - the anchor only hangs at the cathead");
            // San Juanito's launch coil (child of the shipyard option): 'launched' lives in its vanilla extraSetting
            var coil = Boat.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "SJ yawl launch coil");
            if (coil)
            {
                var cs = coil.GetComponent<SaveableObject>(); if (cs) cs.sceneIndex = index + 12;
                coil.gameObject.AddComponent<SJYawlCoil>();
            }
            for (int i = 0; i <= 5; i++)
                if (SaveLoadManager.instance != null && SaveLoadManager.instance.GetObject(index + i) != null)
                    L("WARNING: save slot " + (index + i) + " already used by " + SaveLoadManager.instance.GetObject(index + i).name);
            L("save slots: boat " + index + ", ropes " + (index + 1) + ".." + (index + k - 1) + ", anchor " + (index + 5));
            var pb = Boat.GetComponent<PurchasableBoat>(); if (pb) pb.price = Plugin.ShipPrice.Value;
            L("price " + Plugin.ShipPrice.Value);
            var parts = Boat.GetComponent<BoatCustomParts>(); if (parts) PartCount = parts.availableParts.Count;

            if (tagsTa) Tags(Boat.transform, tagsTa.text); else L("NO SANJUAN_tags.txt in the bundle - tags will be wrong (rebuild the ship prefab)");
            if (linksTa) Links(Boat.transform, linksTa.text);
            FixBundleShaders(Boat.transform);
            // every font's material is called 'Font Material' -> the name lookup could take another font's atlas (garbled
            // purchase text): a TextMesh renders with its OWN font's material
            foreach (var tm in Boat.GetComponentsInChildren<TextMesh>(true))
                if (tm.font) { var r = tm.GetComponent<MeshRenderer>(); if (r) r.sharedMaterial = tm.font.material; }
            Particles(Boat.transform);
            Flags(Boat.transform);
            foreach (var rd in Boat.GetComponentsInChildren<Rudder>(true))
            {
                rd.gameObject.AddComponent<SJRudderReset>();
                rd.gameObject.AddComponent<SJBigRudderPower>();
            }
            foreach (var h in Boat.GetComponentsInChildren<BoatHorizon>(true))
                if (h.sails == null || h.sails.Any(s => s == null)) h.sails = new HingeJoint[0];
            foreach (var td in Boat.GetComponentsInChildren<GPButtonTrapdoor>(true))
            {
                td.gameObject.AddComponent<SJTrapdoorWalkSync>();
                if (td.name == "WaistGrating") td.gameObject.AddComponent<SJGratingOutlineGuard>();
            }
            SetupOutlines(Boat.transform);
            AttachCustomColors(Boat, new[] { "SJ_Static_hull_exterior" }, new[] { "SJ_Static_walnut" }, new[] { "Deckhouse" },
                new[] { "MainMast", "MainMast_V", "MainMast_A", "ForeMast_R", "ForeMast_V", "MizzenMast", "Bowsprit", "MizzenOutrigger" });

            // Soft-dependency integration with The Tartessian Isles: spawn unpurchased San Juan at Puerto Monteblanco
            bool useTartessian = Plugin.TartessianSpawn.Value && HasTartessianIsles();
            var islName = Plugin.SpawnIsland.Value;
            var isl = (string.IsNullOrEmpty(islName) || islName == "WORLD") ? null : world.Find(islName);
            Vector3 pos; Quaternion rot;
            if (useTartessian)
            {
                pos = world.position + TartessianPos;
                rot = Quaternion.Euler(0f, TartessianHeading, 0f);
                L("spawn: The Tartessian Isles (Puerto Monteblanco) pos " + TartessianPos + " heading " + TartessianHeading);
            }
            else if (islName == "WORLD")
            {
                pos = world.position + Plugin.SpawnLocal.Value;
                rot = Quaternion.Euler(0f, Plugin.SpawnHeading.Value, 0f);
                L("spawn: WORLD pos " + Plugin.SpawnLocal.Value + " heading " + Plugin.SpawnHeading.Value);
            }
            else if (isl)
            {
                var lp = Plugin.SpawnLocal.Value; lp.y = Plugin.SpawnRootY.Value;
                pos = isl.TransformPoint(lp);
                rot = isl.rotation * Quaternion.Euler(0f, Plugin.SpawnHeading.Value, 0f);
                L("spawn: " + isl.name + " local " + lp + " heading " + Plugin.SpawnHeading.Value);
            }
            else { pos = world.position + Plugin.SpawnLocal.Value; rot = Quaternion.Euler(0f, Plugin.SpawnHeading.Value, 0f); }

            var walk = Boat.transform.Find("WALK SAN JUAN");
            var anchor = Boat.transform.Find("anchor (san juan)");
            var walkCols = GameObject.Find("walk cols");
            // pose first (still inactive under the holder at the origin), then the walk twin, then the boat, then the
            // anchor (its joint holds on to the boat's rigidbody)
            Boat.transform.position = pos; Boat.transform.rotation = rot;
            if (walk && walkCols)
            {
                walk.SetParent(walkCols.transform, false);
                // next on AoE's line (Santa Maria -450, Asturias -550, Cagafuego -650 = our old place)
                walk.localPosition = new Vector3(-750f, 0f, -200f); walk.localRotation = Quaternion.identity;
            }
            Boat.AddComponent<SJDefaultSails>();
            // mooring at the spawn pier the vanilla way (as OldChronian does): the game's BoatMooringRopes.Start puts the
            // nearest coil on each of these bollards, and the coil's OnTriggerEnter moors it
            var bmr = Boat.GetComponentInChildren<BoatMooringRopes>(true);
            if (bmr)
            {
                if (useTartessian)
                {
                    // Puerto Monteblanco is built after FloatingOriginManager.Start Prefix: moor once the island bollards exist
                    bmr.mooringFront = null;
                    bmr.mooringBack = null;
                    Plugin.Instance.StartCoroutine(MoorAtTartessian(world, bmr, so));
                }
                else
                {
                    Func<string, Transform> Bollard = p =>
                    {
                        if (string.IsNullOrEmpty(p) || p.Trim().Length == 0) return null;
                        var b = world.Find(p.Trim());
                        if (!b || !b.GetComponent<GPButtonDockMooring>()) Plugin.Log.LogWarning("San Juan: mooring bollard '" + p + "' not found under " + world.name);
                        return b && b.GetComponent<GPButtonDockMooring>() ? b : null;
                    };
                    bmr.mooringFront = Bollard(Plugin.MoorFront.Value);
                    bmr.mooringBack = Bollard(Plugin.MoorBack.Value);
                }
            }
            else Plugin.Log.LogWarning("San Juan: no BoatMooringRopes on the prefab - no mooring at spawn");
            var keel = Boat.GetComponent<BoatKeel>();
            if (keel) keel.centerOfMass = new Vector3(0f, -0.75f, 0.75f);
            const float bdBuoyancy = 0.135f, bdMass = 1.80f, bdForm = 0.20f;
            BetterDragRudderScale = RegisterBetterDrag(Boat.name, bdBuoyancy, bdForm, bdMass) ? bdMass : 1f;
            Boat.transform.SetParent(world, true);
            if (anchor) anchor.SetParent(world, true);
            UnityEngine.Object.Destroy(hold);
            Plugin.Log.LogInfo("San Juan spawned at " + pos);
        }

        // ------------------------------------------------------------------ The Tartessian Isles soft patch
        static readonly Vector3 TartessianPos = new Vector3(-55806.812f, -0.45f, 2726.457f);
        const float TartessianHeading = 180.03f;
        static readonly Vector3 TartessianBowBollard = new Vector3(-55802.449f, 2.168f, 2705.802f);
        static readonly Vector3 TartessianSternBollard = new Vector3(-55801.078f, 2.168f, 2743.800f);

        static bool HasTartessianIsles()
        {
            return Type.GetType("TheTartessianIsles.Framework.TartessianIslandManager, TheTartessianIsles") != null;
        }

        static IEnumerator MoorAtTartessian(Transform world, BoatMooringRopes bmr, SaveableObject boatSave)
        {
            float deadline = Time.realtimeSinceStartup + 60f;
            Transform island = null;
            GPButtonDockMooring[] bollards = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (!world || !bmr || !boatSave) yield break;
                if (boatSave.extraSetting) yield break;   // already purchased (loaded from a save): never touch
                if (!island) island = world.Find("tartessian puerto_monteblanco");
                if (island && bmr.ropes != null && bmr.ropes.Length > 0 && bmr.ropes[0] != null)
                {
                    bollards = island.GetComponentsInChildren<GPButtonDockMooring>(true);
                    if (bollards != null && bollards.Length >= 2) break;
                }
                yield return null;
            }
            if (bollards == null || bollards.Length < 2 || !bmr || !boatSave || boatSave.extraSetting)
            {
                Plugin.Log.LogWarning("San Juan: Tartessian mooring timed out or skipped (island=" + (island != null) + ", bollards=" + (bollards != null ? bollards.Length : 0) + ")");
                yield break;
            }
            // wait 2 frames so MooringBuilder & BoatMooringRopes finish initializing springs
            yield return null;
            yield return null;
            if (!bmr || !boatSave || boatSave.extraSetting || bmr.AnyRopeMoored()) yield break;

            Func<Vector3, GPButtonDockMooring> NearestXZ = targetReal =>
            {
                Vector3 wp = Boat.transform.position + (targetReal - TartessianPos);
                GPButtonDockMooring best = null; float bestD = 20f * 20f;
                foreach (var b in bollards)
                {
                    if (!b || !b.spring) continue;
                    float dx = b.transform.position.x - wp.x;
                    float dz = b.transform.position.z - wp.z;
                    float d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = b; }
                }
                return best;
            };
            var front = NearestXZ(TartessianBowBollard);
            var back = NearestXZ(TartessianSternBollard);
            if (!front && !back)
            {
                Plugin.Log.LogWarning("San Juan: Tartessian bollards not found near Puerto Monteblanco pier (total=" + bollards.Length + ")");
                yield break;
            }
            bmr.mooringFront = front ? front.transform : null;
            bmr.mooringBack = back ? back.transform : null;

            // Moor immediately (identical to vanilla BoatMooringRopes.Start before IslandHorizon lowers distant islands):
            // place the coil at sea-level Y under Refs.shiftingWorld; when the player approaches, IslandHorizon raises the
            // bollard back up to sea-level Y and PickupableBoatMooringRope.Update recalculates maxDistance on wake-up.
            Action<GPButtonDockMooring, float> Moor = (bollard, seaLevelY) =>
            {
                if (!bollard || !bollard.spring) return;
                PickupableBoatMooringRope bestRope = null; float bestD = float.MaxValue;
                foreach (var r in bmr.ropes)
                {
                    if (!r || r.IsMoored()) continue;
                    float dx = r.transform.position.x - bollard.transform.position.x;
                    float dz = r.transform.position.z - bollard.transform.position.z;
                    float d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; bestRope = r; }
                }
                if (!bestRope) return;
                bestRope.MoorTo(bollard);
                var p = bollard.transform.position;
                bestRope.transform.position = new Vector3(p.x, seaLevelY, p.z);
                float sqrD = (bestRope.transform.position - Boat.transform.position).sqrMagnitude;
                bestRope.currentRopeLengthSquared = sqrD;
                bollard.spring.maxDistance = Mathf.Sqrt(sqrD);
            };
            Moor(front, TartessianBowBollard.y);
            Moor(back, TartessianSternBollard.y);
            Plugin.Log.LogInfo("San Juan: moored at Puerto Monteblanco (front=" + (front ? front.name : "none") + ", back=" + (back ? back.name : "none") + ")");
        }

        // ------------------------------------------------------------------ game assets by name
        static readonly Dictionary<string, Dictionary<string, UnityEngine.Object>> cache = new Dictionary<string, Dictionary<string, UnityEngine.Object>>();
        static UnityEngine.Object Asset(string kind, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Type t = KindType(kind);
            if (t == null) return null;
            Dictionary<string, UnityEngine.Object> d;
            if (!cache.TryGetValue(kind, out d))
            {
                d = new Dictionary<string, UnityEngine.Object>();
                foreach (var o in Resources.FindObjectsOfTypeAll(t))
                {
                    if (o == null) continue;
                    if (kind == "GameObject" && ((GameObject)o).scene.IsValid()) continue;   // prefabs only
                    string n = o.name.Replace(" (Instance)", "");
                    if (kind == "AudioMixerGroup") { var g = (AudioMixerGroup)o; n = (g.audioMixer ? g.audioMixer.name : "") + "/" + g.name; }
                    if (!d.ContainsKey(n)) d[n] = o;
                }
                cache[kind] = d;
            }
            UnityEngine.Object r; d.TryGetValue(name, out r); return r;
        }

        static Type KindType(string kind)
        {
            switch (kind)
            {
                case "Mesh": return typeof(Mesh);
                case "Material": return typeof(Material);
                case "AudioClip": return typeof(AudioClip);
                case "Font": return typeof(Font);
                case "Avatar": return typeof(Avatar);
                case "Texture2D": return typeof(Texture2D);
                case "GameObject": return typeof(GameObject);
                case "PhysicMaterial": return typeof(PhysicMaterial);
                case "AudioMixerGroup": return typeof(AudioMixerGroup);
                case "AnimatorController": case "RuntimeAnimatorController": return typeof(RuntimeAnimatorController);
                default: return null;
            }
        }

        // ------------------------------------------------------------------ links
        internal static void Links(Transform root, string json)
        {
            int ok = 0, miss = 0, ext = 0;
            var missing = new Dictionary<string, int>();
            foreach (Match m in Regex.Matches(json, "\\{[^{}]*\\}"))
            {
                string s = m.Value;
                string path = Str(s, "path"), comp = Str(s, "comp"), field = Str(s, "field"), kind = Str(s, "kind"), asset = Str(s, "asset");
                int ci = int.Parse(Regex.Match(s, "\"ci\":(\\d+)").Groups[1].Value);
                if (kind == "clone") continue;
                var t = ByPath(root, path); if (t == null) { miss++; continue; }
                var comps = t.GetComponents<Component>().Where(c => c != null && c.GetType().Name == comp).ToArray();
                if (ci >= comps.Length) { miss++; continue; }
                var c0 = comps[ci];
                UnityEngine.Object val;
                if (kind.StartsWith("ext:"))
                {
                    var g = GameObject.Find(asset); ext++;
                    if (g == null) continue;
                    string tn = kind.Substring(4);
                    val = tn == "GameObject" ? (UnityEngine.Object)g : tn == "Transform" ? (UnityEngine.Object)g.transform : g.GetComponents<Component>().FirstOrDefault(x => x && x.GetType().Name == tn);
                }
                else val = Asset(kind, asset);
                if (val == null) { miss++; string k = kind + " " + asset; int n; missing.TryGetValue(k, out n); missing[k] = n + 1; continue; }
                try { if (Apply(c0, field, val)) ok++; else miss++; }
                catch (Exception e) { miss++; L("link " + comp + "." + field + " on " + t.name + ": " + e.Message); }
            }
            L("links: " + ok + " filled, " + miss + " missing, " + ext + " scene refs");
            foreach (var kv in missing.OrderByDescending(x => x.Value).Take(40)) L("  missing " + kv.Key + " x" + kv.Value);
        }

        static bool Apply(Component c, string field, UnityEngine.Object v)
        {
            var mi = Regex.Match(field, "^sharedMaterials\\[(\\d+)\\]$");
            if (mi.Success && c is Renderer)
            {
                var r = (Renderer)c; var ms = r.sharedMaterials; int i = int.Parse(mi.Groups[1].Value);
                if (i >= ms.Length) Array.Resize(ref ms, i + 1);
                ms[i] = v as Material; r.sharedMaterials = ms; return true;
            }
            if (field == "sharedMesh") { if (c is MeshFilter) ((MeshFilter)c).sharedMesh = v as Mesh; else if (c is MeshCollider) ((MeshCollider)c).sharedMesh = v as Mesh; else if (c is SkinnedMeshRenderer) ((SkinnedMeshRenderer)c).sharedMesh = v as Mesh; return true; }
            if (field == "sharedMaterial" && c is Collider) { ((Collider)c).sharedMaterial = v as PhysicMaterial; return true; }
            if (c is AudioSource)
            {
                if (field == "clip") { ((AudioSource)c).clip = v as AudioClip; return true; }
                if (field == "outputAudioMixerGroup") { ((AudioSource)c).outputAudioMixerGroup = v as AudioMixerGroup; return true; }
            }
            if (c is TextMesh && field == "font") { ((TextMesh)c).font = v as Font; return true; }
            if (c is Animator)
            {
                if (field == "runtimeAnimatorController") { ((Animator)c).runtimeAnimatorController = v as RuntimeAnimatorController; return true; }
                if (field == "avatar") { ((Animator)c).avatar = v as Avatar; return true; }
            }
            // game component: field path "a.b[2].c"
            return SetPath(c, field, v);
        }

        static bool SetPath(object o, string path, object v)
        {
            var parts = path.Split('.').Where(p => p.Length > 0).ToArray();
            object cur = o;
            for (int k = 0; k < parts.Length; k++)
            {
                var m = Regex.Match(parts[k], "^(\\w+)(?:\\[(\\d+)\\])?$");
                var f = Fld(cur.GetType(), m.Groups[1].Value);
                if (f == null) return false;
                bool last = k == parts.Length - 1;
                if (m.Groups[2].Success)
                {
                    var list = f.GetValue(cur) as IList; int i = int.Parse(m.Groups[2].Value);
                    if (list == null || i >= list.Count) return false;
                    if (last) { list[i] = v; return true; }
                    cur = list[i];
                }
                else
                {
                    if (last) { f.SetValue(cur, v); return true; }
                    cur = f.GetValue(cur);
                }
                if (cur == null) return false;
            }
            return false;
        }

        static FieldInfo Fld(Type t, string n)
        {
            for (var tt = t; tt != null && tt != typeof(object); tt = tt.BaseType)
            {
                var f = tt.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        static string Str(string s, string key)
        {
            var m = Regex.Match(s, "\"" + key + "\":\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : null;
        }

        static Transform ByPath(Transform r, string path)
        {
            if (string.IsNullOrEmpty(path)) return r;
            var t = r;
            foreach (var s in path.Split('/')) { int i = int.Parse(s); if (i >= t.childCount) return null; t = t.GetChild(i); }
            return t;
        }

        // ------------------------------------------------------------------ flags
        /// 'SJ flag point' transforms (builder, user's FLAGS markers): a copy of a live vanilla cloth flag hangs on each
        /// (Cloth cannot be rebuilt from the template; the dhow large's mast flags are the source)
/// tags in a bundle are TagManager indices of the Unity project -> re-apply them by name (path = sibling indices)
        internal static void Tags(Transform root, string text)
        {
            int ok = 0, bad = 0;
            foreach (var line in text.Split('\n'))
            {
                var p = line.Split('\t'); if (p.Length < 2) continue;
                Transform t = root;
                foreach (var i in p[0].Split(new[] { '/' }, System.StringSplitOptions.RemoveEmptyEntries)) { int k = int.Parse(i); t = t && k < t.childCount ? t.GetChild(k) : null; }
                if (!t) { bad++; continue; }
                try { t.gameObject.tag = p[1].Trim(); ok++; } catch (System.Exception e) { bad++; L("tag " + p[1] + " on " + t.name + ": " + e.Message); }
            }
            L("tags: " + ok + " set, " + bad + " failed");
        }

        /// Replaces AssetBundle-compiled Standard shaders with Sailwind's runtime Standard shader
        /// so fog variants (FOG_LINEAR/EXP/EXP2) and game lighting/depth passes match vanilla ships.
        internal static void FixBundleShaders(Transform root)
        {
            Shader std = Shader.Find("Standard");
            if (std == null)
            {
                foreach (var s in Resources.FindObjectsOfTypeAll<Shader>())
                    if (s && s.name == "Standard") { std = s; break; }
            }
            if (std == null) { L("FixBundleShaders: runtime Standard shader not found"); return; }

            var seen = new HashSet<Material>();
            int fixedCount = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!r) continue;
                var mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !seen.Add(m)) continue;
                    if (m.shader != null && m.shader.name == "Standard" && m.shader != std)
                    {
                        int rq = m.renderQueue;
                        m.shader = std;
                        m.renderQueue = rq;
                        fixedCount++;
                    }
                }
            }
            L("FixBundleShaders: reassigned runtime Standard shader on " + fixedCount + " materials");
        }

        internal static void Flags(Transform root)
        {
            var srcs = Resources.FindObjectsOfTypeAll<Cloth>().Where(c => c && c.gameObject.scene.IsValid() && c.name.StartsWith("flag") && !c.transform.IsChildOf(root)).ToList();
            var src = srcs.FirstOrDefault(c => c.transform.root && c.GetComponentInParent<Mast>() && c.transform.GetComponentInParent<Rigidbody>() && c.transform.GetComponentInParent<Rigidbody>().name.StartsWith("BOAT dhow large"))
                   ?? srcs.FirstOrDefault(c => c.GetComponentInParent<Mast>());
            int n = 0;
            foreach (var pt in root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("SJ flag point")).ToArray())
            {
                if (src == null) break;
                var f = UnityEngine.Object.Instantiate(src.gameObject, pt, false);
                f.name = "flag"; f.transform.localPosition = Vector3.zero; f.transform.localRotation = Quaternion.identity;
                f.transform.localScale = Vector3.one;   // the point already carries the marker's (= the vanilla flag's) scale; the source's own scale doubled it
                n++;
            }
            L("flags: " + n + (src ? " copies of " + src.name + " (" + src.transform.parent.name + ")" : " - no live cloth flag found"));
        }

        // ------------------------------------------------------------------ particles
        internal static void Particles(Transform root)
        {
            var sources = Resources.FindObjectsOfTypeAll<ParticleSystem>().Where(p => p && p.gameObject.scene.IsValid() && !p.transform.IsChildOf(root)).ToList();
            int done = 0, off = 0;
            foreach (var node in root.GetComponentsInChildren<Transform>(true).ToArray())
            {
                if (!node) continue;
                bool needs = node.GetComponent<HullSplash8>() || node.GetComponent<WaveSplashZone>() || node.GetComponent<LitParticles>() || node.name == "splash";
                if (!needs || node.GetComponent<ParticleSystem>()) continue;
                var src = sources.FirstOrDefault(p => p.name == node.name);
                if (src == null && node.GetComponent<HullSplash8>() && node.GetComponent<AudioSource>() && !node.name.StartsWith("hull_splash")) continue;   // audio-only splash nodes
                if (src == null)
                {
                    foreach (var c in new Component[] { node.GetComponent<HullSplash8>(), node.GetComponent<WaveSplashZone>(), node.GetComponent<LitParticles>() })
                        if (c) UnityEngine.Object.DestroyImmediate(c);
                    node.gameObject.SetActive(false); off++; continue;
                }
                var clone = UnityEngine.Object.Instantiate(src.gameObject, node.parent);
                clone.name = node.name; clone.transform.localPosition = node.localPosition; clone.transform.localRotation = node.localRotation;
                clone.transform.localScale = node.localScale; clone.transform.SetSiblingIndex(node.GetSiblingIndex());
                UnityEngine.Object.DestroyImmediate(node.gameObject); done++;
            }
            L("particles: " + done + " nodes from the game's boats, " + off + " without a source (switched off)");
        }

        /// Soft-dependency integration with BetterDrag (com.AugSphere.BetterDrag): registers per-ship
        /// BuoyancyMultiplier / MassMultiplier / FormFactor via ShipDragConfigManager.SetCustomPerformance before
        /// BoatProbes.Start runs. Returns true if BetterDrag is installed and accepted the config.
        internal static bool RegisterBetterDrag(string shipName, float buoyancyMult, float formFactor, float massMult)
        {
            try
            {
                var mgrType = Type.GetType("BetterDrag.ShipConfiguration.ShipDragConfigManager, BetterDrag");
                var dataType = Type.GetType("BetterDrag.ShipConfiguration.ShipDragPerformanceData, BetterDrag");
                if (mgrType == null || dataType == null) return false;
                var setMethod = mgrType.GetMethod("SetCustomPerformance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (setMethod == null) return false;
                // ctor(float? formFactor, float? buoyancyMultiplier, float? viscousDragMultiplier,
                //      float? waveMakingDragMultiplier, float? lengthMultiplier, float? massMultiplier,
                //      DragForceFunction calculateViscousDragForce, DragForceFunction calculateWaveMakingDragForce)
                var ctor = dataType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 8);
                if (ctor == null) return false;
                object data = ctor.Invoke(new object[] { (float?)formFactor, (float?)buoyancyMult, null, null, null, (float?)massMult, null, null });
                setMethod.Invoke(null, new object[] { shipName, data });
                Plugin.Log.LogInfo("BetterDrag soft patch: " + shipName + " -> BuoyancyMultiplier=" + buoyancyMult.ToString("F3") + ", MassMultiplier=" + massMult.ToString("F2") + ", FormFactor=" + formFactor.ToString("F2"));
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("BetterDrag soft patch skipped for " + shipName + ": " + e.Message);
                return false;
            }
        }

        /// Sailwind 0.41+ ShipyardUI requires BoatCustomColors on the boat root (missing it throws NullReferenceException
        /// in UpdatePaintColorButtons and breaks the shipyard cursor). Resolved via reflection so the same DLL also runs
        /// cleanly on Sailwind 0.40 where BoatCustomColors does not exist.
        internal static void AttachCustomColors(GameObject boat, string[] hulls, string[] trims, string[] roofs, string[] masts)
        {
            var ccType = Type.GetType("BoatCustomColors, Assembly-CSharp");
            if (ccType == null || boat.GetComponent(ccType) != null) return;
            var allR = boat.GetComponentsInChildren<MeshRenderer>(true);
            Func<string[], MeshRenderer[]> FindR = (names) =>
                allR.Where(r => r && names.Contains(r.name) && r.sharedMaterial != null).ToArray();

            var hullR = FindR(hulls);
            var trimR = FindR(trims);
            var roofR = FindR(roofs);
            var mastR = FindR(masts);

            var cc = boat.AddComponent(ccType);
            Action<string, object> Set = (fn, val) => { var fi = ccType.GetField(fn, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance); if (fi != null) fi.SetValue(cc, val); };
            Set("mainHulls", hullR);
            Set("trims", trimR);
            Set("upperHulls", new MeshRenderer[0]);
            Set("roofs", roofR);
            Set("masts", mastR);
            Set("mainHullsExtra", new MeshRenderer[0]);

            if (hullR.Length > 0) Set("paintedMainHullMat", new Material(hullR[0].sharedMaterial));
            if (trimR.Length > 0) Set("paintedTrimMat", new Material(trimR[0].sharedMaterial));
            if (roofR.Length > 0) Set("paintedRoofMat", new Material(roofR[0].sharedMaterial));
            if (mastR.Length > 0) Set("paintedMastMat", new Material(mastR[0].sharedMaterial));
        }

        /// The tiller is steered by the game's wheel control (an invisible capsule that GPButtonSteeringWheel rolls about
        /// its own axis), so the tiller mesh cannot sit on it: its outline is forwarded to the tiller and knob.
        /// The windlass and the anchor carry their own meshes (prefab), as vanilla buttons do.
        static void SetupOutlines(Transform boat)
        {
            var all = boat.GetComponentsInChildren<Transform>(true);
            Func<string, GameObject> Find = (n) => { var t = all.FirstOrDefault(x => x && x.name == n); return t ? t.gameObject : null; };
            var tillerCtrl = Find("tiller control");
            if (tillerCtrl)
                tillerCtrl.AddComponent<SJOutlineProxy>().Init(new[] { Find("Tiller"), Find("TillerKnob") }, true);
            // v1.1.2 (Harun backport): hull push trigger outline proxy + clear null sharedMaterials to prevent OutlineEffect NRE
            var pushCtrl = Find("hull (push trigger)");
            if (pushCtrl)
            {
                pushCtrl.layer = 0;
                var mr = pushCtrl.GetComponent<MeshRenderer>();
                if (mr) mr.sharedMaterials = new Material[0];
                foreach (var oldOl in pushCtrl.GetComponents<cakeslice.Outline>()) UnityEngine.Object.DestroyImmediate(oldOl);
                pushCtrl.AddComponent<SJOutlineProxy>().Init(new[] {
                    Find("SJ_Static_hull_exterior"), Find("SJ_Static_walnut"), Find("SJ_Static_keel_dark"),
                    Find("Deckhouse"), Find("DeckhouseTrim")
                }, false);
            }
        }
    }

    /// Mirrors a GoPointerButton's cakeslice.Outline state onto one or more real visual MeshRenderers.
    /// When trackCenter is true (tiller), also keeps the button's world position AND rotation synced with the live
    /// visual tiller mesh so the hitbox remains accurate even at wide rudder angles.
    [DefaultExecutionOrder(500)]
    internal class SJOutlineProxy : MonoBehaviour
    {
        static readonly FieldInfo OutlineField = typeof(GoPointerButton).GetField("outline", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        GoPointerButton btn;
        cakeslice.Outline src;
        readonly List<cakeslice.Outline> targets = new List<cakeslice.Outline>();
        Renderer trackRenderer;
        Quaternion trackRelRot;
        bool trackRotReady;
        bool trackCenter;
        bool inited;

        public void Init(GameObject[] visualTargets, bool followCenter)
        {
            trackCenter = followCenter;
            if (visualTargets == null) return;
            foreach (var go in visualTargets)
            {
                if (!go) continue;
                var mr = go.GetComponent<MeshRenderer>();
                if (!mr) continue;
                if (trackRenderer == null)
                {
                    trackRenderer = mr;
                    trackRelRot = Quaternion.Inverse(mr.transform.rotation) * transform.rotation;
                    trackRotReady = true;
                }
                var ol = go.GetComponent<cakeslice.Outline>() ?? go.AddComponent<cakeslice.Outline>();
                ol.enabled = false;
                targets.Add(ol);
            }
        }

        void LateUpdate()
        {
            if (trackCenter && trackRenderer)
            {
                transform.position = trackRenderer.bounds.center;
                if (trackRotReady) transform.rotation = trackRenderer.transform.rotation * trackRelRot;
            }
            if (!inited && targets.Count > 0)
            {
                btn = GetComponent<GoPointerButton>();
                if (btn != null && OutlineField != null)
                {
                    var dummy = OutlineField.GetValue(btn) as cakeslice.Outline;
                    if (dummy != null)
                    {
                        // Replace GoPointerButton.outline with our real visual mesh outline and destroy the dummy one:
                        // the dummy sits on a hidden empty MeshRenderer (null sharedMaterials), which throws NRE in
                        // cakeslice.OutlineEffect.OnPreRender and aborts drawing ALL outlines!
                        OutlineField.SetValue(btn, targets[0]);
                        dummy.enabled = false;
                        Destroy(dummy);
                        src = targets[0];
                        inited = true;
                    }
                }
            }
            if (src == null) return;
            bool on = src.enabled;
            int col = src.color;
            for (int i = 1; i < targets.Count; i++)
            {
                var o = targets[i];
                if (!o) continue;
                bool want = on && o.gameObject.activeInHierarchy;
                if (o.color != col) o.color = col;
                if (o.enabled != want) o.enabled = want;
            }
        }
    }

    /// San Juan's default sails, installed once right at spawn - like a vanilla prefab that comes with its sails.
    /// A purchased ship's save then replaces them the vanilla way (SaveableBoatCustomization.LoadData removes all
    /// sails and loads the saved ones); nothing is touched after that.
    internal class SJDefaultSails : MonoBehaviour
    {
        bool done;
        internal string who = "San Juan";
        internal SaveSailData[] defaults = Defaults;
        /// a save's customization loaded first: it owns the sails (vanilla LoadData) - no defaults on top
        internal void SaveLoaded() { if (!done) { done = true; Plugin.Log.LogInfo(who + ": save loaded before the default sails - none added"); } }
        /// user 2026-12-05: San Juanito's rig (v1.1.2: minAngle -89 so the lateen swings cleanly on both tacks)
        internal static readonly SaveSailData[] YawlDefaults = new[]
        {
            new SaveSailData { prefabIndex = 2,  mastIndex = 0, installHeight = 2.6f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 12, scaleY = 0.45f, scaleZ = 0.45f },         // 2 small lateen (mast)
            new SaveSailData { prefabIndex = 41, mastIndex = 1, installHeight = 2.9f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 12, scaleY = 0.3010638f, scaleZ = 0.3010638f }, // 41 (forestay)
        };
        static readonly SaveSailData[] Defaults = new[]
        {
            new SaveSailData { prefabIndex = 2,  mastIndex = 0,  installHeight = 12.0f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 17, scaleY = 2.05f, scaleZ = 2.05f }, // 2 SAIL A small lateen (main_R)
            new SaveSailData { prefabIndex = 63, mastIndex = 5,  installHeight = 10.9f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 17, scaleY = 0.95f, scaleZ = 0.95f }, // 63 SAIL A big lateen mizzen (mizzen)
            new SaveSailData { prefabIndex = 6,  mastIndex = 11, installHeight = 16.3f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 17, scaleY = 1.60f, scaleZ = 1.60f }, // 6 SAIL A jib small (Rig_Forestay1_R)
        };
        void Start() { Install(); }
        // PrefabsDirectory.instance is set in its own Start; if that hasn't run yet, retry next frame (long before any save loads)
        void Update() { if (!done) Install(); else enabled = false; }
        void Install()
        {
            if (done || PrefabsDirectory.instance == null || PrefabsDirectory.instance.sails == null) return;
            done = true;
            var masts = GetComponentsInChildren<Mast>(true);
            int added = 0;
            foreach (var sd in defaults)
            {
                if (sd.prefabIndex < 0 || sd.prefabIndex >= PrefabsDirectory.instance.sails.Length) continue;
                var m = masts.FirstOrDefault(x => x.orderIndex == sd.mastIndex);
                if (m && m.sails != null) { m.LoadSail(sd); added++; }
            }
            Plugin.Log.LogInfo(who + ": " + added + " default sails at spawn");
        }
    }

    /// Drops incompatible saved part lists if the part count ever changes.
    [HarmonyLib.HarmonyPatch(typeof(SaveableBoatCustomization), "LoadData")]
    internal static class LoadGuard
    {
        private static void Prefix(SaveableBoatCustomization __instance, SaveBoatCustomizationData data)
        {
            var ds = __instance ? __instance.GetComponentInParent<SJDefaultSails>() : null; if (ds) ds.SaveLoaded();
            if (ShipLoader.Boat == null || __instance.gameObject != ShipLoader.Boat || data == null || data.partActiveOptions == null) return;
            // fewer saved parts = a save from before new parts were appended (e.g. Berth Steps): the game applies the
            // first N and the rest keep their defaults -> keep it; more parts than we have can't be matched -> drop
            if (data.partActiveOptions.Count > ShipLoader.PartCount)
            {
                Plugin.Log.LogWarning("SanJuan: saved part options (" + data.partActiveOptions.Count + ") do not match " + ShipLoader.PartCount + " parts - defaults used");
                data.partActiveOptions = null;
            }
        }

        private static void Postfix(SaveableBoatCustomization __instance)
        {
            if (ShipLoader.Boat == null || !__instance || __instance.gameObject != ShipLoader.Boat) return;
            // v1.1.2 (Harun backport): re-run UpdateControllerAttachments after all sails are positioned so multi-sail
            // masts never shuffle winches on reload (especially with Shipyard Expansion)
            var masts = __instance.GetComponentsInChildren<Mast>(true)
                .Where(m => m && m.sails != null && m.sails.Count > 1)
                .OrderBy(m => m.transform.position.y);
            foreach (var m in masts) m.UpdateControllerAttachments();
        }
    }

    /// v1.1.2 (Harun backport): deterministic sail ordering on San Juan's masts (sorts by GetCurrentInstallHeight
    /// instead of raw transform.position.y which is unpositioned during Mast.LoadSail).
    [HarmonyLib.HarmonyPatch(typeof(Mast), "UpdateSailOrder")]
    internal static class SJMastSailOrderPatch
    {
        static bool Prefix(Mast __instance)
        {
            if (!__instance || !ShipLoader.Boat || !__instance.transform.IsChildOf(ShipLoader.Boat.transform)) return true;
            if (__instance.sails == null || __instance.sails.Count <= 1) return true;
            __instance.sails.RemoveAll(s => s == null);
            __instance.sails.Sort((a, b) =>
            {
                var sa = a.GetComponent<Sail>(); var sb = b.GetComponent<Sail>();
                if (!sa || !sb) return 0;
                int c = sa.GetCurrentInstallHeight().CompareTo(sb.GetCurrentInstallHeight());
                if (c != 0) return c;
                c = sa.squareSail.CompareTo(sb.squareSail);
                if (c != 0) return c;
                c = sa.prefabIndex.CompareTo(sb.prefabIndex);
                if (c != 0) return c;
                return string.CompareOrdinal(a.name, b.name);
            });
            for (int i = 0; i < __instance.sails.Count; i++)
            {
                var sl = __instance.sails[i].GetComponent<Sail>();
                if (sl) sl.mastOrder = i;
            }
            return false;
        }
    }

    /// v1.1.2 (Harun backport): LookUI puts "push" at button.transform.position (near the keel underwater).
    /// Place the prompt in front of the camera for our ships' GPButtonBoatPushCol, like vanilla DockPushCol.
    [HarmonyLib.HarmonyPatch(typeof(LookUI), "ShowLookText")]
    internal static class SJPushLookUIPatch
    {
        static void Postfix(LookUI __instance, GoPointerButton button)
        {
            if (!(button is GPButtonBoatPushCol)) return;
            bool ours = (ShipLoader.Boat && button.transform.IsChildOf(ShipLoader.Boat.transform))
                     || (YawlLoader.Yawl && button.transform.IsChildOf(YawlLoader.Yawl.transform));
            if (!ours || !Camera.main) return;
            var cam = Camera.main.transform;
            __instance.transform.position = cam.position + cam.forward * 1.15f + Vector3.down * 0.15f;
            __instance.transform.LookAt(cam);
        }
    }

    /// v1.1.2: Prevents false swimming-disembark when jumping directly into San Juan's cargo hold (below sea level):
    /// if PlayerEmbarkerNew has embarked == true on our boat and observerMirror is physically inside our embark_col
    /// collider, restore currentSmallCol before PlayerEmbarkerNew.FixedUpdate checks observerSwimming.
    [HarmonyLib.HarmonyPatch(typeof(PlayerEmbarkerNew), "FixedUpdate")]
    internal static class SJHoldEmbarkGuard
    {
        static readonly FieldInfo EmbarkedField = typeof(PlayerEmbarkerNew).GetField("embarked", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo SmallColField = typeof(PlayerEmbarkerNew).GetField("currentSmallCol", BindingFlags.Instance | BindingFlags.NonPublic);
        static Collider sjEmbark, yawlEmbark;

        static void Prefix(PlayerEmbarkerNew __instance)
        {
            if (!__instance || GameState.currentBoat == null || Refs.observerMirror == null) return;
            if (EmbarkedField == null || SmallColField == null) return;
            if (!(bool)EmbarkedField.GetValue(__instance)) return;
            if (SmallColField.GetValue(__instance) != null) return;

            Collider target = null;
            if (ShipLoader.Boat && GameState.currentBoat.parent == ShipLoader.Boat.transform)
            {
                if (!sjEmbark) { var t = GameState.currentBoat.Find("embark_col"); if (t) sjEmbark = t.GetComponent<Collider>(); }
                target = sjEmbark;
            }
            else if (YawlLoader.Yawl && GameState.currentBoat.parent == YawlLoader.Yawl.transform)
            {
                if (!yawlEmbark) { var t = GameState.currentBoat.Find("embark_col"); if (t) yawlEmbark = t.GetComponent<Collider>(); }
                target = yawlEmbark;
            }
            if (!target || !target.enabled || !target.gameObject.activeInHierarchy) return;
            Vector3 pos = Refs.observerMirror.transform.position;
            if ((target.ClosestPoint(pos) - pos).sqrMagnitude < 0.0025f)
                SmallColField.SetValue(__instance, target);
        }
    }

    /// v1.1.2: Scales San Juan's Rudder.rudderPower (+45% turning authority) when the Big Rudder shipyard option is active.
    internal class SJBigRudderPower : MonoBehaviour
    {
        const float BigMult = 1.45f;
        Rudder rud;
        Transform bigVisual;
        float basePower;
        bool lastBig;

        void Start()
        {
            rud = GetComponent<Rudder>();
            if (!rud) { enabled = false; return; }
            basePower = rud.rudderPower;
            if (rud.rudderGraphicsFix) bigVisual = rud.rudderGraphicsFix.Find("Rudder_Big");
            if (!bigVisual) { enabled = false; return; }
            Apply(bigVisual.gameObject.activeInHierarchy);
        }

        void LateUpdate()
        {
            if (!bigVisual || !rud) return;
            bool isBig = bigVisual.gameObject.activeInHierarchy;
            if (isBig != lastBig) Apply(isBig);
        }

        void Apply(bool isBig)
        {
            lastBig = isBig;
            rud.rudderPower = basePower * ShipLoader.BetterDragRudderScale * (isBig ? BigMult : 1f);
        }
    }

    /// Keeps fixed deck gratings (WaistGrating) from opening on bare-hand click, while still exposing
    /// GPButtonTrapdoor so HatchTarp (normal priority) can cover/uncover/repair them with oiled canvas.
    [HarmonyLib.HarmonyPatch(typeof(GPButtonTrapdoor), "OnActivate")]
    internal static class SJFixedGratingPatch
    {
        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.Low)]
        static bool Prefix(GPButtonTrapdoor __instance)
        {
            return __instance == null || __instance.name != "WaistGrating";
        }
    }

    /// Hides the hover outline on WaistGrating unless the player is holding a HatchTarp canvas/oakum or the grating is covered.
    internal class SJGratingOutlineGuard : MonoBehaviour
    {
        static readonly FieldInfo OutlineField = typeof(GoPointerButton).GetField("outline", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        static readonly FieldInfo PointedField = typeof(GoPointerButton).GetField("pointedAtBy", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        GPButtonTrapdoor td;
        cakeslice.Outline ol;

        void LateUpdate()
        {
            if (td == null) td = GetComponent<GPButtonTrapdoor>();
            if (td == null) return;
            if (ol == null && OutlineField != null) ol = OutlineField.GetValue(td) as cakeslice.Outline;
            if (ol == null || !ol.enabled) return;

            // Show outline if covered (HatchTarp sets lookText) or if player is holding oiled canvas / oakum
            if (!string.IsNullOrEmpty(td.lookText)) return;
            var ptr = PointedField != null ? PointedField.GetValue(td) as GoPointer : null;
            if (ptr != null)
            {
                var held = ptr.GetHeldItem();
                if (held != null)
                {
                    string tn = held.GetType().Name;
                    if (tn == "ShipItemTarp" || tn == "ShipItemOakum") return;
                }
            }
            ol.enabled = false;
        }
    }

    /// Clicking either hatch door (CompanionDoor_S or CompanionDoor_P) opens/closes both leaves together.
    [HarmonyLib.HarmonyPatch(typeof(GPButtonHouseDoor), "OnActivate")]
    internal static class SJPairedDoorsPatch
    {
        static bool _syncing;
        static void Postfix(GPButtonHouseDoor __instance)
        {
            if (_syncing || !__instance) return;
            string n = __instance.name;
            if (n != "CompanionDoor_S" && n != "CompanionDoor_P") return;
            string otherName = (n == "CompanionDoor_S") ? "CompanionDoor_P" : "CompanionDoor_S";
            var par = __instance.transform.parent;
            if (!par) return;
            var otherT = par.Find(otherName);
            if (!otherT) return;
            var other = otherT.GetComponent<GPButtonHouseDoor>();
            if (!other || other.IsOpen() == __instance.IsOpen()) return;
            _syncing = true;
            try { other.OnActivate(); }
            finally { _syncing = false; }
        }
    }

    /// GPButtonTrapdoor.Awake() spawns its walkCol directly under WALK SAN JUAN (not under the option's walkColObject),
    /// so when CompanionSlide is disabled (Deckhouse active), its invisible BoxCollider stays active inside the deckhouse.
    /// Keep the runtime walkCol's active state synced with the trapdoor itself.
    internal class SJTrapdoorWalkSync : MonoBehaviour
    {
        static readonly FieldInfo WalkColField = typeof(GPButtonTrapdoor).GetField("walkCol", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        GPButtonTrapdoor td;
        void Awake() { td = GetComponent<GPButtonTrapdoor>(); }
        void Start() { Sync(gameObject.activeInHierarchy); }
        void OnEnable() { Sync(true); }
        void OnDisable() { Sync(false); }
        void Sync(bool on)
        {
            if (td == null) td = GetComponent<GPButtonTrapdoor>();
            if (td == null || WalkColField == null) return;
            var wc = WalkColField.GetValue(td) as Transform;
            if (wc != null && wc.gameObject.activeSelf != on) wc.gameObject.SetActive(on);
        }
    }

    /// A HingeJoint takes the rudder's pose at (re)activation as its zero: switched off while turned (the shipyard does
    /// that), it came back with the limits shifted (turned only to one side). Straighten it whenever it goes off.
    internal class SJRudderReset : MonoBehaviour
    {
        Quaternion straight; bool have;
        void Awake() { straight = transform.localRotation; have = true; }
        void OnDisable()
        {
            if (!have) return;
            transform.localRotation = straight;
            var h = GetComponent<HingeJoint>(); if (h) { var sp = h.spring; sp.targetPosition = 0f; h.spring = sp; }
            var rb = GetComponent<Rigidbody>(); if (rb) { rb.angularVelocity = Vector3.zero; rb.velocity = Vector3.zero; }
        }
    }
}
