using System;
using System.Collections.Generic;
using UnityEngine;

namespace SanJuanShip
{
    /// Shipyard options of the San Juan (replace the donor's BoatCustomParts list):
    ///   0 Mainmast: raked (kit) | vertical                        (mandatory)
    ///   1 Main shrouds: none | both/stbd/port (raked) | both/stbd/port (vertical)   (requires the matching main)
    ///   2 Forestay (masthead -> bowsprit tip): none | raked | vertical
    ///   3 Inner forestay (masthead -> mid bowsprit): none | raked | vertical
    ///   4 Mizzen (+ outrigger, lashing, mast coat): none | mizzen
    ///   5 Mizzen shrouds: none | both | stbd | port               (requires the mizzen)
    /// Visual meshes are children (childOptions) of the options; options of one part never share a child object
    /// (BoatPart.SetOptionEnabled switches the inactive options AFTER the active one), so shared meshes are copied.
    internal static class Options
    {
        public static int PartCount = 6;
        private static Transform model, walk, boat;
        private static Dictionary<string, GameObject> vis;
        private static Action<string> L;

        public static void Build(Transform boatT, Transform modelT, Transform walkT, Dictionary<string, GameObject> visual, Action<string> log)
        {
            boat = boatT; model = modelT; walk = walkT; vis = visual; L = log;
            var parts = boat.GetComponent<BoatCustomParts>();
            if (parts == null) { L("options: no BoatCustomParts on the donor"); return; }

            // donor mast / stay objects reused as game masts
            var mainR = Opt0("structure/mast_main_0"); var mainV = Opt0("structure/mast_main_1");
            var miz = Opt0("structure/mast_mizzen_1__raked");
            var f1R = Opt0("forestay_main0-bowsprit"); var f2R = Opt0("forestay_main0top-bowsprit");
            var f1V = Opt0("forestay_main1-bowsprit"); var f2V = Opt0("forestay_main1top-bowsprit");
            var reused = new HashSet<GameObject> { mainR.gameObject, mainV.gameObject, miz.gameObject, f1R.gameObject, f2R.gameObject, f1V.gameObject, f2V.gameObject };

            // the inner forestays get their own winches (the donor's two stays of a variant were exclusive)
            OwnWinches(f2R.GetComponent<Mast>(), "f2R"); OwnWinches(f2V.GetComponent<Mast>(), "f2V");

            // switch off everything of the donor's old parts that we do not reuse
            int off = 0;
            foreach (var p in parts.availableParts)
                foreach (var o in p.partOptions)
                {
                    if (o == null || reused.Contains(o.gameObject)) continue;
                    if (o.transform.IsChildOf(boat)) { o.gameObject.SetActive(false); off++; }
                    if (o.walkColObject && o.walkColObject.transform.IsChildOf(walk)) o.walkColObject.SetActive(false);
                    if (o.childOptions != null) foreach (var c in o.childOptions) if (c && c.transform.IsChildOf(boat)) c.SetActive(false);
                }
            L("options: donor option objects switched off: " + off);

            var list = new List<BoatPart>();
            // 0 main mast
            Set(mainR, "Mainmast (raked)", 4000, 2000, 200, Kids("MainMast", "MastCoat_Main_R"));
            Set(mainV, "Mainmast (vertical)", 4000, 2000, 200, Kids("MainMast_V", "MastCoat_Main_V"));
            list.Add(Part(0, 0, mainR, mainV));
            // 1 main shrouds
            list.Add(Part(1, 1, None("(No Main Shrouds)"),
                New("Main Shrouds (raked)", 1200, 600, 20, Kids("Rig_MainCollars_R", "Rig_MainShroudsAft_S_R", "Rig_MainShroudsAft_P_R"), mainR),
                New("Main Shrouds Starboard (raked)", 700, 350, 10, Kids("Rig_MainCollars_R", "Rig_MainShrouds_S_R"), mainR),
                New("Main Shrouds Port (raked)", 700, 350, 10, Kids("Rig_MainCollars_R", "Rig_MainShrouds_P_R"), mainR),
                New("Main Shrouds (vertical)", 1200, 600, 20, Kids("Rig_MainCollars_V", "Rig_MainShroudsAft_S_V", "Rig_MainShroudsAft_P_V"), mainV),
                New("Main Shrouds Starboard (vertical)", 700, 350, 10, Kids("Rig_MainCollars_V", "Rig_MainShrouds_S_V"), mainV),
                New("Main Shrouds Port (vertical)", 700, 350, 10, Kids("Rig_MainCollars_V", "Rig_MainShrouds_P_V"), mainV)));
            // 2 forestay to the tip
            Set(f1R, "Forestay (raked main)", 1500, 800, 15, Kids("Rig_Forestay1_R"), mainR);
            Set(f1V, "Forestay (vertical main)", 1500, 800, 15, Kids("Rig_Forestay1_V"), mainV);
            list.Add(Part(1, 1, None("(No Forestay)"), f1R, f1V));
            // 3 inner forestay
            Set(f2R, "Inner Forestay (raked main)", 1300, 700, 12, Kids("Rig_Forestay2_R"), mainR);
            Set(f2V, "Inner Forestay (vertical main)", 1300, 700, 12, Kids("Rig_Forestay2_V"), mainV);
            list.Add(Part(1, 0, None("(No Inner Forestay)"), f2R, f2V));
            // 4 mizzen
            Set(miz, "Mizzen Mast", 3000, 1500, 120, Kids("MizzenMast", "MizzenOutrigger", "MastCoat_Mizzen", "Rig_MizzenLashing"));
            list.Add(Part(0, 1, None("(No Mizzen)"), miz));
            // 5 mizzen shrouds
            list.Add(Part(1, 1, None("(No Mizzen Shrouds)"),
                New("Mizzen Shrouds", 900, 450, 12, Kids("Rig_MizzenCollars", "Rig_MizzenShrouds_S", "Rig_MizzenShrouds_P"), miz),
                New("Mizzen Shrouds Starboard", 500, 250, 6, Kids("Rig_MizzenCollars", "Rig_MizzenShrouds_S"), miz),
                New("Mizzen Shrouds Port", 500, 250, 6, Kids("Rig_MizzenCollars", "Rig_MizzenShrouds_P"), miz)));

            // 6 cabin access (81/82): deckhouse (original opening, *_House decks) | historic companion (slot, sill, lid, doors)
            //   each option owns its visuals directly (nothing shared) and its own walk group (filled by AccessWalk)
            AccHouse = New("Deckhouse", 2500, 1200, 300, Objs(AccessVisual(true)));
            AccHist = New("Historic Companion", 1500, 800, 150, Objs(AccessVisual(false)));
            list.Add(Part(2, 0, AccHouse, AccHist));

            parts.availableParts = list;
            PartCount = list.Count;
            // the masters of the copied meshes stay hidden: only option children are shown
            foreach (var n in new[] { "MainMast", "MainMast_V", "MastCoat_Main_R", "MastCoat_Main_V", "MizzenMast", "MizzenOutrigger", "MastCoat_Mizzen",
                                      "Rig_MizzenLashing", "Rig_MainCollars_R", "Rig_MainShrouds_S_R", "Rig_MainShrouds_P_R", "Rig_MainCollars_V",
                                      "Rig_MainShrouds_S_V", "Rig_MainShrouds_P_V", "Rig_Forestay1_R", "Rig_Forestay1_V", "Rig_Forestay2_R",
                                      "Rig_Forestay2_V", "Rig_MizzenCollars", "Rig_MizzenShrouds_S", "Rig_MizzenShrouds_P" })
            { GameObject g; if (vis.TryGetValue(n, out g)) g.SetActive(false); }
            // everything else option-like that this test build has no option for (main A, foremast, aft shrouds ...)
            foreach (var kv in vis)
                if ((kv.Key.StartsWith("Rig_") && kv.Key != "Rig_Bowsprit") || kv.Key.StartsWith("MastCoat_") || kv.Key.StartsWith("ForeMast") || (kv.Key.StartsWith("MainMast") && kv.Key != "MainMastStep"))
                    if (kv.Value.transform.parent != null && !kv.Value.name.Contains("(opt")) kv.Value.SetActive(false);
            L("options: " + list.Count + " parts, " + CountOptions(list) + " options");
        }

        public static BoatPartOption AccHouse, AccHist;
        static readonly string[] AccDecks = { "DeckMain", "Quarterdeck", "QuarterdeckBreak", "CompanionFrame", "Companion_Ladder", "Companion_LadderSteps" };   // steps: walk only (83)
        static string[] AccessVisual(bool house)
        {
            var l = new List<string>();
            foreach (var d in AccDecks) l.Add(house ? d + "_House" : d);
            if (house) l.AddRange(new[] { "Deckhouse", "DeckhouseTrim", "DeckhouseDoor", "DeckhouseDoorPintles", "DeckhouseWindows" });
            else l.AddRange(new[] { "CompanionHatch", "CompanionSlide", "CompanionDoor_S", "CompanionDoor_P", "CompanionSill" });
            return l.ToArray();
        }

        /// visual objects themselves (not copies): used by exactly one option
        private static GameObject[] Objs(string[] names)
        {
            var res = new List<GameObject>();
            foreach (var n in names) { GameObject g; if (vis.TryGetValue(n, out g)) res.Add(g); else L("options: missing visual " + n); }
            return res.ToArray();
        }

        /// after the walk twin is loaded: move each variant's walk colliders into its option's walk group
        public static void AccessWalk(Transform walkInstance)
        {
            if (AccHouse == null) return;
            int n = 0;
            foreach (var house in new[] { true, false })
            {
                var grp = (house ? AccHouse : AccHist).walkColObject.transform;
                foreach (var name in AccessVisual(house))
                {
                    var t = FindDeep(walkInstance, name);
                    if (t == null) continue;
                    t.SetParent(grp, true); n++;
                }
            }
            L("options: cabin access walk colliders grouped: " + n);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var r = FindDeep(c, name); if (r) return r; }
            return null;
        }

        private static int CountOptions(List<BoatPart> l) { int n = 0; foreach (var p in l) n += p.partOptions.Count; return n; }

        private static BoatPartOption Opt0(string path)
        {
            var t = model.Find(path);
            if (t == null) throw new Exception("donor object not found: " + path);
            var o = t.GetComponent<BoatPartOption>() ?? t.gameObject.AddComponent<BoatPartOption>();
            return o;
        }

        private static BoatPart Part(int category, int active, params BoatPartOption[] opts)
        {
            return new BoatPart { category = category, activeOption = active, partOptions = new List<BoatPartOption>(opts) };
        }

        private static void Set(BoatPartOption o, string name, int price, int install, int mass, GameObject[] kids, params BoatPartOption[] requires)
        {
            o.optionName = name; o.basePrice = price; o.installCost = install; o.mass = mass;
            o.requires = new List<BoatPartOption>(requires); o.requiresDisabled = new List<BoatPartOption>();
            o.childOptions = kids; o.canInstall = true;
            if (o.walkColObject == null) o.walkColObject = WalkStub(o.name);
        }

        private static BoatPartOption New(string name, int price, int install, int mass, GameObject[] kids, params BoatPartOption[] requires)
        {
            var go = new GameObject("SJ option " + name);
            go.transform.SetParent(model, false);
            var o = go.AddComponent<BoatPartOption>();
            Set(o, name, price, install, mass, kids, requires);
            return o;
        }

        private static BoatPartOption None(string name) { return New(name, 0, 0, 0, new GameObject[0]); }

        private static GameObject WalkStub(string name)
        {
            var g = new GameObject("SJ walk " + name); g.transform.SetParent(walk, false); g.layer = walk.gameObject.layer; return g;   // layer 8: see Builder (embark check)
        }

        /// copies of the exported meshes for one option (same mesh + materials, own GameObject)
        private static GameObject[] Kids(params string[] names)
        {
            var res = new List<GameObject>();
            foreach (var n in names)
            {
                GameObject src;
                if (!vis.TryGetValue(n, out src)) { L("options: missing visual " + n); continue; }
                var c = UnityEngine.Object.Instantiate(src, src.transform.parent);
                c.name = n + " (option)";
                c.SetActive(true);
                res.Add(c);
            }
            return res.ToArray();
        }

        private static void OwnWinches(Mast m, string tag)
        {
            if (m == null) return;
            m.leftAngleWinch = CloneAll(m.leftAngleWinch, tag);
            m.rightAngleWinch = CloneAll(m.rightAngleWinch, tag);
            m.reefWinch = CloneAll(m.reefWinch, tag);
        }

        private static GPButtonRopeWinch[] CloneAll(GPButtonRopeWinch[] src, string tag)
        {
            if (src == null) return src;
            var r = new GPButtonRopeWinch[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                if (src[i] == null) continue;
                var g = UnityEngine.Object.Instantiate(src[i].gameObject, src[i].transform.parent);
                g.name = src[i].name + " " + tag;
                r[i] = g.GetComponent<GPButtonRopeWinch>();
                Winches[g.name] = g.transform;
            }
            return r;
        }

        public static readonly Dictionary<string, Transform> Winches = new Dictionary<string, Transform>();
    }
}
