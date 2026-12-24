using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace PeriImporter
{
    internal class FNode
    {
        public string Name = "";
        public List<object> P = new List<object>();
        public List<FNode> C = new List<FNode>();

        public FNode Child(string name)
        {
            for (int i = 0; i < C.Count; i++) if (C[i].Name == name) return C[i];
            return null;
        }

        public List<FNode> Kids(string name)
        {
            var r = new List<FNode>();
            for (int i = 0; i < C.Count; i++) if (C[i].Name == name) r.Add(C[i]);
            return r;
        }

        public string S(int i) => i >= 0 && i < P.Count ? P[i] as string : null;

        public long L(int i)
        {
            if (i < 0 || i >= P.Count) return 0;
            var p = P[i];
            if (p is long l) return l;
            if (p is int ii) return ii;
            if (p is short s) return s;
            if (p is double d) return (long)d;
            if (p is float f) return (long)f;
            return 0;
        }
    }

    /// <summary>Чтение бинарного FBX (Kaydara FBX Binary, версии 7000+).</summary>
    public static class Fbx
    {
        public static ModelData Load(string path)
        {
            var root = Parse(path);
            return Convert(root, Path.GetDirectoryName(path));
        }

        // ---------- парсер ----------

        static List<FNode> Parse(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 32) throw new Exception("файл слишком маленький");

            if (Encoding.ASCII.GetString(bytes, 0, 18) != "Kaydara FBX Binary")
            {
                // текстовый FBX
                string head = Encoding.ASCII.GetString(bytes, 0, Math.Min(300, bytes.Length));
                if (head.IndexOf("FBX", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new Exception("это не FBX-файл");
                var ascii = FbxAscii.Parse(path);
                if (ascii.Count == 0) throw new Exception("FBX: не удалось прочитать текстовый файл");
                return ascii;
            }

            int version = BitConverter.ToInt32(bytes, 23);
            if (version < 7000) throw new Exception("слишком старая версия FBX: " + version);
            bool wide = version >= 7500;

            using var ms = new MemoryStream(bytes);
            using var br = new BinaryReader(ms);
            br.BaseStream.Position = 27;

            var nodes = new List<FNode>();
            while (br.BaseStream.Position < bytes.Length)
            {
                var n = ReadNode(br, wide);
                if (n == null) break;
                nodes.Add(n);
            }
            return nodes;
        }

        static FNode ReadNode(BinaryReader br, bool wide)
        {
            long st = br.BaseStream.Position;
            long endOffset = wide ? br.ReadInt64() : br.ReadUInt32();
            long numProps = wide ? br.ReadInt64() : br.ReadUInt32();
            long propLen = wide ? br.ReadInt64() : br.ReadUInt32();
            int nameLen = br.ReadByte();
            if (endOffset == 0 || nameLen == 0) return null;
            if (endOffset <= st || endOffset > br.BaseStream.Length) return null;

            var node = new FNode { Name = Encoding.ASCII.GetString(br.ReadBytes(nameLen)) };
            long propEnd = br.BaseStream.Position + propLen;
            while (br.BaseStream.Position < propEnd && node.P.Count < numProps)
                node.P.Add(ReadProp(br));

            while (br.BaseStream.Position < endOffset)
            {
                long before = br.BaseStream.Position;
                var child = ReadNode(br, wide);
                if (child == null) break;
                node.C.Add(child);
                if (br.BaseStream.Position <= before) break;
            }
            if (br.BaseStream.Position < endOffset) br.BaseStream.Position = endOffset;
            return node;
        }

        static object ReadProp(BinaryReader br)
        {
            char t = (char)br.ReadByte();
            switch (t)
            {
                case 'Y': return br.ReadInt16();
                case 'C': return br.ReadByte() != 0;
                case 'I': return br.ReadInt32();
                case 'F': return br.ReadSingle();
                case 'D': return br.ReadDouble();
                case 'L': return br.ReadInt64();
                case 'S':
                {
                    int len = br.ReadInt32();
                    var b = br.ReadBytes(len);
                    return Encoding.UTF8.GetString(b);
                }
                case 'R': return br.ReadBytes(br.ReadInt32());
                case 'f': return ReadArray<float>(br, 4, (b, o) => BitConverter.ToSingle(b, o));
                case 'd': return ReadArray<double>(br, 8, (b, o) => BitConverter.ToDouble(b, o));
                case 'i': return ReadArray<int>(br, 4, (b, o) => BitConverter.ToInt32(b, o));
                case 'l': return ReadArray<long>(br, 8, (b, o) => BitConverter.ToInt64(b, o));
                case 'b': return ReadArray<bool>(br, 1, (b, o) => b[o] != 0);
                default: throw new Exception("FBX: неизвестный тип свойства '" + t + "'");
            }
        }

        static T[] ReadArray<T>(BinaryReader br, int elem, Func<byte[], int, T> conv)
        {
            uint count = br.ReadUInt32();
            uint encoding = br.ReadUInt32();
            uint compLen = br.ReadUInt32();
            byte[] raw;
            if (encoding == 0)
            {
                raw = br.ReadBytes((int)(count * elem));
            }
            else
            {
                raw = br.ReadBytes((int)compLen);
                raw = Inflate(raw);
            }
            if (raw.Length < count * elem) throw new Exception("FBX: битый массив");
            var res = new T[count];
            for (long i = 0; i < count; i++) res[i] = conv(raw, (int)(i * elem));
            return res;
        }

        static byte[] Inflate(byte[] data)
        {
            try
            {
                using var input = new MemoryStream(data);
                using var z = new System.IO.Compression.ZLibStream(input, System.IO.Compression.CompressionMode.Decompress);
                using var output = new MemoryStream();
                z.CopyTo(output);
                return output.ToArray();
            }
            catch (Exception e)
            {
                throw new Exception("FBX: не удалось распаковать массив (" + e.Message + ")");
            }
        }

        // ---------- геометрия ----------

        static double[] AsDouble(FNode n)
        {
            if (n == null || n.P.Count == 0) return null;
            switch (n.P[0])
            {
                case double[] d: return d;
                case float[] f: { var r = new double[f.Length]; for (int i = 0; i < f.Length; i++) r[i] = f[i]; return r; }
                case int[] i: { var r = new double[i.Length]; for (int k = 0; k < i.Length; k++) r[k] = i[k]; return r; }
            }
            return null;
        }

        static int[] AsInt(FNode n)
        {
            if (n == null || n.P.Count == 0) return null;
            switch (n.P[0])
            {
                case int[] i: return i;
                case long[] l: { var r = new int[l.Length]; for (int k = 0; k < l.Length; k++) r[k] = (int)l[k]; return r; }
                case double[] d: { var r = new int[d.Length]; for (int k = 0; k < d.Length; k++) r[k] = (int)d[k]; return r; }
            }
            return null;
        }

        static Vector3 PropVec(FNode p70, string name)
        {
            if (p70 == null) return Vector3.zero;
            foreach (var p in p70.Kids("P"))
            {
                string n = p.S(0);
                if (n != name && n != name.Replace(" ", "")) continue;
                var nums = new List<double>();
                for (int i = 1; i < p.P.Count; i++)
                {
                    switch (p.P[i])
                    {
                        case double d: nums.Add(d); break;
                        case float f: nums.Add(f); break;
                        case int n2: nums.Add(n2); break;
                        case long l: nums.Add(l); break;
                    }
                }
                if (nums.Count >= 3) return new Vector3((float)nums[nums.Count - 3], (float)nums[nums.Count - 2], (float)nums[nums.Count - 1]);
                if (nums.Count == 1) return new Vector3((float)nums[0], 0f, 0f);
            }
            return Vector3.zero;
        }

        static float PropFloat(FNode p70, string name)
        {
            if (p70 == null) return 0f;
            foreach (var p in p70.Kids("P"))
            {
                string n = p.S(0);
                if (n != name && n != name.Replace(" ", "")) continue;
                for (int i = 1; i < p.P.Count; i++)
                {
                    switch (p.P[i])
                    {
                        case double d: return (float)d;
                        case float f: return f;
                        case int n2: return n2;
                        case long l: return l;
                    }
                }
            }
            return 0f;
        }

        static Mat4 LocalMatrix(FNode model)
        {
            var p70 = model.Child("Properties70");
            Vector3 t = PropVec(p70, "Lcl Translation");
            Vector3 r = PropVec(p70, "Lcl Rotation");
            Vector3 s = PropVec(p70, "Lcl Scaling");
            if (s.x == 0f && s.y == 0f && s.z == 0f) s = Vector3.one;
            Vector3 pre = PropVec(p70, "PreRotation");

            var m = Mat4.Translate(t.x, t.y, t.z);
            if (pre.sqrMagnitude > 0.0001f) m = m * Mat4.EulerXYZ(pre.x, pre.y, pre.z);
            m = m * Mat4.EulerXYZ(r.x, r.y, r.z);
            m = m * Mat4.Scale(s.x, s.y, s.z);
            return m;
        }

        static ModelData Convert(List<FNode> root, string dir)
        {
            var md = new ModelData();
            var objects = root.FirstOrDefault(n => n.Name == "Objects");
            if (objects == null) throw new Exception("FBX: нет секции Objects");

            var byId = new Dictionary<long, FNode>();
            foreach (var o in objects.C)
            {
                long id = o.L(0);
                if (id != 0 && !byId.ContainsKey(id)) byId[id] = o;
            }

            var parentOf = new Dictionary<long, long>();
            var conns = root.FirstOrDefault(n => n.Name == "Connections");
            if (conns != null)
            {
                foreach (var c in conns.Kids("C"))
                {
                    if (c.S(0) != "OO") continue;
                    long child = c.L(1), parent = c.L(2);
                    if (!parentOf.ContainsKey(child)) parentOf[child] = parent;
                }
            }

            var worldCache = new Dictionary<long, Mat4>();
            Mat4 World(long id, int depth)
            {
                if (worldCache.TryGetValue(id, out var cached)) return cached;
                if (depth > 64) return Mat4.Identity;
                Mat4 local = byId.TryGetValue(id, out var node) && IsClass(node, "Model") ? LocalMatrix(node) : Mat4.Identity;
                if (parentOf.TryGetValue(id, out long pid) && pid != 0 && byId.ContainsKey(pid))
                    local = World(pid, depth + 1) * local;
                worldCache[id] = local;
                return local;
            }

            int geoSeen = 0, geoNoData = 0;
            foreach (var geo in objects.Kids("Geometry"))
            {
                if (!IsClass(geo, "Geometry")) continue;
                string subType = geo.S(2);
                if (subType != null && subType != "Mesh") continue;
                geoSeen++;

                var vertsRaw = AsDouble(geo.Child("Vertices"));
                var pvi = AsInt(geo.Child("PolygonVertexIndex"));
                if (vertsRaw == null || pvi == null || vertsRaw.Length < 3 || pvi.Length < 3) { geoNoData++; continue; }

                long geoId = geo.L(0);
                long modelId = parentOf.TryGetValue(geoId, out var mid) ? mid : 0;
                Mat4 world = modelId != 0 ? World(modelId, 0) : Mat4.Identity;

                // UV
                var uvLayer = geo.Child("LayerElementUV");
                double[] uvRaw = uvLayer != null ? AsDouble(uvLayer.Child("UV")) : null;
                int[] uvIdx = uvLayer != null ? AsInt(uvLayer.Child("UVIndex")) : null;
                string uvMap = uvLayer?.Child("MappingInformationType")?.S(0);
                string uvRef = uvLayer?.Child("ReferenceInformationType")?.S(0);

                // нормали
                var nLayer = geo.Child("LayerElementNormal");
                double[] nRaw = nLayer != null ? AsDouble(nLayer.Child("Normals")) : null;
                int[] nIdx = nLayer != null ? AsInt(nLayer.Child("NormalsIndex")) : null;
                string nMap = nLayer?.Child("MappingInformationType")?.S(0);
                string nRef = nLayer?.Child("ReferenceInformationType")?.S(0);

                // материал
                string matName = null;
                long matId = 0;
                foreach (var kv in parentOf)
                {
                    if (kv.Value != modelId) continue;
                    if (byId.TryGetValue(kv.Key, out var mn) && IsClass(mn, "Material")) { matId = kv.Key; matName = mn.S(2); break; }
                }

                // имя объекта (WHEEL_FL / SEAT_POS) для частей машины
                string part = null;
                if (modelId != 0 && byId.TryGetValue(modelId, out var modelNode))
                {
                    string rawName = modelNode.S(1);
                    if (!string.IsNullOrEmpty(rawName))
                    {
                        int z = rawName.IndexOf('\0');
                        string nm = z > 0 ? rawName.Substring(0, z) : rawName;
                        part = Gltf.PartName(nm);
                    }
                }
                int sub = md.AddSubMesh(matName, part, new Vector3(world.m03, world.m13, world.m23), part != null);
                md.Textures[sub] = FindTexture(byId, parentOf, matId, dir);
                md.AlphaModes[sub] = ModelData.AlphaAuto;

                // цвет материала (для моделей без текстуры)
                if (matId != 0 && byId.TryGetValue(matId, out var matNode))
                {
                    var p70 = matNode.Child("Properties70");
                    Vector3 dc = PropVec(p70, "DiffuseColor");
                    float alpha = 1f;
                    float op = PropFloat(p70, "Opacity");
                    if (op > 0.001f && op < 1f) alpha = op;
                    float tf = PropFloat(p70, "TransparencyFactor");
                    if (tf > 0.001f && tf < 1f) alpha = 1f - tf;
                    if (dc != Vector3.zero)
                        md.Colors[sub] = new Color(dc.x, dc.y, dc.z, alpha);
                    else if (alpha < 1f)
                        md.Colors[sub] = new Color(1f, 1f, 1f, alpha);
                }

                // стекло по имени материала: steklo1..steklo10 / glass
                float ga = Importer.GlassAlpha(matName, 0.5f);
                if (ga > 0f)
                {
                    md.AlphaModes[sub] = ModelData.AlphaBlend;
                    md.Glass[sub] = true;
                    var col = md.Colors[sub];
                    col.a = ga;
                    md.Colors[sub] = col;
                }

                int baseVert = md.Verts.Count;
                int polyStart = 0;
                int vcount = vertsRaw.Length / 3;

                for (int i = 0; i < pvi.Length; i++)
                {
                    int raw = pvi[i];
                    bool closePoly = raw < 0;
                    int cp = closePoly ? ~raw : raw;
                    if (cp < 0 || cp >= vcount) { cp = 0; }
                    if (cp >= vcount) continue;

                    md.Verts.Add(world.Point((float)vertsRaw[cp * 3], (float)vertsRaw[cp * 3 + 1], (float)vertsRaw[cp * 3 + 2]));

                    // UV
                    if (uvRaw != null && uvRaw.Length >= 2)
                    {
                        int k = MapIndex(uvMap, uvRef, uvIdx, i, cp);
                        int max = uvRaw.Length / 2 - 1;
                        if (k < 0 || k > max) k = 0;
                        md.UVs.Add(new Vector2((float)uvRaw[k * 2], (float)uvRaw[k * 2 + 1]));
                    }
                    else md.UVs.Add(Vector2.zero);

                    // нормаль
                    if (nRaw != null && nRaw.Length >= 3)
                    {
                        int k = MapIndex(nMap, nRef, nIdx, i, cp);
                        int max = nRaw.Length / 3 - 1;
                        if (k < 0 || k > max) k = 0;
                        var nv = world.Dir((float)nRaw[k * 3], (float)nRaw[k * 3 + 1], (float)nRaw[k * 3 + 2]);
                        float len = nv.magnitude;
                        md.Normals.Add(len > 0.00001f ? nv / len : Vector3.up);
                    }
                    else
                    {
                        md.Normals.Add(Vector3.zero);
                        md.HasNormals = false;
                    }

                    if (closePoly)
                    {
                        int n = i - polyStart + 1;
                        for (int t = 1; t + 1 < n; t++)
                        {
                            md.Tris[sub].Add(baseVert + polyStart);
                            md.Tris[sub].Add(baseVert + polyStart + t);
                            md.Tris[sub].Add(baseVert + polyStart + t + 1);
                        }
                        polyStart = i + 1;
                    }
                }
            }

            md.Info = $"Geometry: {geoSeen}, без вершин: {geoNoData}";
            return md;
        }

        /// <summary>В FBX тип объекта бывает "Geometry", "Geometry::Cube" или "имя\\0\\1Geometry".</summary>
        static bool IsClass(FNode n, string cls)
        {
            string v = n.S(1);
            return v != null && v.IndexOf(cls, StringComparison.Ordinal) >= 0;
        }

        static int MapIndex(string map, string refType, int[] idx, int corner, int controlPoint)
        {
            bool perCorner = map == null || map.StartsWith("ByPolygonVertex") || map.StartsWith("ByPolygon");
            int b = perCorner ? corner : controlPoint;
            if (refType != null && refType.StartsWith("IndexTo") && idx != null)
                return (b >= 0 && b < idx.Length) ? idx[b] : b;
            return b;
        }

        static byte[] FindTexture(Dictionary<long, FNode> byId, Dictionary<long, long> parentOf, long matId, string dir)
        {
            if (matId == 0 || dir == null) return null;
            foreach (var kv in parentOf)
            {
                if (kv.Value != matId) continue;
                if (!byId.TryGetValue(kv.Key, out var tn) || !IsClass(tn, "Texture")) continue;
                string rel = tn.Child("RelativeFilename")?.S(0) ?? tn.Child("FileName")?.S(0);
                var data = ResolveTexture(rel, dir);
                if (data != null) return data;
            }
            return null;
        }

        public static byte[] ResolveTexture(string rel, string dir)
        {
            if (string.IsNullOrEmpty(rel) || dir == null) return null;
            string clean = rel.Replace('\\', '/');
            string name = clean.Substring(clean.LastIndexOf('/') + 1);
            var candidates = new List<string>
            {
                Path.Combine(dir, name),
                rel,
                Path.Combine(dir, Path.GetFileName(rel))
            };
            foreach (var c in candidates)
            {
                try { if (!string.IsNullOrEmpty(c) && File.Exists(c)) return File.ReadAllBytes(c); }
                catch { }
            }
            return null;
        }
    }
}
