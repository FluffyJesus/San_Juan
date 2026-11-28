using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SanJuanShip
{
    /// Writes the full structure of every boat in the world (and the things they reference outside their own
    /// hierarchy) to BepInEx\plugins\SanJuanShip\dump\, so the donor clone can be built from facts.
    internal static class Dump
    {
        private static string Dir => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "dump");

        public static void WriteAll(string why)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var boats = UnityEngine.Object.FindObjectsOfType<BoatRefs>();
                var idx = new StringBuilder();
                idx.AppendLine("dump (" + why + ") " + DateTime.Now + ", boats with BoatRefs: " + boats.Length);
                foreach (var b in boats)
                {
                    var rb = b.GetComponent<Rigidbody>();
                    var so = b.GetComponent<SaveableObject>();
                    idx.AppendLine(string.Format("{0}  pos {1}  mass {2}  sceneIndex {3}  masts {4}  walkCol {5}",
                        b.name, b.transform.position.ToString("F1"), rb ? rb.mass.ToString("0") : "-",
                        so ? so.sceneIndex.ToString() : "-", CountMasts(b), b.walkCol ? Path(b.walkCol) : "null"));
                    File.WriteAllText(System.IO.Path.Combine(Dir, Safe(b.name) + ".txt"), Boat(b));
                }
                idx.AppendLine();
                idx.AppendLine("PrefabsDirectory.sails:");
                var pd = PrefabsDirectory.instance;
                if (pd != null && pd.sails != null)
                    for (int i = 0; i < pd.sails.Length; i++)
                    {
                        var s = pd.sails[i];
                        var sc = s ? s.GetComponent<Sail>() : null;
                        idx.AppendLine("  [" + i + "] " + (s ? s.name : "null") +
                                       (sc ? "  category=" + sc.category + " square=" + sc.squareSail + " area=" + sc.sailArea.ToString("0.#") + " installHeight=" + sc.installHeight.ToString("0.##") : ""));
                    }
                var wc = GameObject.Find("walk cols");
                idx.AppendLine();
                idx.AppendLine("walk cols: " + (wc ? Path(wc.transform) + " children " + wc.transform.childCount : "not found"));
                if (wc) foreach (Transform c in wc.transform) idx.AppendLine("  " + c.name + "  local " + c.localPosition.ToString("F1"));
                File.WriteAllText(System.IO.Path.Combine(Dir, "_index.txt"), idx.ToString());
                Plugin.Log.LogInfo("SanJuanShip dump written to " + Dir + " (" + boats.Length + " boats)");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("SanJuanShip dump failed: " + e);
            }
        }

        private static int CountMasts(BoatRefs b)
        {
            int n = 0;
            if (b.masts != null) foreach (var m in b.masts) if (m) n++;
            return n;
        }

        private static string Boat(BoatRefs b)
        {
            var sb = new StringBuilder();
            Transform root = b.transform;
            sb.AppendLine("=== " + b.name + " ===  world pos " + root.position.ToString("F2") + " rot " + root.eulerAngles.ToString("F1") +
                          "  scale " + root.lossyScale.ToString("F3"));
            sb.AppendLine();
            sb.AppendLine("##### hierarchy (components, colliders, renderers)");
            Tree(sb, root, root, 0);
            if (b.walkCol)
            {
                sb.AppendLine();
                sb.AppendLine("##### walkCol hierarchy: " + Path(b.walkCol) + "  world " + b.walkCol.position.ToString("F2"));
                Tree(sb, b.walkCol, b.walkCol, 0);
            }
            sb.AppendLine();
            sb.AppendLine("##### fields of every game component (EXT = reference outside this boat's hierarchy)");
            foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(true)) Fields(sb, c, root, b.walkCol);
            if (b.walkCol)
                foreach (var c in b.walkCol.GetComponentsInChildren<MonoBehaviour>(true)) Fields(sb, c, root, b.walkCol);
            return sb.ToString();
        }

        private static void Tree(StringBuilder sb, Transform t, Transform root, int depth)
        {
            if (depth > 12) return;
            var parts = new List<string>();
            foreach (var c in t.GetComponents<Component>())
            {
                if (c == null) { parts.Add("MISSING"); continue; }
                if (c is Transform) continue;
                parts.Add(Comp(c));
            }
            sb.Append(new string(' ', depth * 2)).Append(t.name)
              .Append(t.gameObject.activeSelf ? "" : " (inactive)")
              .Append("  L").Append(t.gameObject.layer).Append(t.tag != "Untagged" ? " tag=" + t.tag : "")
              .Append("  lp ").Append(t.localPosition.ToString("F2")).Append(" lr ").Append(t.localEulerAngles.ToString("F1"))
              .Append(t.localScale != Vector3.one ? " ls " + t.localScale.ToString("F3") : "")
              .Append("  [").Append(string.Join("; ", parts.ToArray())).AppendLine("]");
            for (int i = 0; i < t.childCount; i++) Tree(sb, t.GetChild(i), root, depth + 1);
        }

        private static string Comp(Component c)
        {
            string n = c.GetType().Name;
            var bc = c as BoxCollider; if (bc) return n + (bc.isTrigger ? " trig" : "") + " c" + bc.center.ToString("F2") + " s" + bc.size.ToString("F2");
            var cc = c as CapsuleCollider; if (cc) return n + (cc.isTrigger ? " trig" : "") + " c" + cc.center.ToString("F2") + " r" + cc.radius.ToString("F2") + " h" + cc.height.ToString("F2") + " dir" + cc.direction;
            var sc = c as SphereCollider; if (sc) return n + (sc.isTrigger ? " trig" : "") + " c" + sc.center.ToString("F2") + " r" + sc.radius.ToString("F2");
            var mc = c as MeshCollider; if (mc) return n + (mc.isTrigger ? " trig" : "") + (mc.convex ? " convex" : "") + " mesh=" + (mc.sharedMesh ? mc.sharedMesh.name + " v" + mc.sharedMesh.vertexCount + " b" + mc.sharedMesh.bounds.size.ToString("F2") : "null");
            var mf = c as MeshFilter; if (mf) return n + " " + (mf.sharedMesh ? mf.sharedMesh.name + " v" + mf.sharedMesh.vertexCount + " sub" + mf.sharedMesh.subMeshCount + " b" + mf.sharedMesh.bounds.center.ToString("F2") + "/" + mf.sharedMesh.bounds.size.ToString("F2") : "null");
            var r = c as Renderer;
            if (r)
            {
                var mats = new List<string>();
                foreach (var m in r.sharedMaterials) mats.Add(m ? m.name + "/" + (m.shader ? m.shader.name : "?") : "null");
                return n + (r.enabled ? "" : " off") + " mats=" + string.Join(",", mats.ToArray());
            }
            var rb = c as Rigidbody;
            if (rb) return n + " mass" + rb.mass + " drag" + rb.drag + " adrag" + rb.angularDrag + " com" + rb.centerOfMass.ToString("F2") + " it" + rb.inertiaTensor.ToString("F0") + (rb.isKinematic ? " kin" : "") + " interp" + rb.interpolation;
            var hj = c as HingeJoint;
            if (hj) return n + " conn=" + (hj.connectedBody ? hj.connectedBody.name : "null") + " anchor" + hj.anchor.ToString("F2") + " axis" + hj.axis.ToString("F2") + " limits" + hj.useLimits + "(" + hj.limits.min + "," + hj.limits.max + ") spring" + hj.useSpring + "(" + hj.spring.spring + "," + hj.spring.damper + ")";
            var j = c as Joint; if (j) return n + " conn=" + (j.connectedBody ? j.connectedBody.name : "null");
            var col = c as Collider; if (col) return n + (col.isTrigger ? " trig" : "");
            var mb = c as Behaviour; if (mb && !mb.enabled) return n + " off";
            return n;
        }

        private static void Fields(StringBuilder sb, MonoBehaviour c, Transform root, Transform walk)
        {
            if (c == null) return;
            var t = c.GetType();
            string asm = t.Assembly.GetName().Name;
            if (asm != "Assembly-CSharp" && asm != "Crest" && asm != "Assembly-CSharp-firstpass") return;
            sb.AppendLine("-- " + Path(c.transform) + " : " + t.Name + (c.enabled ? "" : " (disabled)"));
            for (var tt = t; tt != null && tt != typeof(MonoBehaviour); tt = tt.BaseType)
                foreach (var f in tt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!f.IsPublic && f.GetCustomAttributes(typeof(SerializeField), true).Length == 0) continue;
                    if (f.IsNotSerialized) continue;
                    object v;
                    try { v = f.GetValue(c); } catch { continue; }
                    sb.AppendLine("     " + f.Name + " = " + Val(v, root, walk, 0));
                }
        }

        private static string Val(object v, Transform root, Transform walk, int depth)
        {
            if (v == null) return "null";
            var uo = v as UnityEngine.Object;
            if (!ReferenceEquals(uo, null))
            {
                if (!uo) return "null(destroyed)";
                Transform tr = (uo as Component) ? ((Component)uo).transform : (uo as GameObject) ? ((GameObject)uo).transform : null;
                if (tr == null) return uo.GetType().Name + ":" + uo.name;
                string where = tr.IsChildOf(root) ? "" : (walk && tr.IsChildOf(walk)) ? " WALK" : " EXT";
                return uo.GetType().Name + ":" + Path(tr) + where;
            }
            if (v is string) return "\"" + v + "\"";
            if (v is Vector3) return ((Vector3)v).ToString("F3");
            if (v is Quaternion) return ((Quaternion)v).eulerAngles.ToString("F1");
            if (v is float) return ((float)v).ToString("0.####");
            var t = v.GetType();
            if (t.IsPrimitive || t.IsEnum) return v.ToString();
            var list = v as IList;
            if (list != null)
            {
                if (depth > 1) return "[" + list.Count + "]";
                var items = new List<string>();
                for (int i = 0; i < list.Count && i < 64; i++) items.Add(Val(list[i], root, walk, depth + 1));
                return "[" + list.Count + "] {" + string.Join(" | ", items.ToArray()) + (list.Count > 64 ? " ..." : "") + "}";
            }
            if (depth > 1) return t.Name;
            var fs = new List<string>();
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!f.IsPublic && f.GetCustomAttributes(typeof(SerializeField), true).Length == 0) continue;
                object fv; try { fv = f.GetValue(v); } catch { continue; }
                fs.Add(f.Name + "=" + Val(fv, root, walk, depth + 1));
            }
            return t.Name + "(" + string.Join(", ", fs.ToArray()) + ")";
        }

        internal static string Path(Transform t)
        {
            var s = t.name;
            for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s;
            return s;
        }

        private static string Safe(string n)
        {
            foreach (var ch in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(ch, '_');
            return n;
        }
    }
}
