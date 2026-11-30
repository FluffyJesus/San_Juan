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
        static readonly StringBuilder log = new StringBuilder();
        static void L(string s) { log.AppendLine(s); }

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
            for (int i = 0; i <= 5; i++)
                if (SaveLoadManager.instance != null && SaveLoadManager.instance.GetObject(index + i) != null)
                    L("WARNING: save slot " + (index + i) + " already used by " + SaveLoadManager.instance.GetObject(index + i).name);
            L("save slots: boat " + index + ", ropes " + (index + 1) + ".." + (index + k - 1) + ", anchor " + (index + 5));
            var pb = Boat.GetComponent<PurchasableBoat>(); if (pb) pb.price = Plugin.ShipPrice.Value;
            L("price " + Plugin.ShipPrice.Value);
            var parts = Boat.GetComponent<BoatCustomParts>(); if (parts) PartCount = parts.availableParts.Count;

            if (tagsTa) Tags(Boat.transform, tagsTa.text); else L("NO SANJUAN_tags.txt in the bundle - tags will be wrong (rebuild the ship prefab)");
            if (linksTa) Links(Boat.transform, linksTa.text);
            // every font's material is called 'Font Material' -> the name lookup could take another font's atlas (garbled
            // purchase text): a TextMesh renders with its OWN font's material
            foreach (var tm in Boat.GetComponentsInChildren<TextMesh>(true))
                if (tm.font) { var r = tm.GetComponent<MeshRenderer>(); if (r) r.sharedMaterial = tm.font.material; }
            Particles(Boat.transform);
            Flags(Boat.transform);
            foreach (var rd in Boat.GetComponentsInChildren<Rudder>(true)) rd.gameObject.AddComponent<SJRudderReset>();
            foreach (var td in Boat.GetComponentsInChildren<GPButtonTrapdoor>(true))
            {
                td.gameObject.AddComponent<SJTrapdoorWalkSync>();
                if (td.name == "WaistGrating") td.gameObject.AddComponent<SJGratingOutlineGuard>();
            }
            SetupOutlines(Boat.transform);
            foreach (var t in Boat.GetComponentsInChildren<Transform>(true).Where(t => t.name == "SJ sheet att").ToList())
                t.gameObject.AddComponent<SJSheetBlockSwitch>().Init(Boat.transform);
            AttachCustomColors(Boat);

            var islName = Plugin.SpawnIsland.Value;
            var isl = (string.IsNullOrEmpty(islName) || islName == "WORLD") ? null : world.Find(islName);
            Vector3 pos; Quaternion rot;
            if (islName == "WORLD")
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
                walk.localPosition = new Vector3(-650f, 0f, -200f); walk.localRotation = Quaternion.identity;
            }
            // home poses (boat-local) of the anchor and the mooring coils: a save from an earlier (broken) build may have put
            // them anywhere - SJHomeGuard brings them back once loading is over
            var guard = Boat.AddComponent<SJHomeGuard>();
            if (anchor) guard.Add(anchor, Boat.transform);
            foreach (var r in Boat.GetComponentsInChildren<PickupableBoatMooringRope>(true)) guard.Add(r.transform, Boat.transform);
            Boat.AddComponent<SJDefaultSails>();
            // mooring at the spawn pier the vanilla way (as OldChronian does): the game's BoatMooringRopes.Start puts the
            // nearest coil on each of these bollards, and the coil's OnTriggerEnter moors it
            var bmr = Boat.GetComponentInChildren<BoatMooringRopes>(true);
            if (bmr)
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
            else Plugin.Log.LogWarning("San Juan: no BoatMooringRopes on the prefab - no mooring at spawn");
            Boat.transform.SetParent(world, true);
            if (anchor) anchor.SetParent(world, true);
            UnityEngine.Object.Destroy(hold);
            Plugin.Log.LogInfo("San Juan spawned at " + pos);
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
        static void Links(Transform root, string json)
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
        static void Tags(Transform root, string text)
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

        static void Flags(Transform root)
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
        static void Particles(Transform root)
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

        /// Sailwind 0.41+ ShipyardUI requires BoatCustomColors on the boat root (missing it throws NullReferenceException
        /// in UpdatePaintColorButtons and breaks the shipyard cursor). Resolved via reflection so the same DLL also runs
        /// cleanly on Sailwind 0.40 where BoatCustomColors does not exist.
        static void AttachCustomColors(GameObject boat)
        {
            var ccType = Type.GetType("BoatCustomColors, Assembly-CSharp");
            if (ccType == null || boat.GetComponent(ccType) != null) return;
            var allR = boat.GetComponentsInChildren<MeshRenderer>(true);
            Func<string[], MeshRenderer[]> FindR = (names) =>
                allR.Where(r => r && names.Contains(r.name) && r.sharedMaterial != null).ToArray();

            var hullR = FindR(new[] { "SJ_Static_hull_exterior" });
            var trimR = FindR(new[] { "SJ_Static_walnut" });
            var roofR = FindR(new[] { "Deckhouse" });
            var mastR = FindR(new[] { "MainMast", "MainMast_V", "MainMast_A", "ForeMast_R", "ForeMast_V", "MizzenMast", "Bowsprit", "MizzenOutrigger" });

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

        /// Forwards GoPointerButton hover/active outlines from invisible control nodes onto our actual visual meshes
        /// (tiller + knob, windlass barrel + coil, and anchor).
        static void SetupOutlines(Transform boat)
        {
            var all = boat.GetComponentsInChildren<Transform>(true);
            Func<string, GameObject> Find = (n) => { var t = all.FirstOrDefault(x => x && x.name == n); return t ? t.gameObject : null; };
            var tillerCtrl = Find("tiller control");
            if (tillerCtrl)
                tillerCtrl.AddComponent<SJOutlineProxy>().Init(new[] { Find("Tiller"), Find("TillerKnob") }, true);
            var winch = Find("anchor winch");
            if (winch)
                winch.AddComponent<SJOutlineProxy>().Init(new[] { Find("WindlassBarrel"), Find("WindlassCoil") }, false);
            var anchor = Find("anchor (san juan)");
            if (anchor)
                anchor.AddComponent<SJOutlineProxy>().Init(new[] { Find("Anchor") }, false);
        }
    }

    /// Mirrors a GoPointerButton's cakeslice.Outline state onto one or more real visual MeshRenderers.
    /// When trackCenter is true (tiller), also keeps the button's world position centered on the live visual mesh.
    internal class SJOutlineProxy : MonoBehaviour
    {
        static readonly FieldInfo OutlineField = typeof(GoPointerButton).GetField("outline", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        GoPointerButton btn;
        cakeslice.Outline src;
        readonly List<cakeslice.Outline> targets = new List<cakeslice.Outline>();
        Renderer trackRenderer;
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
                if (trackRenderer == null) trackRenderer = mr;
                var ol = go.GetComponent<cakeslice.Outline>() ?? go.AddComponent<cakeslice.Outline>();
                ol.enabled = false;
                targets.Add(ol);
            }
        }

        void LateUpdate()
        {
            if (trackCenter && trackRenderer)
                transform.position = trackRenderer.bounds.center;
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
                if (o.color != col) o.color = col;
                if (o.enabled != on) o.enabled = on;
            }
        }
    }

    /// Main mast A (aft): its lateen sheet block stands in one of two places - with the deckhouse or with the historic
    /// companion (user). The mast's midRopeAtt is this empty; it follows the block of the active access option.
    internal class SJSheetBlockSwitch : MonoBehaviour
    {
        Transform house, hist; GameObject houseOpt;
        public void Init(Transform boat)
        {
            house = transform.parent.Find("sheet block house"); hist = transform.parent.Find("sheet block hist");
            var o = boat.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "option Deckhouse");
            houseOpt = o ? o.gameObject : null;
            if (!house || !hist || !houseOpt) Plugin.Log.LogWarning("SJSheetBlockSwitch: missing " + (!house ? "house block " : "") + (!hist ? "hist block " : "") + (!houseOpt ? "option Deckhouse" : ""));
        }
        void LateUpdate()
        {
            if (!house || !hist) return;
            bool h = !houseOpt || houseOpt.activeSelf;
            if (house.gameObject.activeSelf != h) house.gameObject.SetActive(h);
            if (hist.gameObject.activeSelf == h) hist.gameObject.SetActive(!h);
            var a = (h ? house : hist).Find("att mainmast angle");
            if (a) transform.position = a.position;
        }
    }

    /// Installs San Juan's baked default sails (exact prefabs, heights, color, and scales from the user's setup)
    /// when the ship is freshly spawned / unpurchased (i.e. no saved sails were loaded by SaveLoadManager).
    internal class SJDefaultSails : MonoBehaviour
    {
        bool done;
        float wait = 0.5f;
        static readonly SaveSailData[] Defaults = new[]
        {
            new SaveSailData { prefabIndex = 2,  mastIndex = 0,  installHeight = 12.0f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 17, scaleY = 2.05f, scaleZ = 2.05f }, // 2 SAIL A small lateen (main_R)
            new SaveSailData { prefabIndex = 63, mastIndex = 5,  installHeight = 10.9f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 17, scaleY = 0.95f, scaleZ = 0.95f }, // 63 SAIL A big lateen mizzen (mizzen)
            new SaveSailData { prefabIndex = 6,  mastIndex = 11, installHeight = 16.3f, minAngle = -89f, maxAngle = 89f, health = 100f, sailColor = 17, scaleY = 1.60f, scaleZ = 1.60f }, // 6 SAIL A jib small (Rig_Forestay1_R)
        };
        void Update()
        {
            if (done || GameState.currentlyLoading || GameState.justStarted) return;
            if (PrefabsDirectory.instance == null || PrefabsDirectory.instance.sails == null) return;
            wait -= Time.deltaTime; if (wait > 0f) return;
            done = true;
            var so = GetComponent<SaveableObject>();
            if (so != null && so.extraSetting) return; // purchased: its rig is the player's (even with no sails at all)
            var masts = GetComponentsInChildren<Mast>(true);
            if (masts.Any(m => m.sails != null && m.sails.Count > 0)) return; // save already loaded custom sails
            int added = 0;
            foreach (var sd in Defaults)
            {
                if (sd.prefabIndex < 0 || sd.prefabIndex >= PrefabsDirectory.instance.sails.Length) continue;
                var m = masts.FirstOrDefault(x => x.orderIndex == sd.mastIndex);
                if (m && m.gameObject.activeInHierarchy)
                {
                    m.LoadSail(sd);
                    added++;
                }
            }
            Plugin.Log.LogInfo("San Juan: installed " + added + " default sails (small lateen, big lateen mizzen, small jib)");
        }
    }

    /// Drops incompatible saved part lists if the part count ever changes.
    [HarmonyLib.HarmonyPatch(typeof(SaveableBoatCustomization), "LoadData")]
    internal static class LoadGuard
    {
        private static void Prefix(SaveableBoatCustomization __instance, SaveBoatCustomizationData data)
        {
            if (ShipLoader.Boat == null || __instance.gameObject != ShipLoader.Boat || data == null || data.partActiveOptions == null) return;
            // fewer saved parts = a save from before new parts were appended (e.g. Berth Steps): the game applies the
            // first N and the rest keep their defaults -> keep it; more parts than we have can't be matched -> drop
            if (data.partActiveOptions.Count > ShipLoader.PartCount)
            {
                Plugin.Log.LogWarning("SanJuan: saved part options (" + data.partActiveOptions.Count + ") do not match " + ShipLoader.PartCount + " parts - defaults used");
                data.partActiveOptions = null;
            }
        }
    }

    /// Prevents San Juan's own anchor / mooring ropes / internal triggers from triggering false bottom-scrape sounds on waves.
    [HarmonyLib.HarmonyPatch(typeof(BoatImpactSounds))]
    internal static class SJImpactSoundFilterPatch
    {
        static bool IsOwnPart(Collider c)
        {
            if (c == null || ShipLoader.Boat == null) return false;
            var bt = ShipLoader.Boat.transform;
            if (c.transform.IsChildOf(bt)) return true;
            if (c.name == "anchor (san juan)" || c.GetComponentInParent<PickupableBoatMooringRope>() != null) return true;
            return false;
        }

        [HarmonyLib.HarmonyPostfix]
        [HarmonyLib.HarmonyPatch("IsScraping")]
        static void PostfixScrape(BoatImpactSounds __instance, ref Collider __result)
        {
            if (__result == null || ShipLoader.Boat == null || !__instance.transform.IsChildOf(ShipLoader.Boat.transform)) return;
            if (__result.isTrigger || IsOwnPart(__result)) __result = null;
        }

        [HarmonyLib.HarmonyPrefix]
        [HarmonyLib.HarmonyPatch("Impact")]
        static bool PrefixImpact(BoatImpactSounds __instance, Collision collision)
        {
            if (collision == null || ShipLoader.Boat == null || !__instance.transform.IsChildOf(ShipLoader.Boat.transform)) return true;
            if (IsOwnPart(collision.collider)) return false;
            return true;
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

    /// After the save has been applied: an anchor / mooring coil more than 40 m from its home on the boat goes home.
    internal class SJHomeGuard : MonoBehaviour
    {
        readonly List<Transform> items = new List<Transform>(); readonly List<Vector3> homeP = new List<Vector3>(); readonly List<Quaternion> homeR = new List<Quaternion>();
        float wait = 3f; bool done;
        public void Add(Transform t, Transform boat)
        {
            items.Add(t); homeP.Add(boat.InverseTransformPoint(t.position)); homeR.Add(Quaternion.Inverse(boat.rotation) * t.rotation);
            homeParent.Add(t.parent);
        }
        readonly List<Transform> homeParent = new List<Transform>();
        void Update()
        {
            if (done || GameState.currentlyLoading) return;
            wait -= Time.deltaTime; if (wait > 0) return;
            done = true;
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i]; if (!t) continue;
                var home = transform.TransformPoint(homeP[i]);
                // a dropped anchor legitimately lies up to its chain length (50 m) away: never touch a set anchor,
                // and for a loose one only a distance no chain can reach means a broken save
                var anc = t.GetComponent<Anchor>();
                if (anc && anc.IsSet()) continue;
                // a moored line lies at its bollard (MoorTo moves it there and parents it to the shifting world):
                // pulling it aboard while the dock spring still holds the boat lost it altogether
                var rope = t.GetComponent<PickupableBoatMooringRope>();
                if (rope && rope.IsMoored()) continue;
                float lim = anc ? 120f : 40f;
                float d2 = (t.position - home).sqrMagnitude;
                if (d2 < lim * lim) continue;
                Plugin.Log.LogInfo("San Juan: " + t.name + " is " + Mathf.Sqrt(d2).ToString("0") + " m from its place on board (old save) - put back on board");
                if (rope)
                {
                    // a line saved as moored hangs under the shifting world: back under its coil holder, unmoored
                    if (homeParent[i] && t.parent != homeParent[i]) t.SetParent(homeParent[i], true);
                    rope.ResetRopePos();
                    var rso = t.GetComponent<SaveableObject>(); if (rso) rso.extraSetting = false;
                }
                else { t.position = home; t.rotation = transform.rotation * homeR[i]; }
                var rb = t.GetComponent<Rigidbody>(); if (rb) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            }
        }
    }
}
