using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace SanJuanShip
{
    /// San Juanito (the yawl, San Juan's boat). Prefab Assets/SanJuan/YAWL.prefab (Unity: San Juan / Build YAWL prefab).
    /// It always exists (its SaveableObject must register before any save loads) but is switched OFF while it lies on San
    /// Juan's deck: the deck shows the stowed model (San Juan's shipyard option 'San Juanito'). The launch coil of that
    /// option (SJYawlCoil) launches it at the launch point and takes it back aboard. 'Launched' is kept the vanilla way:
    /// in the coil's SaveableObject.extraSetting (slot ship+12, position not loaded).
    /// Slots: boat ship+6, mooring ropes +7..+10, grapnel +11 (vanilla: ropes boat+1..+4, anchor +5).
    internal static class YawlLoader
    {
        public static GameObject Yawl;
        public static bool Launched;
        static Transform walk, anchor, launchPoint, stowed;
        static Vector3 anchorLocalPos; static Quaternion anchorLocalRot;
        static SaveableObject coilSave;
        static SJYawlCoil coil;
        static SJGrapnelStow stow;
        static Rigidbody sjRb;
        static Transform sjWalk;
        static Collider[] stowedWalkCols = new Collider[0];
        const float RecoverDistance = 25f;   // from San Juan's centre, as the user's OldChronianDinghy (MaxDistance 25)
        internal static Transform Walk { get { return walk; } }

        static void L(string s) { Plugin.Log.LogInfo("San Juanito: " + s); }

        public static void Build(Transform world, GameObject sj)
        {
            try { BuildInner(world, sj); }
            catch (Exception e) { Plugin.Log.LogError("San Juanito failed: " + e); }
        }

        static void BuildInner(Transform world, GameObject sj)
        {
            var bundle = SJBundle.Get(ShipLoader.L);
            if (bundle == null) return;
            var prefab = bundle.LoadAsset<GameObject>("Assets/SanJuan/YAWL.prefab");
            var linksTa = bundle.LoadAsset<TextAsset>("Assets/SanJuan/YAWL_links.json");
            var tagsTa = bundle.LoadAsset<TextAsset>("Assets/SanJuan/YAWL_tags.txt");
            if (prefab == null) { L("YAWL.prefab not in the bundle - no yawl"); return; }
            var all = sj.GetComponentsInChildren<Transform>(true);
            launchPoint = all.FirstOrDefault(t => t.name == "SJ yawl launch point");
            stowed = all.FirstOrDefault(t => t.name == "YAWL_STOWED");
            var coilT = all.FirstOrDefault(t => t.name == "SJ yawl launch coil");
            coilSave = coilT ? coilT.GetComponent<SaveableObject>() : null;
            coil = coilT ? coilT.GetComponent<SJYawlCoil>() : null;
            sjRb = sj.GetComponent<Rigidbody>();
            // the stowed yawl's walk colliders on San Juan (builder: under her walk twin, switched with the shipyard
            // option) - off while the yawl is in the water, else an invisible yawl stays on the deck
            var wcs = GameObject.Find("walk cols");
            var sw = wcs ? wcs.transform.Find("WALK SAN JUAN/options WALK/walk San Juanito") : null;
            sjWalk = wcs ? wcs.transform.Find("WALK SAN JUAN") : null;
            stowedWalkCols = sw ? sw.GetComponentsInChildren<Collider>(true) : new Collider[0];
            if (!sw) L("San Juan's walk has no 'options WALK/walk San Juanito' - stowed yawl walk colliders not switched");
            if (!launchPoint || !coilSave) { L("San Juan has no yawl option (launch point / coil) - rebuild SANJUAN.prefab; no yawl"); return; }

            int index = Plugin.ShipIndex.Value + 6;
            for (int i = 0; i <= 5; i++)
                if (SaveLoadManager.instance != null && SaveLoadManager.instance.GetObject(index + i) != null)
                { L("save slot " + (index + i) + " is taken by " + SaveLoadManager.instance.GetObject(index + i).name + " - no yawl"); return; }

            var hold = new GameObject("San Juanito hold"); hold.SetActive(false);
            Yawl = UnityEngine.Object.Instantiate(prefab, hold.transform);
            Yawl.name = "BOAT SAN JUANITO (" + index + ")";
            var so = Yawl.GetComponent<SaveableObject>(); so.sceneIndex = index;
            so.extraSetting = true;   // owned with San Juan: 'purchased' (vanilla flag) - saves, loads, winches work
            anchor = Yawl.transform.Find("anchor (san juanito)");
            // vanilla layout (like San Juan): ropes boat+1..+4 - MooringSet.Awake sets them so anyway - anchor +5
            var asv = anchor ? anchor.GetComponent<SaveableObject>() : null; if (asv) asv.sceneIndex = index + 5;
            int k = 1;
            foreach (var r in Yawl.GetComponentsInChildren<PickupableBoatMooringRope>(true))
            { var rs = r.GetComponent<SaveableObject>(); if (rs) rs.sceneIndex = index + k++; }
            var pb = Yawl.GetComponent<PurchasableBoat>(); if (pb) pb.price = 0;

            if (tagsTa) ShipLoader.Tags(Yawl.transform, tagsTa.text); else L("no YAWL_tags.txt in the bundle");
            if (linksTa) ShipLoader.Links(Yawl.transform, linksTa.text); else L("no YAWL_links.json in the bundle");
            ShipLoader.FixBundleShaders(Yawl.transform);
            ShipLoader.Particles(Yawl.transform);
            ShipLoader.Flags(Yawl.transform);   // the tiny masthead flag (builder 'SJ flag point')
            foreach (var rd in Yawl.GetComponentsInChildren<Rudder>(true)) rd.gameObject.AddComponent<SJRudderReset>();
            foreach (var h in Yawl.GetComponentsInChildren<BoatHorizon>(true))
                if (h.sails == null || h.sails.Any(s => s == null)) h.sails = new HingeJoint[0];
            var yall = Yawl.GetComponentsInChildren<Transform>(true);
            var tc = yall.FirstOrDefault(t => t.name == "tiller control");
            var tl = yall.FirstOrDefault(t => t.name == "Yawl_Tiller");
            if (tc && tl) tc.gameObject.AddComponent<SJOutlineProxy>().Init(new[] { tl.gameObject }, true);
            // v1.1.2 (Harun backport): clear null sharedMaterials on yawl push trigger + forward outline to exterior hull
            var ypush = yall.FirstOrDefault(t => t.name == "hull (push trigger)");
            if (ypush)
            {
                ypush.gameObject.layer = 0;
                var mr = ypush.GetComponent<MeshRenderer>();
                if (mr) mr.sharedMaterials = new Material[0];
                foreach (var oldOl in ypush.GetComponents<cakeslice.Outline>()) UnityEngine.Object.DestroyImmediate(oldOl);
                var yh = yall.FirstOrDefault(t => t.name == "Yawl_Hull");
                var yt = yall.FirstOrDefault(t => t.name == "Yawl_Trim");
                var yb = yall.FirstOrDefault(t => t.name == "Yawl_Backbone");
                ypush.gameObject.AddComponent<SJOutlineProxy>().Init(new[] { yh ? yh.gameObject : null, yt ? yt.gameObject : null, yb ? yb.gameObject : null }, false);
            }
            var yds = Yawl.AddComponent<SJDefaultSails>(); yds.who = "San Juanito"; yds.defaults = SJDefaultSails.YawlDefaults;
            if (!SJRowing.Attach(Yawl)) L("no oar pivots 'SJ oar pivot P/S' (rebuild YAWL.prefab) - no rowing");
            ShipLoader.AttachCustomColors(Yawl, new[] { "Yawl_Hull" }, new[] { "Yawl_Trim" }, new string[0], new[] { "Yawl_Mast" });
            var sp = yall.FirstOrDefault(t => t.name == "SJ grapnel stowed");
            var rc = yall.FirstOrDefault(t => t.name == "rope controller anchor");
            if (anchor && sp)
            {
                stow = anchor.gameObject.AddComponent<SJGrapnelStow>();
                stow.point = sp; stow.cable = rc ? rc.GetComponent<RopeControllerAnchor>() : null;
            }
            else L("no 'SJ grapnel stowed' point (rebuild YAWL.prefab) - the grapnel only hangs at the rope exit");

            // pose at the launch point (still inactive), walk twin under 'walk cols' (own place, San Juan's is (-750, 0, -200))
            Yawl.transform.position = launchPoint.position; Yawl.transform.rotation = launchPoint.rotation;
            if (anchor) { anchorLocalPos = Yawl.transform.InverseTransformPoint(anchor.position); anchorLocalRot = Quaternion.Inverse(Yawl.transform.rotation) * anchor.rotation; }
            walk = Yawl.transform.Find("WALK SAN JUANITO");
            var walkCols = GameObject.Find("walk cols");
            if (walk && walkCols)
            {
                walk.SetParent(walkCols.transform, false);
                walk.localPosition = new Vector3(-750f, 0f, -240f); walk.localRotation = Quaternion.identity;
            }
            // activate once (Awake: save registration, anchor joint), then off - it starts on San Juan's deck
            Yawl.transform.SetParent(world, true);
            if (anchor) anchor.SetParent(world, true);
            UnityEngine.Object.Destroy(hold);
            // off only after one frame: every Start must run first (CleanableObject takes its dirt material there - a
            // saved dirt mask NRE'd in ApplyNewDirtTexture; GPButtonSteeringWheel's TouchRotateHandle adds its
            // OVRGrabbable there - NRE in IsGrabbed). Vanilla boats too live at least a frame before a save loads.
            Plugin.Instance.StartCoroutine(StowAfterStart());
            L("built, slots boat " + index + ", ropes " + (index + 1) + ".." + (index + k - 1) + ", grapnel " + (index + 5) + ", launch coil " + coilSave.sceneIndex + "; stowed");
        }

        static System.Collections.IEnumerator StowAfterStart()
        {
            yield return null;
            yield return new WaitForFixedUpdate();
            if (Yawl && !Launched) SetState(false, false);
        }

        /// launched: the boat, its walk twin and grapnel on; place = put it at the launch point with San Juan's motion.
        /// stowed: all off, the stowed model on the deck shows.
        internal static void SetState(bool launched, bool place)
        {
            if (!Yawl) return;
            var rb = Yawl.GetComponent<Rigidbody>();
            if (launched)
            {
                if (place)
                {
                    Vector3 lp; Quaternion lr; LaunchPose(launchSide, out lp, out lr);
                    Yawl.transform.position = lp; Yawl.transform.rotation = lr;
                    if (anchor) { anchor.position = Yawl.transform.TransformPoint(anchorLocalPos); anchor.rotation = Yawl.transform.rotation * anchorLocalRot; }
                }
                // user 2026-12-06: launched yawl was switched OFF again for seconds (DIAG: inactive 2 s after the
                // launch), sails dead afterwards. Vanilla BoatHorizonPerformanceSwitcher hides a boat by its
                // BoatHorizon.distanceToPlayer - stale while the yawl lay on the deck (and its next check waits out
                // a 10-20 s cooldown). Fresh distance before switching on, like BoatHorizon.DistanceCheck.
                foreach (var h in Yawl.GetComponentsInChildren<BoatHorizon>(true))
                {
                    h.distanceToPlayer = Refs.observerMirror ? Vector3.Distance(h.transform.position, Refs.observerMirror.transform.position) : 0f;
                    h.closeToPlayer = h.distanceToPlayer <= 1000f;
                    Traverse.Create(h).Field("updateCooldown").SetValue(0f);
                }
                if (walk) walk.gameObject.SetActive(true);
                Yawl.SetActive(true);
                if (anchor) anchor.gameObject.SetActive(true);
                // v1.1.2: Stowing the yawl via SetActive(false) right after LoadGame() kills ReefEffectAnimUniversal's
                // ReenableCloth coroutine (leaving refreshing=true forever) and leaves RopeControllerSailReef at its
                // currentlyLoading value (1 = unfurled) because Yawl was off during GameState.justStarted.
                if (place)
                {
                    foreach (var rc in Yawl.GetComponentsInChildren<RopeControllerSailReef>(true))
                    {
                        float furled = rc.reverseReefing ? 1f : 0f;
                        rc.currentLength = furled;
                        Traverse.Create(rc).Field("lastLength").SetValue(1f - furled);
                        if (rc.sail) rc.sail.currentUnroll = 0f;
                    }
                }
                foreach (var re in Yawl.GetComponentsInChildren<ReefEffectAnimUniversal>(true))
                {
                    var tr = Traverse.Create(re);
                    if (tr.Field("anim").GetValue() != null) re.RefreshCloth();
                }
                if (place)
                {
                    var v = sjRb ? sjRb.GetPointVelocity(Yawl.transform.position) : Vector3.zero;
                    if (rb) { rb.velocity = v; rb.angularVelocity = Vector3.zero; }
                    var arb = anchor ? anchor.GetComponent<Rigidbody>() : null; if (arb) { arb.velocity = v; arb.angularVelocity = Vector3.zero; }
                    // user: launched with the grapnel on its place, cable all in
                    if (stow) { if (stow.cable) stow.cable.currentLength = 0f; stow.Stow(); }
                    var row = Yawl.GetComponent<SJRowing>(); if (row) row.ToBottom();   // user: launched with the oars in the boat
                }
                else if (stow) stow.StowIfAtPoint();   // a loaded save: lying at its place -> hooked again
            }
            else
            {
                var bmr = Yawl.GetComponent<BoatMooringRopes>(); if (bmr && Yawl.activeInHierarchy) bmr.UnmoorAllRopes();
                if (anchor) anchor.gameObject.SetActive(false);
                Yawl.SetActive(false);
                if (walk) walk.gameObject.SetActive(false);
            }
            Launched = launched;
            if (coilSave) coilSave.extraSetting = launched;
            // user 2026-12-05: a yawl without its mast (shipyard '(No Mast)') lies on the deck without it too
            bool mast = HasMast();
            if (stowed) foreach (var r in stowed.GetComponentsInChildren<Renderer>(true)) r.enabled = !launched && (mast || !r.name.StartsWith("Yawl_Stowed_Mast"));
            foreach (var c in stowedWalkCols) if (c) c.enabled = !launched && (mast || !c.name.StartsWith("Yawl_Stowed_Mast"));
            if (coil) coil.lookText = launched ? "take San Juanito aboard" : "launch San Juanito";
            L("state -> " + (launched ? "launched" : "stowed") + (place ? " (placed)" : "") + "; stowed model " + (stowed ? "found" : "MISSING") + ", deck walk cols " + stowedWalkCols.Length);
        }

        /// the launch coil was clicked
        internal static void Toggle()
        {
            if (!Yawl) return;
            if (!Launched)
            {
                // user: a pier to starboard -> launch to port (OldChronianDinghy's ChooseSide): starboard if free, else
                // port if free, else starboard anyway
                launchSide = SideFree(1) ? 1 : SideFree(-1) ? -1 : 1;
                SetState(true, true); return;   // user: no confirmation notes
            }
            if (GameState.currentBoat && GameState.currentBoat.parent == Yawl.transform) { Note("Step off San Juanito first"); return; }
            if (sjRb && Vector3.Distance(Yawl.transform.position, sjRb.position) > RecoverDistance) { Note("Bring San Juanito alongside first"); return; }
            var an = anchor ? anchor.GetComponent<Anchor>() : null;
            if (an && an.held) { Note("Put San Juanito's grapnel down first"); return; }
            if (an && an.IsSet()) { Note("Raise San Juanito's grapnel first"); return; }
            SetState(false, false);
        }

        // launch side: 1 = the launch point's own (starboard), -1 = mirrored across San Juan's centreline
        static int launchSide = 1;

        static void LaunchPose(int side, out Vector3 pos, out Quaternion rot)
        {
            pos = launchPoint.position; rot = launchPoint.rotation;
            if (side > 0) return;
            Transform m = launchPoint.parent;
            Vector3 lp = m.InverseTransformPoint(pos); lp.x = -lp.x; pos = m.TransformPoint(lp);
            Vector3 f = m.InverseTransformDirection(rot * Vector3.forward), u = m.InverseTransformDirection(rot * Vector3.up);
            f.x = -f.x; u.x = -u.x;
            rot = Quaternion.LookRotation(m.TransformDirection(f), m.TransformDirection(u));
        }

        /// OldChronianDinghy's ChooseSide: a 2.5 m sphere 1 m above the launch point hits nothing but San Juan, her walk
        /// twin and the 'observer' colliders
        static bool SideFree(int side)
        {
            Vector3 p; Quaternion r; LaunchPose(side, out p, out r);
            foreach (var c in Physics.OverlapSphere(p + Vector3.up, 2.5f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (sjRb && c.transform.IsChildOf(sjRb.transform)) continue;
                if (sjWalk && c.transform.IsChildOf(sjWalk)) continue;
                if (c.name.Contains("observer")) continue;
                L("launch " + (side > 0 ? "starboard" : "port") + " blocked by " + c.name);
                return false;
            }
            return true;
        }

        /// the yawl's shipyard mast part (builder YOptions: '(No Mast)' | 'Mast'); no such part (old prefab) = a mast
        static bool HasMast()
        {
            var bcp = Yawl ? Yawl.GetComponent<BoatCustomParts>() : null;
            if (bcp == null || bcp.availableParts == null) return true;
            foreach (var p in bcp.availableParts)
                if (p != null && p.partOptions != null && p.partOptions.Exists(o => o && o.optionName == "Mast"))
                    return p.activeOption >= 0 && p.activeOption < p.partOptions.Count && p.partOptions[p.activeOption] && p.partOptions[p.activeOption].optionName == "Mast";
            return true;
        }

        /// true = the yawl lies on San Juan's deck: its in-world boat must stay switched off
        internal static bool StowedBoat(GameObject go) { return Yawl && go == Yawl && !Launched; }

        static void Note(string s) { if (NotificationUi.instance) NotificationUi.instance.ShowNotification(s); }

        internal static bool IsOurs(SaveableObject s)
        {
            return Yawl && s && (s.gameObject == Yawl || (anchor && s.transform == anchor));
        }
        internal static bool IsCoil(SaveableObject s) { return coilSave && s == coilSave; }

        /// a save is loading: the yawl / grapnel object must be active for its own vanilla Load (BoatRigidbodyFix
        /// coroutine); the walk twin comes with the boat. No state change here - AfterLoad decides.
        internal static void WakeForLoad(GameObject go)
        {
            if (go == Yawl && walk) walk.gameObject.SetActive(true);
            go.SetActive(true);
        }

        /// after every saved object has loaded: one consistent state from the coil's saved 'launched'
        internal static void AfterLoad()
        {
            if (!Yawl || !coilSave) return;
            SetState(coilSave.extraSetting, false);
            L("save loaded: " + (Launched ? "in the water" : "aboard San Juan"));
        }
    }

    /// The grapnel's stowed place (user): it hangs at the rope exit the vanilla way after hauling in; the player carries it
    /// by hand (vanilla Anchor = PickupableItem) and puts it down near its place -> it hooks there, static (teeth in the
    /// gunwale, pose = YAWL_LAYOUT 'ANCHOR/grapnel stowed'). Picked up again -> free: vanilla anchor (throw, winch).
    /// While stowed: kinematic trigger at the point (clickable, does not shove the boat) and the cable joint FREE (the
    /// winch can do nothing to it). Runs after Anchor.ExtraFixedUpdate (which sets isKinematic = held every step).
    [DefaultExecutionOrder(1000)]
    internal class SJGrapnelStow : MonoBehaviour
    {
        public Transform point;
        public RopeControllerAnchor cable;
        public string hint = "hook on the gunwale";
        public bool Stowed { get; private set; }
        const float SnapDistance = 0.7f;
        Anchor an; Rigidbody body; ConfigurableJoint joint; CapsuleCollider col; float r0; bool wasHeld;

        void Awake()
        {
            an = GetComponent<Anchor>(); body = GetComponent<Rigidbody>(); joint = GetComponent<ConfigurableJoint>();
            col = GetComponent<CapsuleCollider>(); r0 = col ? col.radius : 0.07f;
        }

        public void Stow()
        {
            if (!point) return;
            Stowed = true;
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Free;
            transform.SetPositionAndRotation(point.position, point.rotation);
            body.isKinematic = true; body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
        }

        void Unstow()
        {
            Stowed = false;
            // the cable reaches the grapnel where it is now (no yank to the rope exit), then the vanilla joint again
            if (cable)
            {
                float d = Vector3.Distance(cable.transform.position, transform.position);
                cable.currentLength = Mathf.Max(cable.currentLength, Mathf.InverseLerp(0f, cable.maxLength, d) + 0.01f);
                var lim = joint.linearLimit; lim.limit = Mathf.Lerp(0f, cable.maxLength, cable.currentLength); joint.linearLimit = lim;
            }
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Limited;
            if (col) { col.isTrigger = false; col.radius = r0; }
        }

        void FixedUpdate()
        {
            bool held = an && an.held;
            if (Stowed && held) Unstow();
            else if (!Stowed && wasHeld && !held && point && !an.IsSet() && Off() < SnapDistance) Stow();
            wasHeld = held;
            if (!Stowed) return;
            body.isKinematic = true;
            if (col) { col.isTrigger = true; col.radius = r0; }
            body.MovePosition(point.position); body.MoveRotation(point.rotation);
        }

        void LateUpdate() { if (Stowed && point) transform.SetPositionAndRotation(point.position, point.rotation); }

        /// carried and close enough to hook on its place: LookUI shows the vanilla controls line ([LMB] hint) - SJHookHint
        public bool Near { get { return an && !Stowed && point && an.held && !an.IsSet() && Off() < SnapDistance; } }

        /// after a save loads: lying at its place -> stowed again
        public void StowIfAtPoint() { if (point && !an.IsSet() && Off() < 0.15f) Stow(); }

        /// how far the item's MIDDLE (collider centre) is from where it would be stowed - not its ring/origin: the user
        /// hung San Juan's anchor by an arm over the cathead, its ring far outboard over the water (2026-12-05)
        float Off()
        {
            Vector3 c = col ? col.center : Vector3.zero;
            return Vector3.Distance(transform.TransformPoint(c), point.position + point.rotation * Vector3.Scale(c, transform.lossyScale));
        }
    }

    /// San Juan's launch coil: click = launch / take aboard (vanilla button, outline on the coil mesh)
    internal class SJYawlCoil : GoPointerButton
    {
        public override void OnActivate() { YawlLoader.Toggle(); }
    }

    /// user 2026-12-05: taken aboard -> the yawl ALSO stayed on the water, no colliders (and after a reload: on the deck
    /// AND in the water). DIAG: vanilla BoatHorizonPerformanceSwitcher.Update switches every registered boat ON while
    /// it is within its BoatHorizon.fullySunkDistance (10 km) of the player - it re-enabled our switched-off yawl the
    /// next frame. While the yawl lies on San Juan's deck it is not a boat in the world: skip it there.
    /// user 2026-12-05: the yawl's sail ropes as thin as its other ropes. The builder sets RopeEffect.ropeWidth 0.02 on
    /// the yawl's own ropes (vanilla 0.05 everywhere); a sail brings its own ropes from its prefab when it is attached
    /// (Mast.AttachSailToMast: load, default sails, shipyard) - those get the same 0.02. RopeEffect applies ropeWidth
    /// every update (and ClothRope reads it), so setting it after the attach is enough.
    [HarmonyPatch(typeof(Mast), "AttachSailToMast")]
    internal static class YawlSailRopesPatch
    {
        internal const float Width = 0.02f;
        static void Postfix(Mast __instance)
        {
            if (!__instance || !YawlLoader.Yawl || !__instance.transform.IsChildOf(YawlLoader.Yawl.transform)) return;
            foreach (var re in YawlLoader.Yawl.GetComponentsInChildren<RopeEffect>(true)) if (re.ropeWidth != Width) re.ropeWidth = Width;
        }
    }

    [HarmonyPatch(typeof(BoatHorizonPerformanceSwitcher), "SetHidden")]
    internal static class YawlHorizonPatch
    {
        static bool Prefix(BoatHorizon horizon) { return !(horizon && horizon.transform.parent && YawlLoader.StowedBoat(horizon.transform.parent.gameObject)); }
    }

    /// Loading a save: the yawl (and its grapnel) load like any boat - switched on for their own Load (its coroutines
    /// need an active object); the coil's saved 'launched' then decides whether it stays in the water or goes aboard
    /// (slots load in index order: boat +6, grapnel +11 before the coil +12).
    /// user 2026-12-05: after a reload the yawl was BOTH on the deck (stowed model) and in the water. The state used to be
    /// assembled during the load from several hooks (yawl/grapnel prefix = full 'launched' state, coil postfix = final) -
    /// order-dependent. Now: during the load the yawl / grapnel are only switched ON (their own vanilla Load needs an
    /// active object; nothing else changes), and the state is applied ONCE after SaveLoadManager.LoadGame has loaded
    /// every object, from the coil's loaded extraSetting.
    [HarmonyPatch(typeof(SaveableObject), "Load")]
    internal static class YawlLoadPatch
    {
        static void Prefix(SaveableObject __instance)
        {
            if (YawlLoader.IsOurs(__instance) && !__instance.gameObject.activeSelf) YawlLoader.WakeForLoad(__instance.gameObject);
        }
        static void Postfix(SaveableObject __instance)
        {
            // San Juan's anchor (not the yawl's grapnel - SetState handles that): saved lying at its place -> hooked again
            if (!YawlLoader.IsOurs(__instance) && !YawlLoader.IsCoil(__instance)) { var st = __instance.GetComponent<SJGrapnelStow>(); if (st) st.StowIfAtPoint(); }
        }
    }

    /// user 2026-12-05: the hook hint must look like the vanilla "[LMB] pick up" line (LookUI controlsText + mouse icon),
    /// not the big look text. Vanilla ShowHoldText leaves controlsText empty for a non-ShipItem (our Anchor); a held
    /// non-ShipItem is let go with the PickUp button (GoPointer: MainButtonDown -> DropItem) = the L icon.
    [HarmonyPatch(typeof(LookUI), "ShowHoldText")]
    internal static class SJHookHint
    {
        static readonly AccessTools.FieldRef<LookUI, TextMesh> controls = AccessTools.FieldRefAccess<LookUI, TextMesh>("controlsText");
        static readonly System.Reflection.MethodInfo showL = AccessTools.Method(typeof(LookUI), "ShowLicon");
        static void Postfix(LookUI __instance, PickupableItem item)
        {
            if (!item || !Settings.controlsTextEnabled) return;
            var st = item.GetComponent<SJGrapnelStow>();
            if (!st || !st.Near) return;
            controls(__instance).text = st.hint + "\n";
            showL.Invoke(__instance, null);
        }
    }

    [HarmonyPatch(typeof(SaveLoadManager), "LoadGame")]
    internal static class YawlLoadGamePatch
    {
        static void Postfix() { YawlLoader.AfterLoad(); }
    }

    /// v1.1.2: Widens old saved San Juanito mast lateen sails that were saved with the broken -5 deg counter-clockwise
    /// limit (from pre-1.1.2 YawlDefaults / forestay walk collider) so existing saves tack cleanly without a shipyard visit.
    [HarmonyPatch(typeof(SaveableBoatCustomization), "LoadData")]
    internal static class YawlLateenAngleFixPatch
    {
        static void Prefix(SaveableBoatCustomization __instance, SaveBoatCustomizationData data)
        {
            if (!__instance || !YawlLoader.Yawl || __instance.gameObject != YawlLoader.Yawl || data == null || data.sails == null) return;
            foreach (var s in data.sails)
                if (s != null && s.mastIndex == 0 && s.minAngle > -20f && s.maxAngle > 60f)
                {
                    s.minAngle = -89f;
                    Plugin.Log.LogInfo("San Juanito: widened saved mast sail minAngle to -89 deg");
                }
        }
    }
}
