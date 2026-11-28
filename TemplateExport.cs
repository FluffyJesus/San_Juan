using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SanJuanShip
{
    /// F7: exports a boat as a TEMPLATE for the Unity project (unity Assets/Editor/SJTemplateImport.cs rebuilds it):
    /// the boat's whole tree, its walk twin and the boat-owned objects it references outside its hierarchy (anchor,
    /// thrown mooring ropes), with every serialized field of every game component at full depth (nested
    /// [Serializable] classes and lists included), references as node ids + component type/index, assets as type + name,
    /// and the key properties of Unity's own components. Skipped: the player, installed sails, items on board.
    /// Output: plugins\SanJuanShip\template\<boat>.json
    internal static class TemplateExport
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static Dictionary<GameObject, int> ids;
        static List<GameObject> order;
        static StringBuilder log;

        public static void Run()
        {
            log = new StringBuilder();
            Directory.CreateDirectory(Path.Combine(Plugin.Dir, "template"));   // before RunInner writes into it
            // the configured boat + the vanilla dhow large (the San Juan's reference for winches, anchor, mooring, effects)
            var names = new List<string> { Plugin.TemplateBoat.Value };
            if (!names.Contains("BOAT dhow large")) names.Add("BOAT dhow large");
            foreach (var n in names)
                try { RunInner(n); }
                catch (Exception e) { log.AppendLine("FAILED " + n + ": " + e); }
            File.WriteAllText(Path.Combine(Plugin.Dir, "template", "export_log.txt"), log.ToString());
            Plugin.Log.LogInfo("template export: " + log.ToString().Split('\n').FirstOrDefault());
        }

        static void RunInner(string want)
        {
            var world = GameObject.Find("_shifting world");
            Transform boat = null;
            foreach (Transform t in world.transform) if (t.name.StartsWith(want)) { boat = t; break; }
            if (boat == null) { log.AppendLine("boat not found: " + want); return; }
            var refs = boat.GetComponent<BoatRefs>();
            var walk = refs ? refs.walkCol : null;
            ids = new Dictionary<GameObject, int>(); order = new List<GameObject>();
            Collect(boat.gameObject); if (walk) Collect(walk.gameObject);
            // boat-owned objects outside the hierarchy (anchor, mooring ropes): referenced top-level objects that are not
            // boats, islands or regions
            var extra = new List<GameObject>();
            foreach (var go in order.ToArray())
                foreach (var c in go.GetComponents<MonoBehaviour>())
                {
                    if (c == null) continue;
                    foreach (var o in RefsOf(c))
                    {
                        var g = (o as Component) ? ((Component)o).gameObject : o as GameObject;
                        if (g == null || ids.ContainsKey(g) || !g.scene.IsValid()) continue;
                        var top = g.transform; while (top.parent != null && top.parent != world.transform) top = top.parent;
                        if (top.parent != world.transform) continue;
                        string n = top.name.ToLower();
                        if (n.StartsWith("boat ") || n.StartsWith("island") || n.Contains("region") || n.Contains("player")) continue;
                        if (!extra.Contains(top.gameObject)) extra.Add(top.gameObject);
                    }
                }
            foreach (var e in extra) Collect(e.gameObject);
            var sb = new StringBuilder();
            sb.Append("{\"boat\":").Append(Q(boat.name)).Append(",\"walk\":").Append(walk ? Q(walk.name) : "null");
            sb.Append(",\"boatId\":").Append(ids[boat.gameObject]).Append(",\"walkId\":").Append(walk ? ids[walk.gameObject].ToString() : "-1");
            sb.Append(",\"extra\":[").Append(string.Join(",", extra.Select(e => ids[e].ToString()).ToArray())).Append("]");
            sb.Append(",\"nodes\":[");
            for (int i = 0; i < order.Count; i++) { if (i > 0) sb.Append(",\n"); Node(sb, order[i]); }
            sb.Append("]}");
            string file = Path.Combine(Plugin.Dir, "template", Safe(boat.name) + ".json");
            File.WriteAllText(file, sb.ToString());
            log.AppendLine("exported " + order.Count + " objects (" + extra.Count + " extra: " + string.Join(", ", extra.Select(e => e.name).ToArray()) + ") -> " + file + "\n");
        }

        static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s; }

        static bool Skip(GameObject g)
        {
            if (g.GetComponent<Sail>() || g.GetComponent<ShipItem>()) return true;
            if (g.CompareTag("PlayerController") || g.name.StartsWith("OVRPlayerController") || g.name.StartsWith("OVRCameraRig")) return true;
            return false;
        }

        static void Collect(GameObject g)
        {
            if (Skip(g) || ids.ContainsKey(g)) return;
            ids[g] = order.Count; order.Add(g);
            foreach (Transform c in g.transform) Collect(c.gameObject);
        }

        static IEnumerable<UnityEngine.Object> RefsOf(object o, int depth = 0)
        {
            if (o == null || depth > 5) yield break;
            foreach (var f in SerFields(o.GetType()))
            {
                object v; try { v = f.GetValue(o); } catch { continue; }
                foreach (var r in RefsInValue(v, depth)) yield return r;
            }
        }

        static IEnumerable<UnityEngine.Object> RefsInValue(object v, int depth)
        {
            if (v == null) yield break;
            if (v is UnityEngine.Object) { if ((UnityEngine.Object)v) yield return (UnityEngine.Object)v; yield break; }
            if (v is string) yield break;
            if (v is IList)
            {
                foreach (var e in (IList)v) foreach (var r in RefsInValue(e, depth + 1)) yield return r;
                yield break;
            }
            var t = v.GetType();
            if (!t.IsPrimitive && !t.IsEnum && t.IsSerializable && t.Namespace != "UnityEngine")
                foreach (var r in RefsOf(v, depth + 1)) yield return r;
        }

        static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();
        static FieldInfo[] SerFields(Type t)
        {
            FieldInfo[] r;
            if (fieldCache.TryGetValue(t, out r)) return r;
            var l = new List<FieldInfo>();
            for (var tt = t; tt != null && tt != typeof(MonoBehaviour) && tt != typeof(object) && tt != typeof(ValueType); tt = tt.BaseType)
                foreach (var f in tt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (f.IsNotSerialized || f.IsInitOnly && !f.IsPublic) continue;
                    if (!f.IsPublic && f.GetCustomAttributes(typeof(SerializeField), true).Length == 0) continue;
                    if (typeof(Delegate).IsAssignableFrom(f.FieldType)) continue;
                    if (f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                    l.Add(f);
                }
            r = l.ToArray(); fieldCache[t] = r; return r;
        }

        // ------------------------------------------------------------------ node
        static void Node(StringBuilder sb, GameObject g)
        {
            var t = g.transform;
            sb.Append("{\"id\":").Append(ids[g]).Append(",\"name\":").Append(Q(g.name));
            sb.Append(",\"parent\":").Append(t.parent && ids.ContainsKey(t.parent.gameObject) ? ids[t.parent.gameObject] : -1);
            sb.Append(",\"active\":").Append(B(g.activeSelf)).Append(",\"layer\":").Append(g.layer).Append(",\"tag\":").Append(Q(g.tag));
            sb.Append(",\"lp\":").Append(V(t.localPosition)).Append(",\"lr\":").Append(V(t.localRotation)).Append(",\"ls\":").Append(V(t.localScale));
            sb.Append(",\"comps\":[");
            var cs = g.GetComponents<Component>(); bool first = true;
            foreach (var c in cs)
            {
                if (c == null || c is Transform) continue;
                if (!first) sb.Append(","); first = false;
                Comp(sb, c, cs);
            }
            sb.Append("]}");
        }

        static void Comp(StringBuilder sb, Component c, Component[] all)
        {
            var type = c.GetType();
            sb.Append("{\"type\":").Append(Q(type.Name)).Append(",\"asm\":").Append(Q(type.Assembly.GetName().Name));
            var beh = c as Behaviour; if (beh) sb.Append(",\"enabled\":").Append(B(beh.enabled));
            var ren = c as Renderer; if (ren) sb.Append(",\"enabled\":").Append(B(ren.enabled));
            var col = c as Collider; if (col) sb.Append(",\"enabled\":").Append(B(col.enabled));
            if (c is MonoBehaviour)
            {
                sb.Append(",\"fields\":");
                Obj(sb, c, 0);
            }
            else
            {
                sb.Append(",\"props\":{");
                Builtin(sb, c);
                sb.Append("}");
            }
            sb.Append("}");
        }

        static void Obj(StringBuilder sb, object o, int depth)
        {
            sb.Append("{");
            bool first = true;
            foreach (var f in SerFields(o.GetType()))
            {
                object v; try { v = f.GetValue(o); } catch { continue; }
                if (!first) sb.Append(","); first = false;
                sb.Append(Q(f.Name)).Append(":");
                Val(sb, v, f.FieldType, depth + 1);
            }
            sb.Append("}");
        }

        static void Val(StringBuilder sb, object v, Type ft, int depth)
        {
            if (depth > 8) { sb.Append("null"); return; }
            if (typeof(UnityEngine.Object).IsAssignableFrom(ft) || v is UnityEngine.Object) { Ref(sb, v as UnityEngine.Object); return; }
            if (v == null) { sb.Append("null"); return; }
            var t = v.GetType();
            if (v is bool) { sb.Append(B((bool)v)); return; }
            if (v is string) { sb.Append(Q((string)v)); return; }
            if (t.IsEnum) { sb.Append(Q(v.ToString())); return; }
            if (v is float) { sb.Append(F((float)v)); return; }
            if (v is double) { sb.Append(((double)v).ToString("R", CI)); return; }
            if (t.IsPrimitive) { sb.Append(Convert.ToString(v, CI)); return; }
            if (v is Vector2) { var a = (Vector2)v; sb.Append("[").Append(F(a.x)).Append(",").Append(F(a.y)).Append("]"); return; }
            if (v is Vector3) { sb.Append(V((Vector3)v)); return; }
            if (v is Vector4) { var a = (Vector4)v; sb.Append("[").Append(F(a.x)).Append(",").Append(F(a.y)).Append(",").Append(F(a.z)).Append(",").Append(F(a.w)).Append("]"); return; }
            if (v is Quaternion) { sb.Append(V((Quaternion)v)); return; }
            if (v is Color) { var a = (Color)v; sb.Append("[").Append(F(a.r)).Append(",").Append(F(a.g)).Append(",").Append(F(a.b)).Append(",").Append(F(a.a)).Append("]"); return; }
            if (v is LayerMask) { sb.Append(((LayerMask)v).value); return; }
            if (v is AnimationCurve)
            {
                var k = ((AnimationCurve)v).keys;
                sb.Append("{\"_curve\":[").Append(string.Join(",", k.Select(x => "[" + F(x.time) + "," + F(x.value) + "," + F(x.inTangent) + "," + F(x.outTangent) + "]").ToArray())).Append("]}");
                return;
            }
            if (v is IList)
            {
                var et = t.IsArray ? t.GetElementType() : (t.IsGenericType ? t.GetGenericArguments()[0] : typeof(object));
                sb.Append("[");
                bool first = true;
                foreach (var e in (IList)v) { if (!first) sb.Append(","); first = false; Val(sb, e, et, depth + 1); }
                sb.Append("]");
                return;
            }
            if (t.IsSerializable || t.IsValueType) { sb.Append("{\"_type\":").Append(Q(t.Name)).Append(",\"_v\":"); Obj(sb, v, depth); sb.Append("}"); return; }
            sb.Append("null");
        }

        static void Ref(StringBuilder sb, UnityEngine.Object o)
        {
            if (!o) { sb.Append("null"); return; }
            GameObject g = o as GameObject; Component c = o as Component;
            if (c) g = c.gameObject;
            if (g && ids.ContainsKey(g))
            {
                sb.Append("{\"ref\":").Append(ids[g]);
                if (c)
                {
                    var same = g.GetComponents(c.GetType());
                    sb.Append(",\"comp\":").Append(Q(c.GetType().Name)).Append(",\"idx\":").Append(Array.IndexOf(same, c));
                }
                sb.Append("}");
                return;
            }
            if (g && g.scene.IsValid())
            {   // scene object outside the template (islands, docks, other boats): resolved / cleared at runtime
                sb.Append("{\"ext\":").Append(Q(Dump.Path(g.transform))).Append(",\"type\":").Append(Q(o.GetType().Name)).Append("}");
                return;
            }
            sb.Append("{\"asset\":").Append(Q(o.GetType().Name)).Append(",\"name\":").Append(Q(o.name)).Append("}");
        }

        // ------------------------------------------------------------------ Unity's own components
        static void P(StringBuilder sb, ref bool first, string k, string v) { if (!first) sb.Append(","); first = false; sb.Append(Q(k)).Append(":").Append(v); }
        static void PR(StringBuilder sb, ref bool first, string k, UnityEngine.Object o) { if (!first) sb.Append(","); first = false; sb.Append(Q(k)).Append(":"); Ref(sb, o); }
        static void PM(StringBuilder sb, ref bool first, string k, Material[] ms)
        {
            if (!first) sb.Append(","); first = false;
            sb.Append(Q(k)).Append(":[");
            for (int i = 0; i < ms.Length; i++)
            {
                if (i > 0) sb.Append(",");
                var m = ms[i];
                if (!m) { sb.Append("null"); continue; }
                sb.Append("{\"asset\":\"Material\",\"name\":").Append(Q(m.name.Replace(" (Instance)", ""))).Append(",\"shader\":").Append(Q(m.shader ? m.shader.name : ""));
                if (m.HasProperty("_Color")) sb.Append(",\"color\":").Append(Val4(m.color));
                sb.Append("}");
            }
            sb.Append("]");
        }
        static string Val4(Color a) { return "[" + F(a.r) + "," + F(a.g) + "," + F(a.b) + "," + F(a.a) + "]"; }

        static void Builtin(StringBuilder sb, Component c)
        {
            bool f = true;
            if (c is Rigidbody)
            {
                var r = (Rigidbody)c;
                P(sb, ref f, "mass", F(r.mass)); P(sb, ref f, "drag", F(r.drag)); P(sb, ref f, "angularDrag", F(r.angularDrag));
                P(sb, ref f, "useGravity", B(r.useGravity)); P(sb, ref f, "isKinematic", B(r.isKinematic));
                P(sb, ref f, "interpolation", Q(r.interpolation.ToString())); P(sb, ref f, "collisionDetectionMode", Q(r.collisionDetectionMode.ToString()));
                P(sb, ref f, "constraints", ((int)r.constraints).ToString()); P(sb, ref f, "centerOfMass", V(r.centerOfMass));
                P(sb, ref f, "inertiaTensor", V(r.inertiaTensor)); P(sb, ref f, "inertiaTensorRotation", V(r.inertiaTensorRotation));
                P(sb, ref f, "maxAngularVelocity", F(r.maxAngularVelocity));
            }
            else if (c is BoxCollider) { var b = (BoxCollider)c; P(sb, ref f, "isTrigger", B(b.isTrigger)); P(sb, ref f, "center", V(b.center)); P(sb, ref f, "size", V(b.size)); PR(sb, ref f, "material", b.sharedMaterial); }
            else if (c is SphereCollider) { var b = (SphereCollider)c; P(sb, ref f, "isTrigger", B(b.isTrigger)); P(sb, ref f, "center", V(b.center)); P(sb, ref f, "radius", F(b.radius)); PR(sb, ref f, "material", b.sharedMaterial); }
            else if (c is CapsuleCollider) { var b = (CapsuleCollider)c; P(sb, ref f, "isTrigger", B(b.isTrigger)); P(sb, ref f, "center", V(b.center)); P(sb, ref f, "radius", F(b.radius)); P(sb, ref f, "height", F(b.height)); P(sb, ref f, "direction", b.direction.ToString()); PR(sb, ref f, "material", b.sharedMaterial); }
            else if (c is MeshCollider)
            {
                var b = (MeshCollider)c; P(sb, ref f, "isTrigger", B(b.isTrigger)); P(sb, ref f, "convex", B(b.convex));
                PR(sb, ref f, "mesh", b.sharedMesh); PR(sb, ref f, "material", b.sharedMaterial);
                if (b.sharedMesh) P(sb, ref f, "meshBounds", "[" + V(b.sharedMesh.bounds.center) + "," + V(b.sharedMesh.bounds.size) + "]");
            }
            else if (c is MeshFilter) { var m = ((MeshFilter)c).sharedMesh; PR(sb, ref f, "mesh", m); if (m) { P(sb, ref f, "verts", m.vertexCount.ToString()); P(sb, ref f, "bounds", "[" + V(m.bounds.center) + "," + V(m.bounds.size) + "]"); } }
            else if (c is Renderer)
            {
                var r = (Renderer)c; PM(sb, ref f, "materials", r.sharedMaterials);
                P(sb, ref f, "shadowCastingMode", Q(r.shadowCastingMode.ToString())); P(sb, ref f, "receiveShadows", B(r.receiveShadows));
                if (r is LineRenderer)
                {
                    var l = (LineRenderer)r;
                    P(sb, ref f, "useWorldSpace", B(l.useWorldSpace)); P(sb, ref f, "positionCount", l.positionCount.ToString());
                    P(sb, ref f, "startWidth", F(l.startWidth)); P(sb, ref f, "endWidth", F(l.endWidth)); P(sb, ref f, "numCapVertices", l.numCapVertices.ToString());
                    P(sb, ref f, "numCornerVertices", l.numCornerVertices.ToString()); P(sb, ref f, "textureMode", Q(l.textureMode.ToString()));
                    P(sb, ref f, "alignment", Q(l.alignment.ToString())); P(sb, ref f, "startColor", Val4(l.startColor)); P(sb, ref f, "endColor", Val4(l.endColor));
                    var pts = new Vector3[l.positionCount]; l.GetPositions(pts);
                    P(sb, ref f, "positions", "[" + string.Join(",", pts.Select(V).ToArray()) + "]");
                }
                if (r is ParticleSystemRenderer) P(sb, ref f, "particles", "true");
            }
            else if (c is AudioSource)
            {
                var a = (AudioSource)c;
                PR(sb, ref f, "clip", a.clip); P(sb, ref f, "mixerGroup", Q(a.outputAudioMixerGroup ? a.outputAudioMixerGroup.name : ""));
                P(sb, ref f, "mixer", Q(a.outputAudioMixerGroup && a.outputAudioMixerGroup.audioMixer ? a.outputAudioMixerGroup.audioMixer.name : ""));
                P(sb, ref f, "volume", F(a.volume)); P(sb, ref f, "pitch", F(a.pitch)); P(sb, ref f, "loop", B(a.loop)); P(sb, ref f, "playOnAwake", B(a.playOnAwake));
                P(sb, ref f, "mute", B(a.mute)); P(sb, ref f, "priority", a.priority.ToString()); P(sb, ref f, "spatialBlend", F(a.spatialBlend));
                P(sb, ref f, "dopplerLevel", F(a.dopplerLevel)); P(sb, ref f, "spread", F(a.spread)); P(sb, ref f, "rolloffMode", Q(a.rolloffMode.ToString()));
                P(sb, ref f, "minDistance", F(a.minDistance)); P(sb, ref f, "maxDistance", F(a.maxDistance)); P(sb, ref f, "bypassEffects", B(a.bypassEffects));
                P(sb, ref f, "reverbZoneMix", F(a.reverbZoneMix));
            }
            else if (c is TextMesh)
            {
                var t = (TextMesh)c;
                P(sb, ref f, "text", Q(t.text)); PR(sb, ref f, "font", t.font); P(sb, ref f, "fontSize", t.fontSize.ToString()); P(sb, ref f, "characterSize", F(t.characterSize));
                P(sb, ref f, "anchor", Q(t.anchor.ToString())); P(sb, ref f, "alignment", Q(t.alignment.ToString())); P(sb, ref f, "lineSpacing", F(t.lineSpacing)); P(sb, ref f, "color", Val4(t.color));
            }
            else if (c is HingeJoint)
            {
                var h = (HingeJoint)c;
                PR(sb, ref f, "connectedBody", h.connectedBody); P(sb, ref f, "anchor", V(h.anchor)); P(sb, ref f, "axis", V(h.axis));
                P(sb, ref f, "autoConfigureConnectedAnchor", B(h.autoConfigureConnectedAnchor)); P(sb, ref f, "connectedAnchor", V(h.connectedAnchor));
                P(sb, ref f, "useLimits", B(h.useLimits)); P(sb, ref f, "limitsMin", F(h.limits.min)); P(sb, ref f, "limitsMax", F(h.limits.max));
                P(sb, ref f, "useSpring", B(h.useSpring)); P(sb, ref f, "spring", F(h.spring.spring)); P(sb, ref f, "damper", F(h.spring.damper)); P(sb, ref f, "targetPosition", F(h.spring.targetPosition));
                P(sb, ref f, "useMotor", B(h.useMotor)); P(sb, ref f, "enableCollision", B(h.enableCollision)); P(sb, ref f, "enablePreprocessing", B(h.enablePreprocessing));
                P(sb, ref f, "breakForce", F(h.breakForce)); P(sb, ref f, "breakTorque", F(h.breakTorque));
            }
            else if (c is Joint) { var j = (Joint)c; PR(sb, ref f, "connectedBody", j.connectedBody); P(sb, ref f, "anchor", V(j.anchor)); P(sb, ref f, "axis", V(j.axis)); P(sb, ref f, "jointType", Q(c.GetType().Name)); }
            else if (c is ParticleSystem) P(sb, ref f, "particles", "true");
            else if (c is Animator) { var a = (Animator)c; PR(sb, ref f, "controller", a.runtimeAnimatorController); PR(sb, ref f, "avatar", a.avatar); P(sb, ref f, "applyRootMotion", B(a.applyRootMotion)); P(sb, ref f, "cullingMode", Q(a.cullingMode.ToString())); }
            else if (c is Light) { var l = (Light)c; P(sb, ref f, "lightType", Q(l.type.ToString())); P(sb, ref f, "color", Val4(l.color)); P(sb, ref f, "intensity", F(l.intensity)); P(sb, ref f, "range", F(l.range)); P(sb, ref f, "spotAngle", F(l.spotAngle)); P(sb, ref f, "shadows", Q(l.shadows.ToString())); }
            P(sb, ref f, "_unity", "true");
        }

        // ------------------------------------------------------------------ formatting
        static string F(float x) { return float.IsNaN(x) || float.IsInfinity(x) ? "0" : x.ToString("R", CI); }
        static string B(bool b) { return b ? "true" : "false"; }
        static string V(Vector3 v) { return "[" + F(v.x) + "," + F(v.y) + "," + F(v.z) + "]"; }
        static string V(Quaternion q) { return "[" + F(q.x) + "," + F(q.y) + "," + F(q.z) + "," + F(q.w) + "]"; }
        static string Q(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (var ch in s)
            {
                if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch < 32) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }
    }
}
