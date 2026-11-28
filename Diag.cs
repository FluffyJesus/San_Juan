using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SanJuanShip
{
    /// F9: why can't the player walk on the San Juan? Writes diag.txt next to the dll.
    internal static class Diag
    {
        public static readonly System.Collections.Generic.List<string> EmbarkLog = new System.Collections.Generic.List<string>();

        /// PlayerEmbarkerNew state + what is under the walk-space capsule + the layer/tag chain the game checks
static string P(Transform t) { return t ? Dump.Path(t) : "null"; }

        /// the player's CharacterControllers (size, step) + what blocks a capsule move in 8 directions (0.5 m)
        static void Player(StringBuilder sb)
        {
            sb.AppendLine("--- player controllers");
            foreach (var cc in Object.FindObjectsOfType<CharacterController>())
            {
                sb.AppendLine("  " + P(cc.transform) + " layer " + cc.gameObject.layer + " pos " + cc.transform.position.ToString("F2") + " r " + cc.radius.ToString("F2") + " h " + cc.height.ToString("F2") +
                              " centre " + cc.center.ToString("F2") + " step " + cc.stepOffset.ToString("F2") + " slope " + cc.slopeLimit + " skin " + cc.skinWidth.ToString("F3") + " grounded " + cc.isGrounded);
                Vector3 c = cc.transform.TransformPoint(cc.center); float half = Mathf.Max(0, cc.height / 2 - cc.radius);
                Vector3 p1 = c + Vector3.up * half, p2 = c - Vector3.up * half;
                int mask = 0; for (int l = 0; l < 32; l++) if (!Physics.GetIgnoreLayerCollision(cc.gameObject.layer, l)) mask |= 1 << l;
                for (int k = 0; k < 8; k++)
                {
                    var dir = Quaternion.Euler(0, k * 45f, 0) * cc.transform.forward;
                    foreach (var h in Physics.CapsuleCastAll(p1, p2, cc.radius * 0.95f, dir, 0.5f, mask, QueryTriggerInteraction.Ignore))
                        if (h.collider.transform != cc.transform && !h.collider.transform.IsChildOf(cc.transform))
                            sb.AppendLine("    dir " + (k * 45) + " deg: " + P(h.collider.transform) + " d " + h.distance.ToString("F2") + " point " + h.point.ToString("F2") + " normal " + h.normal.ToString("F2"));
                }
            }
        }

        /// tiller -> rudder chain of our boat
        static void Steering(StringBuilder sb)
        {
            sb.AppendLine("--- steering");
            var boat = Builder.Boat; if (!boat) { sb.AppendLine("  no boat"); return; }
            foreach (var w in boat.GetComponentsInChildren<GPButtonSteeringWheel>(true))
            {
                var t = typeof(GPButtonSteeringWheel); var bf = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                object sticky = typeof(GoPointerButton).GetField("stickyClickedBy", bf)?.GetValue(w);
                object locked = t.GetField("locked", bf)?.GetValue(w);
                var cols = w.GetComponents<Collider>();
                sb.AppendLine("  " + P(w.transform) + " active " + w.isActiveAndEnabled + " input " + w.currentInput.ToString("F2") + " gear " + w.gearRatio + " sticky " + (sticky != null) + " locked " + locked +
                              " rudder " + P(w.attachedRudder ? w.attachedRudder.transform : null) + " cols " + cols.Length + " localEuler " + w.transform.localEulerAngles.ToString("F1"));
                var j = w.attachedRudder; if (!j) continue;
                var rb = j.GetComponent<Rigidbody>(); var r = j.GetComponent<Rudder>();
                sb.AppendLine("    hinge angle " + j.angle.ToString("F1") + " spring target " + j.spring.targetPosition.ToString("F1") + " spring " + j.spring.spring + " limits " + j.limits.min + ".." + j.limits.max +
                              " useSpring " + j.useSpring + " connected " + P(j.connectedBody ? j.connectedBody.transform : null) + " axis " + j.axis + " anchor " + j.anchor);
                if (rb) sb.AppendLine("    rudder body kinematic " + rb.isKinematic + " mass " + rb.mass + " constraints " + rb.constraints + " sleeping " + rb.IsSleeping() + " localEuler " + j.transform.localEulerAngles.ToString("F1"));
                if (r) { var fix = typeof(Rudder).GetField("rudderGraphicsFix", bf)?.GetValue(r) as Transform; sb.AppendLine("    Rudder.currentAngle " + r.currentAngle.ToString("F1") + " graphics fix " + P(fix) + (fix ? " localEuler " + fix.localEulerAngles.ToString("F1") : "")); }
            }
        }

        static void Doors(StringBuilder sb)
        {
            sb.AppendLine("--- doors");
            var boat = Builder.Boat; if (!boat) return;
            foreach (var d in boat.GetComponentsInChildren<GPButtonHouseDoor>(true))
            {
                var w = d.walkCol; var bc = w ? w.GetComponent<BoxCollider>() : null;
                sb.AppendLine("  " + P(d.transform) + " active " + d.gameObject.activeInHierarchy + " open " + d.IsOpen() + " localRot " + d.transform.localEulerAngles.ToString("F0") +
                              " | walk " + P(w) + (w ? " active " + w.gameObject.activeInHierarchy + " localRot " + w.localEulerAngles.ToString("F0") + " box " + (bc ? bc.enabled + " size " + bc.size.ToString("F2") : "none") : ""));
            }
        }

        static void Embarker(StringBuilder sb)
        {
            var e = Object.FindObjectOfType<PlayerEmbarkerNew>();
            if (!e) { sb.AppendLine("no PlayerEmbarkerNew"); return; }
            var t = typeof(PlayerEmbarkerNew);
            object cb = t.GetField("currentBoat", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(e);
            bool embarked = (bool)t.GetField("embarked", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(e);
            var small = t.GetField("currentSmallCol", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(e) as Collider;
            string cbs = "null";
            if (cb != null)
            {
                var wb = cb.GetType().GetField("worldBoat").GetValue(cb) as Transform; var wc = cb.GetType().GetField("walkCol").GetValue(cb) as Transform;
                cbs = "worldBoat " + (wb ? Dump.Path(wb) : "null") + ", walkCol " + (wc ? Dump.Path(wc) + " tag " + wc.tag + " layer " + wc.gameObject.layer : "null");
            }
            sb.AppendLine("PlayerEmbarkerNew at " + e.transform.position.ToString("F2") + " layer " + e.gameObject.layer + ", embarked " + embarked + ", currentBoat: " + cbs + ", small col " + (small ? Dump.Path(small.transform) : "null"));
            foreach (var c in Physics.OverlapSphere(e.transform.position + Vector3.down * 0.6f, 0.8f))
            {
                sb.AppendLine("  touching " + Dump.Path(c.transform) + " trig " + c.isTrigger + " layer " + c.gameObject.layer);
                var chain = new StringBuilder();
                for (var p = c.transform.parent; p != null; p = p.parent) { chain.Append(" <- " + p.name + "[L" + p.gameObject.layer + (p.CompareTag("WalkColBoat") ? " WalkColBoat" : "") + "]"); if (p.CompareTag("WalkColBoat")) break; }
                sb.AppendLine("     parents" + chain);
            }
        }

        public static void Write()
        {
            var sb = new StringBuilder();
            try
            {
                sb.AppendLine("SanJuan diag " + System.DateTime.Now);
                var boat = Builder.Boat;
                sb.AppendLine("boat: " + (boat ? boat.name + " active " + boat.activeInHierarchy + " pos " + boat.transform.position.ToString("F2") : "null"));
                sb.AppendLine("GameState.currentBoat = " + (GameState.currentBoat ? GameState.currentBoat.name : "null") + ", embarked = " + PlayerEmbarkDisembarkTrigger.embarked);
                var trig = Object.FindObjectOfType<PlayerEmbarkDisembarkTrigger>();
                if (trig)
                {
                    var f = typeof(PlayerEmbarkDisembarkTrigger).GetField("currentlyStayedTrigger", BindingFlags.Instance | BindingFlags.NonPublic);
                    var c = f != null ? f.GetValue(trig) as Collider : null;
                    sb.AppendLine("embark trigger on " + Dump.Path(trig.transform) + " at " + trig.transform.position.ToString("F2") +
                                  ", currentlyStayedTrigger = " + (c ? Dump.Path(c.transform) : "null") +
                                  ", raycastOriginHeight " + trig.raycastOriginHeight + " onBoatDistance " + trig.onBoatDistance + " offBoatDistance " + trig.offBoatDistance);
                    var tc = trig.GetComponent<Collider>();
                    if (tc) sb.AppendLine("  its collider " + tc.GetType().Name + " enabled " + tc.enabled + " bounds " + tc.bounds.center.ToString("F2") + "/" + tc.bounds.size.ToString("F2") + " layer " + trig.gameObject.layer);
                }
                var pc = GameObject.Find("Player Controller");
                if (pc) sb.AppendLine("Player Controller " + pc.transform.position.ToString("F2") + " parent " + (pc.transform.parent ? Dump.Path(pc.transform.parent) : "none") + " layer " + pc.layer);
                var cam = Camera.main;
                if (cam) sb.AppendLine("camera " + cam.transform.position.ToString("F2"));
                if (boat)
                {
                    var refs = boat.GetComponent<BoatRefs>();
                    foreach (var ec in boat.GetComponentsInChildren<BoatEmbarkCollider>(true))
                    {
                        var col = ec.GetComponent<Collider>();
                        sb.AppendLine("embark col " + Dump.Path(ec.transform) + " tag " + ec.tag + " layer " + ec.gameObject.layer + " active " + ec.gameObject.activeInHierarchy +
                                      (col ? " collider " + col.GetType().Name + " trig " + col.isTrigger + " enabled " + col.enabled + " bounds " + col.bounds.center.ToString("F2") + "/" + col.bounds.size.ToString("F2") : " NO COLLIDER") +
                                      " walkCollider " + (ec.walkCollider ? Dump.Path(ec.walkCollider) : "null"));
                        if (cam && col) sb.AppendLine("   camera inside its bounds: " + col.bounds.Contains(cam.transform.position));
                        // map the camera into the walk twin and ray down there
                        if (cam && ec.walkCollider)
                        {
                            Vector3 local = ec.transform.parent.InverseTransformPoint(cam.transform.position);
                            Vector3 wp = ec.walkCollider.TransformPoint(local);
                            sb.AppendLine("   camera in walk space " + wp.ToString("F2"));
                            var hits = Physics.RaycastAll(wp + Vector3.up * 1f, Vector3.down, 8f);
                            sb.AppendLine("   raycast down 8 m in walk space: " + hits.Length + " hits");
                            foreach (var h in hits) sb.AppendLine("     " + Dump.Path(h.collider.transform) + " d " + h.distance.ToString("F2") + " layer " + h.collider.gameObject.layer + " trig " + h.collider.isTrigger);
                        }
                    }
                    if (refs && refs.walkCol)
                    {
                        int n = 0, en = 0;
                        foreach (var c in refs.walkCol.GetComponentsInChildren<Collider>(true)) { n++; if (c.enabled && c.gameObject.activeInHierarchy) en++; }
                        sb.AppendLine("walk twin " + Dump.Path(refs.walkCol) + " at " + refs.walkCol.position.ToString("F2") + " colliders " + n + ", enabled+active " + en);
                    }
                }
            }
            catch (System.Exception e) { sb.AppendLine("diag error: " + e); }
            try { Embarker(sb); } catch (System.Exception e) { sb.AppendLine("embarker diag error: " + e); }
            try { Player(sb); } catch (System.Exception e) { sb.AppendLine("player diag error: " + e); }
            try { Steering(sb); } catch (System.Exception e) { sb.AppendLine("steering diag error: " + e); }
            try { Doors(sb); } catch (System.Exception e) { sb.AppendLine("doors diag error: " + e); }
            sb.AppendLine("--- the game's own embark / disembark messages (last " + EmbarkLog.Count + ")");
            foreach (var m in EmbarkLog) sb.AppendLine("  " + m);
            File.WriteAllText(Path.Combine(Plugin.Dir, "diag.txt"), sb.ToString());
            Plugin.Log.LogInfo("SanJuan diag written");
        }
    }

    /// game log lines about embarking (PlayerEmbarkerNew: "Embarked", "Disembarking from touching X", "Entered big embark col")
    internal static class EmbarkLogHook
    {
        public static void Install()
        {
            Application.logMessageReceived += (msg, st, type) =>
            {
                if (msg == null || msg.IndexOf("mbark", System.StringComparison.OrdinalIgnoreCase) < 0 && msg.IndexOf("small col", System.StringComparison.OrdinalIgnoreCase) < 0) return;
                Diag.EmbarkLog.Add(System.DateTime.Now.ToString("HH:mm:ss.f") + " " + msg);
                if (Diag.EmbarkLog.Count > 60) Diag.EmbarkLog.RemoveAt(0);
            };
        }
    }

    /// A save made with an older part list (e.g. the first test build = the donor's 21 parts) must not index past
    /// our list: drop the stored options, keep the defaults.
    [HarmonyPatch(typeof(SaveableBoatCustomization), "LoadData")]
    internal static class LoadGuard
    {
        private static void Prefix(SaveableBoatCustomization __instance, SaveBoatCustomizationData data)
        {
            if (Builder.Boat == null || __instance.gameObject != Builder.Boat || data == null || data.partActiveOptions == null) return;
            if (data.partActiveOptions.Count != Options.PartCount)
            {
                Plugin.Log.LogWarning("SanJuan: saved part options (" + data.partActiveOptions.Count + ") do not match " + Options.PartCount + " parts - defaults used");
                data.partActiveOptions = null;
            }
        }
    }
}
