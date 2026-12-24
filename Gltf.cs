using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace PeriImporter
{
    public static class Gltf
    {
        public static ModelData Load(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            string json = null;
            byte[] glbBin = null;

            if (file.Length > 12 && file[0] == (byte)'g' && file[1] == (byte)'l' && file[2] == (byte)'T' && file[3] == (byte)'F')
            {
                int off = 12;
                while (off + 8 <= file.Length)
                {
                    int len = BitConverter.ToInt32(file, off);
                    int type = BitConverter.ToInt32(file, off + 4);
                    if (len <= 0 || off + 8 + len > file.Length) break;
                    if (type == 0x4E4F534A) json = Encoding.UTF8.GetString(file, off + 8, len);
                    else if (type == 0x004E4942) { glbBin = new byte[len]; Buffer.BlockCopy(file, off + 8, glbBin, 0, len); }
                    off += 8 + len;
                }
            }
            else json = Encoding.UTF8.GetString(file);

            if (json == null) throw new Exception("glTF: не найден чанк");

            var doc = Json.Parse(json);
            string dir = Path.GetDirectoryName(path);

            var bufsJ = doc["buffers"];
            int nb = bufsJ?.Count ?? 0;
            var bufs = new byte[nb][];
            for (int i = 0; i < nb; i++)
            {
                var b = bufsJ[i];
                string uri = b?["uri"]?.Str;
                if (string.IsNullOrEmpty(uri)) bufs[i] = glbBin ?? new byte[0];
                else if (uri.StartsWith("data:")) bufs[i] = FromDataUri(uri);
                else
                {
                    try { bufs[i] = File.ReadAllBytes(Combine(dir, uri)); }
                    catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("glTF: буфер не прочитан: " + uri + " (" + e.Message + ")"); bufs[i] = new byte[0]; }
                }
            }

            byte[] Buf(int i) => (i >= 0 && i < bufs.Length) ? bufs[i] : new byte[0];

            int CompSize(int ct) => ct == 5120 || ct == 5121 ? 1 : ct == 5122 || ct == 5123 ? 2 : ct == 5125 || ct == 5126 ? 4 : 1;

            float ReadComp(byte[] buf, int off, int ct, bool norm)
            {
                switch (ct)
                {
                    case 5120: { sbyte v = (sbyte)buf[off]; return norm ? Mathf.Max(v / 127f, -1f) : v; }
                    case 5121: { byte v = buf[off]; return norm ? v / 255f : v; }
                    case 5122: { short v = BitConverter.ToInt16(buf, off); return norm ? Mathf.Max(v / 32767f, -1f) : v; }
                    case 5123: { ushort v = BitConverter.ToUInt16(buf, off); return norm ? v / 65535f : v; }
                    case 5125: return BitConverter.ToUInt32(buf, off);
                    default: return BitConverter.ToSingle(buf, off);
                }
            }

            float[] ReadAccessor(int accIdx, int forcedComps = 0)
            {
                var a = doc["accessors"]?[accIdx];
                if (a == null) return new float[0];
                int bvIdx = a["bufferView"]?.Int ?? -1;
                if (bvIdx < 0) return new float[0];
                var view = doc["bufferViews"]?[bvIdx];
                if (view == null) return new float[0];
                byte[] buf = Buf(view["buffer"]?.Int ?? 0);
                int ct = a["componentType"]?.Int ?? 5126;
                int comps = forcedComps > 0 ? forcedComps : TypeComps(a["type"]?.Str);
                bool norm = a["normalized"] != null && a["normalized"].Bool;
                int start = (view["byteOffset"]?.Int ?? 0) + (a["byteOffset"]?.Int ?? 0);
                int stride = view["byteStride"]?.Int ?? 0;
                int cs = CompSize(ct);
                if (stride <= 0) stride = comps * cs;
                int count = a["count"]?.Int ?? 0;
                var res = new float[count * comps];
                int end = start + (count - 1) * stride + comps * cs;
                if (end > buf.Length)
                {
                    count = Math.Max(0, (buf.Length - start) / Math.Max(1, stride));
                    res = new float[count * comps];
                }
                for (int i = 0; i < count; i++)
                    for (int c = 0; c < comps; c++)
                        res[i * comps + c] = ReadComp(buf, start + i * stride + c * cs, ct, norm);
                return res;
            }

            int[] ReadIndices(int accIdx)
            {
                var f = ReadAccessor(accIdx, 1);
                var r = new int[f.Length];
                for (int i = 0; i < f.Length; i++) r[i] = (int)f[i];
                return r;
            }

            var imgCache = new Dictionary<int, byte[]>();
            byte[] ImageBytes(int imgIdx)
            {
                if (imgIdx < 0) return null;
                if (imgCache.TryGetValue(imgIdx, out var cached)) return cached;
                byte[] result = null;
                try
                {
                    var img = doc["images"]?[imgIdx];
                    if (img != null)
                    {
                        string uri = img["uri"]?.Str;
                        if (!string.IsNullOrEmpty(uri))
                        {
                            if (uri.StartsWith("data:")) result = FromDataUri(uri);
                            else
                            {
                                string p = Combine(dir, uri);
                                if (File.Exists(p)) result = File.ReadAllBytes(p);
                                else
                                {
                                    // ищет файл с таким именем рядом с модельк
                                    string name = Path.GetFileName(Uri.UnescapeDataString(uri).Replace('/', '\\'));
                                    string alt = Path.Combine(dir ?? "", name);
                                    if (File.Exists(alt)) result = File.ReadAllBytes(alt);
                                }
                            }
                        }
                        else if (img["bufferView"] != null)
                        {
                            int bvIdx = img["bufferView"].Int;
                            var view = doc["bufferViews"]?[bvIdx];
                            if (view != null)
                            {
                                byte[] buf = Buf(view["buffer"]?.Int ?? 0);
                                int off = view["byteOffset"]?.Int ?? 0;
                                int len = view["byteLength"]?.Int ?? 0;
                                if (off >= 0 && len > 0 && off + len <= buf.Length)
                                {
                                    result = new byte[len];
                                    Buffer.BlockCopy(buf, off, result, 0, len);
                                }
                            }
                        }
                    }
                }
                catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("glTF: изображение: " + e.Message); }
                imgCache[imgIdx] = result;
                return result;
            }

            var md = new ModelData();

            byte[] MaterialTexture(int matIdx)
            {
                var mat = doc["materials"]?[matIdx];
                if (mat == null) return null;
                var pbr = mat["pbrMetallicRoughness"];
                var bt = pbr?["baseColorTexture"];
                int texIdx = bt?["index"]?.Int ?? -1;
                if (texIdx < 0) return null;
                var tex = doc["textures"]?[texIdx];
                int src = tex?["source"]?.Int ?? -1;
                return ImageBytes(src);
            }

            string MaterialName(int matIdx)
            {
                var mat = doc["materials"]?[matIdx];
                return mat?["name"]?.Str;
            }

            void ApplyAlpha(int sub, int matIdx)
            {
                var mat = doc["materials"]?[matIdx];
                if (mat == null) return;

                var bcf = mat["pbrMetallicRoughness"]?["baseColorFactor"];
                if (bcf?.Arr != null && bcf.Arr.Count >= 4)
                    md.Colors[sub] = new Color(bcf.Arr[0].Float, bcf.Arr[1].Float, bcf.Arr[2].Float, bcf.Arr[3].Float);

                string am = mat["alphaMode"]?.Str;
                if (am == "BLEND")
                {
                    md.AlphaModes[sub] = ModelData.AlphaBlend;
                }
                else if (am == "MASK")
                {
                    md.AlphaModes[sub] = ModelData.AlphaCutout;
                    float c = mat["alphaCutoff"] != null ? mat["alphaCutoff"].Float : 0.5f;
                    md.Cutoffs[sub] = c > 0.01f ? c : 0.5f;
                }
                else
                {
                    var f = mat["pbrMetallicRoughness"]?["baseColorFactor"];
                    if (f?.Arr != null && f.Arr.Count >= 4 && f.Arr[3].Float < 0.99f)
                        md.AlphaModes[sub] = ModelData.AlphaBlend;
                    else
                        md.AlphaModes[sub] = ModelData.AlphaOpaque;
                }

                float cutoffNow = mat["alphaCutoff"] != null ? mat["alphaCutoff"].Float : 0.5f;
                float ga = Importer.GlassAlpha(mat["name"]?.Str, cutoffNow);
                if (ga > 0f)
                {
                    md.AlphaModes[sub] = ModelData.AlphaBlend;
                    md.Glass[sub] = true;
                    var col = md.Colors[sub];
                    col.a = ga;
                    md.Colors[sub] = col;
                }
            }

            void AddMesh(int meshIdx, Mat4 world, string partName = null)
            {
                var mesh = doc["meshes"]?[meshIdx];
                var prims = mesh?["primitives"];
                if (prims == null) return;
                for (int pi = 0; pi < prims.Count; pi++)
                {
                    var prim = prims[pi];
                    var attr = prim["attributes"];
                    int posAcc = attr?["POSITION"]?.Int ?? -1;
                    if (posAcc < 0) continue;

                    var pos = ReadAccessor(posAcc, 3);
                    int vn = pos.Length / 3;
                    if (vn == 0) continue;

                    var nrm = attr["NORMAL"] != null ? ReadAccessor(attr["NORMAL"].Int, 3) : null;
                    var uv = attr["TEXCOORD_0"] != null ? ReadAccessor(attr["TEXCOORD_0"].Int, 2) : null;

                    int[] idx;
                    if (prim["indices"] != null) idx = ReadIndices(prim["indices"].Int);
                    else { idx = new int[vn]; for (int i = 0; i < vn; i++) idx[i] = i; }
                    if (idx.Length < 3) continue;

                    int matIdx = prim["material"]?.Int ?? -1;
                    Vector3 nodePos = new Vector3(world.m03, world.m13, world.m23);
                    int sub = md.AddSubMesh(MaterialName(matIdx), partName, nodePos, partName != null);
                    md.Textures[sub] = MaterialTexture(matIdx);
                    ApplyAlpha(sub, matIdx);

                    int baseV = md.Verts.Count;
                    for (int i = 0; i < vn; i++)
                        md.Verts.Add(world.Point(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]));

                    for (int i = 0; i < vn; i++)
                    {
                        if (nrm != null && nrm.Length >= vn * 3)
                        {
                            var nv = world.Dir(nrm[i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2]);
                            float len = nv.magnitude;
                            md.Normals.Add(len > 0.00001f ? nv / len : Vector3.up);
                        }
                        else
                        {
                            md.Normals.Add(Vector3.zero);
                            md.HasNormals = false;
                        }
                    }

                    for (int i = 0; i < vn; i++)
                    {
                        if (uv != null && uv.Length >= vn * 2)
                            md.UVs.Add(new Vector2(uv[i * 2], 1f - uv[i * 2 + 1]));
                        else md.UVs.Add(Vector2.zero);
                    }

                    var tris = md.Tris[sub];
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        tris.Add(baseV + idx[i]);
                        tris.Add(baseV + idx[i + 1]);
                        tris.Add(baseV + idx[i + 2]);
                    }
                }
            }

            void Traverse(int nodeIdx, Mat4 parent, int depth)
            {
                if (depth > 64) return;
                var node = doc["nodes"]?[nodeIdx];
                if (node == null) return;

                Mat4 local;
                if (node["matrix"] != null)
                {
                    var arr = Json.Floats(node["matrix"]);
                    local = arr.Length >= 16 ? Mat4.FromColumnMajor(arr) : Mat4.Identity;
                }
                else
                {
                    var t = Vec3(node["translation"], Vector3.zero);
                    var s = Vec3(node["scale"], Vector3.one);
                    var q = node["rotation"] != null ? Json.Floats(node["rotation"]) : new[] { 0f, 0f, 0f, 1f };
                    local = Mat4.Translate(t.x, t.y, t.z) * Mat4.FromQuat(q[0], q[1], q[2], q[3]) * Mat4.Scale(s.x, s.y, s.z);
                }

                Mat4 world = parent * local;
                int meshIdx = node["mesh"]?.Int ?? -1;
                string partName = PartName(node["name"]?.Str);
                if (meshIdx >= 0) AddMesh(meshIdx, world, partName);

                var kids = node["children"];
                if (kids?.Arr != null)
                    for (int i = 0; i < kids.Arr.Count; i++) Traverse(kids.Arr[i].Int, world, depth + 1);
            }

            var scenes = doc["scenes"];
            if (scenes?.Arr != null && scenes.Arr.Count > 0)
            {
                int si = doc["scene"]?.Int ?? 0;
                if (si < 0 || si >= scenes.Arr.Count) si = 0;
                var nodes = scenes[si]?["nodes"];
                if (nodes?.Arr != null)
                    for (int i = 0; i < nodes.Arr.Count; i++) Traverse(nodes.Arr[i].Int, Mat4.Identity, 0);
            }
            else
            {
                var nodes = doc["nodes"];
                if (nodes?.Arr != null && md.Verts.Count == 0)
                    for (int i = 0; i < nodes.Arr.Count; i++)
                    {
                        var n = nodes[i];
                        if (n?["mesh"] != null) AddMesh(n["mesh"].Int, Mat4.Identity);
                    }
            }

            return md;
        }

        public static string PartName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.Trim().ToUpperInvariant();
            int dot = n.IndexOf('.');
            if (dot > 0) n = n.Substring(0, dot);
            if (n.StartsWith("WHEEL") || n.StartsWith("SEAT") || n.StartsWith("FARI")
                || n.StartsWith("POVOROT") || n.StartsWith("ZAD_FARI") || n.StartsWith("PERED_FARI")
                || n.StartsWith("STOP") || n.StartsWith("FOG") || n.StartsWith("ZAD_OGNI")
                || n.StartsWith("STEER") || n.StartsWith("EXTRA") || n.StartsWith("DYN_OBJ") || n.StartsWith("NOCOL") || n.StartsWith("RRL") || n.StartsWith("RRR")) return n;
            return null;
        }

        static Vector3 Vec3(Json j, Vector3 dflt)
        {
            if (j?.Arr == null || j.Arr.Count < 3) return dflt;
            return new Vector3(j.Arr[0].Float, j.Arr[1].Float, j.Arr[2].Float);
        }

        static int TypeComps(string t)
        {
            switch (t)
            {
                case "SCALAR": return 1;
                case "VEC2": return 2;
                case "VEC3": return 3;
                case "VEC4": return 4;
                case "MAT4": return 16;
                default: return 1;
            }
        }

        static string Combine(string dir, string uri)
        {
            string rel = Uri.UnescapeDataString(uri).Replace('\\', '/');
            if (Path.IsPathRooted(rel)) return rel;
            return Path.Combine(dir ?? "", rel);
        }

        static byte[] FromDataUri(string uri)
        {
            int comma = uri.IndexOf(',');
            if (comma < 0) return null;
            string meta = uri.Substring(5, comma - 5);
            string payload = uri.Substring(comma + 1);
            if (meta.IndexOf("base64", StringComparison.OrdinalIgnoreCase) >= 0)
                return Convert.FromBase64String(payload);
            return Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
        }
    }
}
