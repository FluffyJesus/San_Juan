using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace SanJuanShip
{
    /// Minimal OBJ reader for our own export (68_export_unity.py): 'o' objects, 'usemtl' submeshes,
    /// faces 'a//na b//nb c//nc' or 'a b c' (triangles, already in Unity space and winding).
    internal class ObjPart
    {
        public string Name;
        public Mesh Mesh;
        public List<string> Materials = new List<string>();
    }

    internal static class ObjLoader
    {
        public static List<ObjPart> Load(string path)
        {
            var parts = new List<ObjPart>();
            var V = new List<Vector3>(); var N = new List<Vector3>();
            string name = null; string mat = "default";
            Dictionary<string, List<int>> subs = null; List<string> order = null;
            List<Vector3> pv = null, pn = null; Dictionary<long, int> map = null;
            var ci = CultureInfo.InvariantCulture;

            System.Action flush = () =>
            {
                if (name == null || pv == null || pv.Count == 0) return;
                var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                m.SetVertices(pv);
                bool hasN = pn.Count == pv.Count;
                if (hasN) m.SetNormals(pn);
                m.subMeshCount = order.Count;
                for (int i = 0; i < order.Count; i++) m.SetTriangles(subs[order[i]], i);
                if (!hasN) m.RecalculateNormals();
                m.RecalculateBounds();
                parts.Add(new ObjPart { Name = name, Mesh = m, Materials = new List<string>(order) });
            };

            foreach (var raw in File.ReadAllLines(path))
            {
                if (raw.Length < 2 || raw[0] == '#') continue;
                var t = raw.Split(' ');
                switch (t[0])
                {
                    case "v": V.Add(new Vector3(float.Parse(t[1], ci), float.Parse(t[2], ci), float.Parse(t[3], ci))); break;
                    case "vn": N.Add(new Vector3(float.Parse(t[1], ci), float.Parse(t[2], ci), float.Parse(t[3], ci))); break;
                    case "o":
                        flush();
                        name = raw.Substring(2).Trim(); mat = "default";
                        subs = new Dictionary<string, List<int>>(); order = new List<string>();
                        pv = new List<Vector3>(); pn = new List<Vector3>(); map = new Dictionary<long, int>();
                        break;
                    case "usemtl": mat = raw.Substring(7).Trim(); break;
                    case "f":
                        if (!subs.ContainsKey(mat)) { subs[mat] = new List<int>(); order.Add(mat); }
                        for (int k = 1; k <= 3; k++)
                        {
                            var s = t[k].Split('/');
                            int vi = int.Parse(s[0]) - 1;
                            int ni = s.Length >= 3 && s[2].Length > 0 ? int.Parse(s[2]) - 1 : -1;
                            long key = ((long)vi << 32) | (uint)(ni + 1);
                            int idx;
                            if (!map.TryGetValue(key, out idx))
                            {
                                idx = pv.Count; map[key] = idx;
                                pv.Add(V[vi]);
                                if (ni >= 0) pn.Add(N[ni]);
                            }
                            subs[mat].Add(idx);
                        }
                        break;
                }
            }
            flush();
            return parts;
        }
    }
}
