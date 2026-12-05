using HarmonyLib;
using UnityEngine;

namespace SanJuanShip
{
    /// San Juanito's oars, rowed in their crutches (user: like the Dinghies mod, own code; the oars are part of the boat).
    /// Builder (YawlShipBuild.YOars): 'SJ oar pivot P|S' (boat axes, at the crutch) > 'SJ oar P|S' (+Z shaft outboard) >
    /// Yawl_Oar_*, 'SJ oar bottom P|S' (the pose lying in the boat), and 'SJ crutch P|S' > Yawl_Crutch_*.
    /// User: the oars start lying in the boat (always so when launched / after a load - not saved). Click an oar (aboard)
    /// = ship them in the crutches (resting pose, swept aft); click a shipped oar = sit at the oars (sticky click, like
    /// the vanilla wheel / bilge pump), LMB or RMB = let go (back to the resting pose); click a crutch = unship, the
    /// oars lie in the boat again.
    /// Keys (user's table; A always turns the bow to port):
    ///   W both forward, S both back, A port back + stbd forward, D port forward + stbd back,
    ///   W+A stbd forward only, W+D port forward only, S+A port back only, S+D stbd back only.
    /// Stroke ~2 s; force only in the drive half, at the crutch along the boat's fore-aft axis (the oar's reaction on
    /// the boat), fading to 0 at MaxSpeed in the rowed direction; player needs like the vanilla ShipItemOar.
    internal class SJRowing : MonoBehaviour
    {
        class Side
        {
            public Transform pivot, g, crutch; public Quaternion gRest, bRot; public Vector3 bPos; public float o;   // o: -1 port, +1 stbd
            public SJOar btn; public int req, dir = 1; public float w; public bool rowing;
        }
        Side P, S; Rigidbody rb; GoPointer pointer; float blend; static AudioSource vanillaAudio; static bool audioLooked;
        AudioSource audio;            // ONE source for both oars (user: two doubled the sound)
        float t;                      // stroke phase, SHARED by both oars (user: they fell out of step after a turn -> drift)
        float ship, shipTarget;       // 0 lying in the boat .. 1 in the crutches
        const float ShipTime = 0.8f;  // s, in / out of the crutches
        internal bool Shipped { get { return ship >= 1f && shipTarget >= 1f; } }
        internal bool Unshipped { get { return ship <= 0f && shipTarget <= 0f; } }

        const float A = 35f;          // sweep half-angle, deg (+ = blade toward the bow)
        const float E0 = 9f, E1 = 11f; // dip deg (+ = blade down): E0 + E1*sin -> 20 in the drive, -2 at the top of the recovery
        const float Rate = 0.5f;      // strokes per second
        const float Peak = 235f;      // N per oar at mid-drive
        const float MaxSpeed = 2.5f;  // m/s in the rowed direction where the force has faded to 0 (k = 1 - (v/Max)^2)
        const float OneOar = 1.6f;    // one oar alone (W/S + A/D): both hands on it (user: those combos turned too slowly)
        const float BladeAt = 1.95f;  // m outboard of the crutch: the force acts at the blade (like vanilla ShipItemOar's waterPos)
        const float BlendRate = 1.5f; // rest pose <-> at the oars, 1/s
        const float WRate = 4f;       // stroke amplitude in/out, 1/s (a reversing oar is out for ~0.5 s)

        internal static bool Attach(GameObject yawl)
        {
            var all = yawl.GetComponentsInChildren<Transform>(true);
            System.Func<string, Transform> f = n => System.Array.Find(all, t => t.name == n);
            var r = yawl.AddComponent<SJRowing>(); r.rb = yawl.GetComponent<Rigidbody>();
            r.P = r.MakeSide(f("SJ oar pivot P"), f("SJ oar P"), f("SJ oar bottom P"), f("SJ crutch P"), f("Yawl_Oar_P"), f("Yawl_Crutch_P"), -1f);
            r.S = r.MakeSide(f("SJ oar pivot S"), f("SJ oar S"), f("SJ oar bottom S"), f("SJ crutch S"), f("Yawl_Oar_S"), f("Yawl_Crutch_S"), 1f);
            if (r.P == null || r.S == null) { Destroy(r); return false; }
            r.ToBottom();
            return true;
        }

        Side MakeSide(Transform pivot, Transform g, Transform bottom, Transform crutch, Transform oar, Transform crMesh, float o)
        {
            if (!pivot || !g || !bottom || !crutch || !oar || !crMesh || !oar.GetComponent<Renderer>() || !crMesh.GetComponent<Renderer>()) return null;
            var s = new Side { pivot = pivot, g = g, crutch = crutch, gRest = g.localRotation, bPos = bottom.localPosition, bRot = bottom.localRotation, o = o };
            s.btn = oar.gameObject.AddComponent<SJOar>(); s.btn.rowing = this;
            crMesh.gameObject.AddComponent<SJOarlock>().rowing = this;
            return s;
        }

        /// the oars lie in the boat at once (launch, load, taken aboard)
        internal void ToBottom()
        {
            if (P == null || S == null) return;
            Release(); blend = 0f; ship = shipTarget = 0f;
            foreach (var s in new[] { P, S }) { s.w = 0f; s.req = 0; s.rowing = false; }
            t = 0f;
            if (audio) { audio.Stop(); audio.volume = 0f; }
            LateUpdate();
        }

        internal void Clicked(SJOar b, GoPointer p)
        {
            if (!OnBoard()) return;
            if (Unshipped) { shipTarget = 1f; Lock(b.transform.position, 1f); }
            else if (Shipped) Engage(b, p);
        }

        internal void Unship(Vector3 at)
        {
            if (!OnBoard() || !Shipped || Engaged() || blend > 0f) return;
            shipTarget = 0f; Lock(at, 0.88f);
        }

        static void Lock(Vector3 at, float pitch) { if (Juicebox.juice) Juicebox.juice.PlaySoundAt("lock unlock", at, 0f, 0.66f, pitch); }

        bool OnBoard() { return GameState.currentBoat && GameState.currentBoat.parent == transform; }
        bool Engaged() { return (P.btn && P.btn.IsStickyClicked()) || (S.btn && S.btn.IsStickyClicked()); }
        internal bool IsEngaged { get { return Engaged(); } }

        internal void Engage(SJOar b, GoPointer p)
        {
            if (!OnBoard() || !Shipped || Engaged() || p.type != GoPointer.PointerType.crosshairMouse) return;
            pointer = p; b.StickyClick(p);
            UISoundPlayer.instance.PlayUISound(UISounds.winchClick, 0.33f, 0.8f);
        }

        void Release() { if (P.btn) P.btn.UnStickyClick(); if (S.btn) S.btn.UnStickyClick(); }

        void Update()
        {
            Update2Audio();
            bool eng = Engaged();
            if (eng && (!OnBoard() || (pointer && pointer.AltButtonDown()))) { Release(); eng = false; }
            int v = 0, h = 0;
            if (eng)
            {
                if (GameInput.GetKey(InputName.MoveUp)) v++;
                if (GameInput.GetKey(InputName.MoveDown)) v--;
                if (GameInput.GetKey(InputName.MoveRight)) h++;
                if (GameInput.GetKey(InputName.MoveLeft)) h--;
            }
            if (v != 0 && h != 0) { P.req = v * h > 0 ? v : 0; S.req = v * h < 0 ? v : 0; }   // one oar: steer while rowing
            else if (v != 0) { P.req = v; S.req = v; }                                          // straight
            else { P.req = h; S.req = -h; }                                                     // turn on the spot
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            ship = Mathf.MoveTowards(ship, shipTarget, dt / ShipTime);
            blend = Mathf.MoveTowards(blend, Engaged() ? 1f : 0f, dt * BlendRate);
            bool rowing = false, moving = false;
            foreach (var s in new[] { P, S })
            {
                if (blend < 0.999f) s.req = 0;
                // a new direction only from the idle pose (the stroke would jump otherwise); the amplitude w eases it in
                if (s.req != 0 && s.req != s.dir && s.w < 0.05f) { s.dir = s.req; s.w = 0f; }
                s.rowing = s.req != 0 && s.req == s.dir;
                s.w = Mathf.MoveTowards(s.w, s.rowing ? 1f : 0f, dt * WRate);
                rowing |= s.rowing; moving |= s.w > 0f || s.rowing;
            }
            // one rhythm for both oars, like one rower; both idle -> the next stroke starts at the catch
            if (!moving) t = 0f; else { t += dt * Rate; if (t >= 1f) t -= 1f; }
            float sn = Mathf.Sin(2f * Mathf.PI * t);
            float one = (P.req != 0) != (S.req != 0) ? OneOar : 1f;
            if (sn > 0f && rb)
                foreach (var s in new[] { P, S })
                {
                    if (s.w <= 0f) continue;
                    Vector3 fwd = transform.forward * s.dir;
                    float v = Vector3.Dot(rb.velocity, fwd) / MaxSpeed;
                    float k = v <= 0f ? 1f : Mathf.Clamp01(1f - v * v);
                    // the force acts at the blade, like vanilla ShipItemOar's waterPos (user: at the crutch it turned too slowly)
                    rb.AddForceAtPosition(fwd * (Peak * one * sn * s.w * k), s.g.position + s.g.forward * BladeAt, ForceMode.Force);
                }
            // user: no hunger / thirst from rowing (the vanilla ShipItemOar rates penalised far too much)
        }

        void LateUpdate()
        {
            float b = Mathf.SmoothStep(0f, 1f, blend), k = Mathf.SmoothStep(0f, 1f, ship);
            foreach (var s in new[] { P, S })
            {
                Quaternion inCrutch = b >= 1f ? Pose(s) : b <= 0f ? s.gRest : Quaternion.Slerp(s.gRest, Pose(s), b);
                s.g.localPosition = Vector3.Lerp(s.bPos, Vector3.zero, k);
                s.g.localRotation = k >= 1f ? inCrutch : Quaternion.Slerp(s.bRot, inCrutch, k);
                // the crutch follows the shaft; without the oar it turns fore-aft (like the stowed model)
                Vector3 hz = Vector3.ProjectOnPlane(inCrutch * Vector3.forward, Vector3.up);
                if (hz.sqrMagnitude > 1e-6f) s.crutch.localRotation = Quaternion.Slerp(Quaternion.identity, Quaternion.LookRotation(hz, Vector3.up), k);
            }
        }

        /// the oar at the oars, in its pivot's (boat) frame: +X stbd, +Y up, +Z bow
        Quaternion Pose(Side s)
        {
            float c = Mathf.Cos(2f * Mathf.PI * t), sn = Mathf.Sin(2f * Mathf.PI * t);
            float a = s.w * s.dir * A * c * Mathf.Deg2Rad;
            float e = Mathf.Lerp(E0 - E1, E0 + E1 * sn, s.w) * Mathf.Deg2Rad;
            float roll = s.w * 90f * Mathf.Clamp01(0.5f + 2f * sn) * s.o;   // blade squared in the drive, feathered back
            var dir = new Vector3(s.o * Mathf.Cos(e) * Mathf.Cos(a), -Mathf.Sin(e), Mathf.Cos(e) * Mathf.Sin(a));
            return Quaternion.LookRotation(dir, Vector3.up) * Quaternion.AngleAxis(roll, Vector3.forward);
        }

        /// user: the vanilla oar's sound. ShipItemOar.UpdateVisuals: its looped AudioSource, volume +5/s while rowing,
        /// -1/s otherwise, stopped at 0. One copy of that source, midway between the crutches (one rower, one sound).
        void Update2Audio()
        {
            if (!audioLooked)
            {
                audioLooked = true;
                foreach (var o in Resources.FindObjectsOfTypeAll<ShipItemOar>()) if (o && o.audio && o.audio.clip) { vanillaAudio = o.audio; break; }
                Plugin.Log.LogInfo("San Juanito oars: vanilla oar sound " + (vanillaAudio ? "'" + vanillaAudio.clip.name + "'" : "NOT FOUND - silent"));
            }
            if (!vanillaAudio) return;
            if (!audio)
            {
                var go = new GameObject("SJ oar sound"); go.transform.SetParent(P.pivot.parent, false);
                go.transform.position = (P.pivot.position + S.pivot.position) * 0.5f;
                audio = go.AddComponent<AudioSource>();
                var v = vanillaAudio;
                audio.clip = v.clip; audio.loop = true; audio.playOnAwake = false; audio.volume = 0f;
                audio.outputAudioMixerGroup = v.outputAudioMixerGroup; audio.spatialBlend = v.spatialBlend; audio.pitch = v.pitch;
                audio.rolloffMode = v.rolloffMode; audio.minDistance = v.minDistance; audio.maxDistance = v.maxDistance;
                audio.dopplerLevel = v.dopplerLevel; audio.spread = v.spread; audio.priority = v.priority;
                if (v.rolloffMode == AudioRolloffMode.Custom) audio.SetCustomCurve(AudioSourceCurveType.CustomRolloff, v.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            }
            bool row = (P.rowing || S.rowing) && Shipped;
            if (row && !audio.isPlaying) audio.Play();
            audio.volume += Time.deltaTime * (row ? 5f : -1f);
            if (!row && audio.isPlaying && audio.volume <= 0f) audio.Stop();
        }

        void OnDisable() { ToBottom(); }   // taken aboard: next launch with the oars in the boat
    }

    /// one oar = the button (the builder's capsule on its handle .. crutch part)
    internal class SJOar : GoPointerButton
    {
        public SJRowing rowing;
        public override void OnActivate(GoPointer activatingPointer) { if (rowing) rowing.Clicked(this, activatingPointer); }
    }

    /// a crutch = 'unship the oars' (builder: sphere collider on Yawl_Crutch_*)
    internal class SJOarlock : GoPointerButton
    {
        public SJRowing rowing;
        public override void OnActivate() { if (rowing) rowing.Unship(transform.position); }
    }

    [HarmonyPatch(typeof(LookUI), "ShowLookText")]
    internal static class SJOarHint
    {
        static readonly AccessTools.FieldRef<LookUI, TextMesh> controls = AccessTools.FieldRefAccess<LookUI, TextMesh>("controlsText");
        static readonly System.Reflection.MethodInfo showL = AccessTools.Method(typeof(LookUI), "ShowLicon");
        static void Postfix(LookUI __instance, GoPointerButton button)
        {
            if (!button || !Settings.controlsTextEnabled) return;
            string text = null;
            var o = button as SJOar; var l = button as SJOarlock;
            if (o && o.rowing && !o.IsStickyClicked()) text = o.rowing.Unshipped ? "put in the oarlocks" : o.rowing.Shipped ? "row" : null;
            else if (l && l.rowing && l.rowing.Shipped && !l.rowing.IsEngaged) text = "unship the oars";
            if (text == null) return;
            controls(__instance).text = text + "\n";
            showL.Invoke(__instance, null);
        }
    }
}
