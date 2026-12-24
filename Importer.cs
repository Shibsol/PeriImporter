using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PeriImporter
{
    /// <summary>Промежуточные данные модели: общий список вершин + сабмеши по материалам.</summary>
    public class ModelData
    {
        public const int AlphaOpaque = 0;
        public const int AlphaCutout = 1;
        public const int AlphaBlend = 2;
        public const int AlphaAuto = 3;

        public string Name = "model";
        public List<Vector3> Verts = new List<Vector3>();
        public List<Vector3> Normals = new List<Vector3>();
        public List<Vector2> UVs = new List<Vector2>();
        public List<List<int>> Tris = new List<List<int>>();
        public List<byte[]> Textures = new List<byte[]>();
        public List<string> MatNames = new List<string>();
        public List<int> AlphaModes = new List<int>();
        public List<float> Cutoffs = new List<float>();
        public List<Color> Colors = new List<Color>();
        public List<string> Parts = new List<string>();
        public List<Vector3> PartPivots = new List<Vector3>();
        public List<bool> HasPartPivot = new List<bool>();
        public List<bool> Glass = new List<bool>();
        public bool HasNormals = true;
        public string Info;

        public int AddSubMesh(string matName, string part = null, Vector3 pivot = default, bool hasPivot = false)
        {
            Tris.Add(new List<int>());
            Textures.Add(null);
            MatNames.Add(matName ?? "");
            AlphaModes.Add(AlphaOpaque);
            Cutoffs.Add(0.5f);
            Colors.Add(Color.white);
            Glass.Add(false);
            Parts.Add(part);
            PartPivots.Add(pivot);
            HasPartPivot.Add(hasPivot);
            return Tris.Count - 1;
        }
    }

    public class MeshChunk
    {
        public Mesh Mesh;
        public Material[] Materials;
        public string Part;
        public Vector3 PartCenter;
    }

    public class ModelAsset
    {
        public List<MeshChunk> Chunks = new List<MeshChunk>();
        public Bounds Bounds;
        public string Error;
        public int TriangleCount;
        public int VertexCount;
        public Dictionary<string, int> TriByMat = new Dictionary<string, int>();
        public int MaterialCount;

        public bool IsValid => Chunks.Count > 0;
    }

    public static class Importer
    {
        static readonly Dictionary<string, ModelAsset> Cache = new Dictionary<string, ModelAsset>();
        static int logBudget = 200;

        public static void ClearCache()
        {
            Cache.Clear();
            TexCache.Clear();
            AlphaCache.Clear();
            SoftCache.Clear();
            if (templates != null) templates = null;
        }

        public static ModelAsset Get(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return new ModelAsset { Error = "файл не найден" };

                if (Cache.TryGetValue(path, out var cached) && cached.IsValid)
                    return cached;

                var sw = System.Diagnostics.Stopwatch.StartNew();
                ModelData data;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".gltf" || ext == ".glb") data = Gltf.Load(path);
                else if (ext == ".fbx") data = Fbx.Load(path);
                else return new ModelAsset { Error = "неизвестный формат " + ext };

                data.Name = Path.GetFileNameWithoutExtension(path);
                FillMissingTextures(data, Path.GetDirectoryName(path));

                var asset = Build(data);
                if (asset == null || !asset.IsValid)
                {
                    PeriImporterPlugin.Logr?.LogError($"Mdl '{data.Name}' not loaded: {asset?.Error} " +
                                                      $"(highs {data.Verts.Count}, submesh {data.Tris.Count})");
                    return asset ?? new ModelAsset { Error = "model didnt bulit" };
                }
                Cache[path] = asset;
                PeriImporterPlugin.Logr?.LogDebug($"Mdl '{data.Name}' loaded in {sw.ElapsedMilliseconds} ms: " +
                                                 $"{asset.VertexCount} heights, {asset.MaterialCount} mats, {asset.Chunks.Count} chunks.");
                return asset;
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogError("Error loadding model " + path + ": " + e);
                return new ModelAsset { Error = e.Message };
            }
        }

        static void FillMissingTextures(ModelData d, string dir)
        {
            if (d.Tris.Count == 0) return;
            bool anyMissing = d.Textures.Any(t => t == null);
            if (!anyMissing) return;

            var imgs = new List<string>();
            try
            {
                if (Directory.Exists(dir))
                    imgs = Directory.GetFiles(dir)
                        .Where(f => { var e = Path.GetExtension(f).ToLowerInvariant(); return e == ".png" || e == ".jpg" || e == ".jpeg"; })
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch { }
            if (imgs.Count == 0) return;

            for (int i = 0; i < d.Tris.Count; i++)
            {
                if (d.Textures[i] != null) continue;
                string pick = null;
                if (imgs.Count == 1) pick = imgs[0];
                else
                {
                    string hint = (d.MatNames[i] ?? "").ToLowerInvariant();
                    if (hint.Length > 2)
                        pick = imgs.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains(hint));
                    if (pick == null) pick = imgs[i % imgs.Count];
                }
                try { d.Textures[i] = File.ReadAllBytes(pick); }
                catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("Tex non readen: " + pick + " (" + e.Message + ")"); }
            }
        }

        public static ModelAsset Build(ModelData d)
        {
            if (d.Tris.Count == 0 || d.Verts.Count == 0)
                return new ModelAsset { Error = "mdl has no geometry" + (string.IsNullOrEmpty(d.Info) ? "" : " (" + d.Info + ")") };

            // разъеб пустых кусков говна треугольники йоу ееееееее
            var keep = new List<int>();
            for (int i = 0; i < d.Tris.Count; i++) if (d.Tris[i].Count >= 3) keep.Add(i);
            if (keep.Count == 0) return new ModelAsset { Error = "no triangles in a model" + (string.IsNullOrEmpty(d.Info) ? "" : " (" + d.Info + ")") };

            var verts = d.Verts.ToArray();
            var normals = (d.HasNormals && d.Normals.Count == d.Verts.Count) ? d.Normals.ToArray() : CalcNormals(verts, d, keep);
            var uvs = d.UVs.Count == d.Verts.Count ? d.UVs.ToArray() : null;
            var bounds = CalcBounds(verts);

            int triCount = 0;
            foreach (int sub in keep) triCount += d.Tris[sub].Count / 3;

            // РЕЗНЯ НА ЧАНКИ
            var asset = new ModelAsset { Bounds = bounds, TriangleCount = triCount, VertexCount = verts.Length, MaterialCount = keep.Count };
            const int MaxSub = 24;

            void AddChunk(List<int> subs, string part)
            {
                int count = subs.Count;
                if (count == 0) return;

                Vector3 center = Vector3.zero;
                if (part != null)
                {
                    // центрирование хуйни
                    Vector3 min = Vector3.zero, max = Vector3.zero;
                    bool first = true;
                    foreach (int sub in subs)
                    {
                        var tri = d.Tris[sub];
                        for (int k = 0; k < tri.Count; k++)
                        {
                            int idx = tri[k];
                            if (idx < 0 || idx >= verts.Length) continue;
                            var v = verts[idx];
                            if (first) { min = v; max = v; first = false; }
                            else { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
                        }
                    }
                    if (!first) center = (min + max) * 0.5f;
                }

                var mesh = new Mesh();
                mesh.name = part ?? (d.Name + "_" + asset.Chunks.Count);
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

                var remap = new int[verts.Length];
                for (int i = 0; i < remap.Length; i++) remap[i] = -1;
                var newVerts = new List<Vector3>();
                var newNormals = new List<Vector3>();
                var newUVs = new List<Vector2>();
                var chunkTris = new List<int[]>(count);

                foreach (int sub in subs)
                {
                    var tri = d.Tris[sub];
                    var outTri = new List<int>(tri.Count);
                    for (int k = 0; k + 2 < tri.Count; k += 3)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            int idx = tri[k + c];
                            if (idx < 0 || idx >= verts.Length) { outTri.Add(-1); continue; }
                            if (remap[idx] < 0)
                            {
                                remap[idx] = newVerts.Count;
                                newVerts.Add(verts[idx] - center);
                                newNormals.Add(normals[idx]);
                                newUVs.Add(uvs != null ? uvs[idx] : Vector2.zero);
                            }
                            outTri.Add(remap[idx]);
                        }
                    }
                    chunkTris.Add(outTri.ToArray());
                }

                mesh.vertices = newVerts.ToArray();
                mesh.normals = newNormals.ToArray();
                mesh.uv = newUVs.ToArray();
                mesh.subMeshCount = count;
                for (int i = 0; i < count; i++)
                {
                    var tri = chunkTris[i];
                    if (tri.Length == 0 || tri.Any(x => x < 0))
                        tri = tri.Where(x => x >= 0).ToArray();
                    if (tri.Length % 3 != 0) tri = tri.Take(tri.Length - tri.Length % 3).ToArray();
                    mesh.SetTriangles(tri, i);
                }
                mesh.bounds = CalcBounds(newVerts.ToArray());
                if (part != null)
                    PeriImporterPlugin.Logr?.LogDebug($"[part] {part}: submeshes {count}, heights {newVerts.Count}, center {center}, bounds {mesh.bounds.extents}, " +
                        $"mats: {(count > 0 ? d.MatNames[subs[0]] : "-")}, {(count > 1 ? d.MatNames[subs[1]] : "-")}");

                var mats = new Material[count];
                for (int i = 0; i < count; i++)
                {
                    int sub = subs[i];
                    mats[i] = MakeMaterial(d.Textures[sub], d.MatNames[sub], d.AlphaModes[sub], d.Cutoffs[sub], d.Colors[sub], d.Glass[sub]);
                }

                asset.Chunks.Add(new MeshChunk { Mesh = mesh, Materials = mats, Part = part, PartCenter = center });
            }

            // partmao subparter debug 1337
            try
            {
                for (int i = 0; i < d.Parts.Count; i++)
                {
                    if (string.IsNullOrEmpty(d.Parts[i])) continue;
                    Vector3 pv = i < d.PartPivots.Count ? d.PartPivots[i] : Vector3.zero;
                    PeriImporterPlugin.Logr?.LogDebug($"[partmap] {i}: {d.Parts[i]} mat={d.MatNames[i]} pivot={pv}");
                }
            }
            catch { }

            // wheel namer
            var normal = new List<int>();
            var parts = new Dictionary<string, List<int>>();
            var partOrder = new List<string>();
            foreach (int sub in keep)
            {
                string part = sub < d.Parts.Count ? d.Parts[sub] : null;
                if (string.IsNullOrEmpty(part)) { normal.Add(sub); continue; }
                if (!parts.TryGetValue(part, out var lst)) { lst = new List<int>(); parts[part] = lst; partOrder.Add(part); }
                lst.Add(sub);
            }
            // stats
            try
            {
                for (int i = 0; i < d.MatNames.Count && i < d.Tris.Count; i++)
                {
                    string mn = d.MatNames[i] ?? "";
                    if (mn.Length == 0) continue;
                    int cnt = d.Tris[i].Count / 3;
                    if (asset.TriByMat.ContainsKey(mn)) asset.TriByMat[mn] += cnt;
                    else asset.TriByMat[mn] = cnt;
                }
            }
            catch { }

            foreach (var part in partOrder)
            {
                var subs = parts[part];

                // wheel checker and fixer 228
                if (part.StartsWith("WHEEL"))
                {
                    Vector3 mn = Vector3.zero, mx = Vector3.zero;
                    bool firstV = true;
                    foreach (int sub in subs)
                        foreach (int idx in d.Tris[sub])
                        {
                            if (idx < 0 || idx >= verts.Length) continue;
                            if (firstV) { mn = verts[idx]; mx = verts[idx]; firstV = false; }
                            else { mn = Vector3.Min(mn, verts[idx]); mx = Vector3.Max(mx, verts[idx]); }
                        }
                    float maxD = firstV ? 0f : (mx - mn).magnitude * 0.5f;

                    if (subs.Count > 12 || maxD > 1.2f)
                    {
                        PeriImporterPlugin.Logr?.LogWarning($"[part] {part} выглядит битым! (субмешей {subs.Count}, радиус {maxD:0.00}) - прикручено к кузовне");
                        normal.AddRange(subs);
                        continue;
                    }
                }
                AddChunk(subs, part);
            }

            // chankovanie
            for (int start = 0; start < normal.Count; start += MaxSub)
            {
                int count = Math.Min(MaxSub, normal.Count - start);
                AddChunk(normal.GetRange(start, count), null);
            }

            return asset;
        }

        static Vector3[] CalcNormals(Vector3[] verts, ModelData d, List<int> keep)
        {
            var acc = new Vector3[verts.Length];
            foreach (int sub in keep)
            {
                var tri = d.Tris[sub];
                for (int i = 0; i + 2 < tri.Count; i += 3)
                {
                    int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                    if (a < 0 || b < 0 || c < 0 || a >= verts.Length || b >= verts.Length || c >= verts.Length) continue;
                    Vector3 n = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
                    acc[a] += n;
                    acc[b] += n;
                    acc[c] += n;
                }
            }
            for (int i = 0; i < acc.Length; i++)
            {
                float len = acc[i].magnitude;
                acc[i] = len > 0.000001f ? acc[i] / len : Vector3.up;
            }
            return acc;
        }

        static Bounds CalcBounds(Vector3[] verts)
        {
            if (verts.Length == 0) return new Bounds(Vector3.zero, Vector3.one);
            Vector3 min = verts[0], max = verts[0];
            for (int i = 1; i < verts.Length; i++)
            {
                var v = verts[i];
                if (v.x < min.x) min.x = v.x;
                if (v.y < min.y) min.y = v.y;
                if (v.z < min.z) min.z = v.z;
                if (v.x > max.x) max.x = v.x;
                if (v.y > max.y) max.y = v.y;
                if (v.z > max.z) max.z = v.z;
            }
            var b = new Bounds();
            b.center = (min + max) * 0.5f;
            b.size = max - min;
            return b;
        }

        // !!!!!! TEX MATS !!!!!!!!!!!!!!!!!

        static readonly Dictionary<string, Texture2D> TexCache = new Dictionary<string, Texture2D>();

        public static Texture2D Texture(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            string key = data.Length + ":" + Hash(data).ToString("x");
            if (TexCache.TryGetValue(key, out var t) && t != null) return t;
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(tex, data))
                {
                    PeriImporterPlugin.Logr?.LogWarning("Не удалось декодировать текстуру");
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.filterMode = FilterMode.Bilinear;
                tex.Apply(true, false);
                TexCache[key] = tex;
                return tex;
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogWarning("Texture error: " + e.Message);
                return null;
            }
        }

        public static bool IsGlassName(string matName) => GlassAlpha(matName, 0.5f) > 0f;

        public static float GlassAlpha(string matName, float cutoff)
        {
            if (string.IsNullOrEmpty(matName)) return -1f;
            string n = matName.ToLowerInvariant();
            if (!n.Contains("steklo") && !n.Contains("glass") && !n.Contains("\u0441\u0442\u0435\u043a\u043b\u043e")) return -1f;

            int dot = n.IndexOf('.');
            if (dot > 0) n = n.Substring(0, dot);        // это чтобы после точки .001 в блендере нихуя не чекалось

            int end = n.Length - 1;
            while (end >= 0 && !char.IsDigit(n[end])) end--;
            int startDigit = end;
            while (startDigit >= 0 && char.IsDigit(n[startDigit])) startDigit--;
            if (end >= 0 && end - startDigit <= 3)
            {
                if (int.TryParse(n.Substring(startDigit + 1, end - startDigit), out int v) && v >= 1 && v <= 10)
                    return v / 10f;   // steklo1 = 0.1 до steklo10 = 1.0 там поотмо поменят бм
            }
            if (cutoff > 0.02f && cutoff < 0.98f) return Mathf.Clamp(1f - cutoff, 0.05f, 0.95f);
            return 0.35f;
        }

        /// бленды и альфа
        public static bool AlphaClipAll;

        public static Material MakeMaterial(byte[] texBytes, string matName, int alphaMode, float cutoff, Color color, bool glass)
        {
            var tex = Texture(texBytes);

            bool cutout = false;
            bool blend = false;
            float colorAlpha = color.a;

            if (glass)
            {
                // прозрачка
                bool texAlpha = tex != null && HasAlpha(tex);

                if (texAlpha)
                    colorAlpha = 1f;
                else
                    colorAlpha = Mathf.Abs(cutoff - 0.5f) > 0.02f
                        ? Mathf.Clamp(1f - cutoff, 0.05f, 0.95f)
                        : Mathf.Clamp(GlassAlpha(matName, 0.5f), 0.30f, 0.95f);

                if (colorAlpha < 0.30f) colorAlpha = 0.30f;   // я трахал
                blend = true;
            }
            else if (alphaMode == ModelData.AlphaBlend)
            {
                if (AlphaClipAll && tex != null && HasAlpha(tex))
                {
                    cutout = true;
                    colorAlpha = 1f;
                }
                else
                {
                    blend = true;                   // обычная прозрачка
                    if (tex != null && HasAlpha(tex)) colorAlpha = 1f;
                }
            }
            else if (alphaMode == ModelData.AlphaCutout
                     || (alphaMode == ModelData.AlphaAuto && tex != null && HasAlpha(tex)))
            {
                if (Mathf.Abs(cutoff - 0.5f) > 0.02f)
                {
                    blend = true;
                    colorAlpha = Mathf.Clamp(1f - cutoff, 0.02f, 0.98f);
                }
                else
                {
                    cutout = true;
                }
            }

            if (PeriImporterPlugin.DebugMaterials != null && PeriImporterPlugin.DebugMaterials.Value && logBudget-- > 0)
            {
                PeriImporterPlugin.Logr?.LogDebug($"[mat] {matName} mode={alphaMode} cut={cutoff:0.###} tex=" +
                    (tex != null ? tex.width + "x" + tex.height : "none") +
                    $" -> cutout={cutout} blend={blend} glass={glass} a={colorAlpha:0.##}");
            }

            bool txcut = !string.IsNullOrEmpty(matName) && matName.ToLowerInvariant().Contains("txcut");
            Material mat = null;
            if (txcut)
            {
                blend = true;
                cutout = false;
                if (Mathf.Abs(colorAlpha) < 0.01f || colorAlpha > 0.99f) colorAlpha = 1f;

                var tpl = FindTemplate("NPCEYETEST");
                if (tpl != null)
                {
                    try { mat = new Material(tpl); } catch { }
                }
                if (mat == null)
                {
                    tpl = FindTemplate("WEIRDOEYES");
                    if (tpl != null) { try { mat = new Material(tpl); } catch { } }
                }
                if (mat != null)
                {
                    // я гений нахуй или че
                    if (mat.HasProperty("_SurfaceType")) mat.SetFloat("_SurfaceType", 1f);
                    if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                    SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", true);
                    mat.renderQueue = 3000;
                    if (mat.HasProperty("_AlphaCutoffEnable")) mat.SetFloat("_AlphaCutoffEnable", 1f);
                    if (mat.HasProperty("_AlphaCutoff")) mat.SetFloat("_AlphaCutoff", 0.5f);
                    if (mat.HasProperty("_DoubleSidedEnable")) mat.SetFloat("_DoubleSidedEnable", 1f);
                    SetKeyword(mat, "_ALPHATEST_ON", true);
                    SetKeyword(mat, "_DOUBLESIDED_ON", true);
                    if (logBudget-- > 0)
                        PeriImporterPlugin.Logr?.LogDebug("[txcut] " + matName + " <- шаблон " + mat.name);
                }
            }

            if (mat == null) mat = CreateMaterial(blend, cutout, glass);
            if (mat == null) return null;
            mat.name = string.IsNullOrEmpty(matName) ? "PeriImporter_Mat" : matName + "_Mat";
			
            try
            {
                ApplyMode(mat, blend, cutout, cutoff > 0.01f ? cutoff : 0.5f);
            }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("альфа материала: " + e.Message); }

            if (tex != null)
            {
                if (mat.HasProperty("_BaseColorMap")) mat.SetTexture("_BaseColorMap", tex);
                if (mat.HasProperty("_UnlitColorMap")) mat.SetTexture("_UnlitColorMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                try { mat.mainTexture = tex; } catch { }
            }
            Color c = color;
            c.a = colorAlpha;
            if (blend && c.a > 0.99f && tex == null) c.a = 0.5f;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
            if (mat.HasProperty("_UnlitColor")) mat.SetColor("_UnlitColor", c);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", blend ? 0f : 0.35f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);

            if (cutout)
            {
                try
                {
                    if (mat.HasProperty("_AlphaCutoffEnable")) mat.SetFloat("_AlphaCutoffEnable", 1f);
                    if (mat.HasProperty("_AlphaCutoff")) mat.SetFloat("_AlphaCutoff", 0.5f);
                    if (mat.HasProperty("_SurfaceType")) mat.SetFloat("_SurfaceType", 0f);
                    if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 1f);
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.05f);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
                    if (mat.HasProperty("_ReceivesSSR")) mat.SetFloat("_ReceivesSSR", 0f);
                    if (mat.HasProperty("_ReceivesSSRTransparent")) mat.SetFloat("_ReceivesSSRTransparent", 0f);
                    if (mat.HasProperty("_AlphaToMask")) mat.SetFloat("_AlphaToMask", 1f);
                    SetKeyword(mat, "_ALPHATEST_ON", true);
                    SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", false);
                    SetKeyword(mat, "_ALPHATOMASK_ON", true);
                    SetKeyword(mat, "_DISABLE_SSR", true);
                    mat.renderQueue = 2450;
                }
                catch { }
            }

            if (blend)
            {
                try
                {
                    if (mat.HasProperty("_CoatMask")) mat.SetFloat("_CoatMask", 0f);
                    if (mat.HasProperty("_SpecularColor")) mat.SetColor("_SpecularColor", new Color(0.02f, 0.02f, 0.02f, 1f));
                    if (mat.HasProperty("_SpecularHightlightsEnabled")) mat.SetFloat("_SpecularHightlightsEnabled", 0f);

                    if (mat.HasProperty("_EnableBlendModePreserveSpecular")) mat.SetFloat("_EnableBlendModePreserveSpecular", 0f);
                    if (mat.HasProperty("_SpecularOcclusionMode")) mat.SetFloat("_SpecularOcclusionMode", 1f);
                    if (mat.HasProperty("_SpecularAAScreenSpaceVariance")) mat.SetFloat("_SpecularAAScreenSpaceVariance", 0f);
                    SetKeyword(mat, "_ENABLE_BLEND_MODE_PRESERVE_SPECULAR", false);
                    SetKeyword(mat, "_SPECULAR_OCCLUSION_FROM_AO", false);

                    if (mat.HasProperty("_ZTestTransparent")) mat.SetFloat("_ZTestTransparent", 4f);
                    if (mat.HasProperty("_ZTestGBuffer")) mat.SetFloat("_ZTestGBuffer", 4f);
                    if (mat.HasProperty("_TransparentZWrite")) mat.SetFloat("_TransparentZWrite", 0f);
                    SetKeyword(mat, "_MATERIAL_FEATURE_CLEAR_COAT", false);
                    SetKeyword(mat, "_SPECULARCOLORMAP", false);
                    SetKeyword(mat, "_NORMALMAP", false);
                    SetKeyword(mat, "_MASKMAP", false);
                    SetKeyword(mat, "_DISABLE_SSR", true);
                    SetKeyword(mat, "_DISABLE_SSR_TRANSPARENT", true);
                    SetKeyword(mat, "_DISABLE_DECALS", true);   // как у примера хз мб это вобщзе не влияет
                }
                catch { }
            }

            if (PeriImporterPlugin.DebugMaterials != null && PeriImporterPlugin.DebugMaterials.Value && logBudget-- > 0)
                PeriImporterPlugin.Logr?.LogDebug("[mat2] " + matName + " " + KeywordState(mat));

            return mat;
        }

        static void ApplyMode(Material m, bool blend, bool cutout, float cutoff)
        {
            // чистка флагов и доп текстурок
            foreach (var map in new[] { "_BaseColorMap", "_UnlitColorMap", "_MainTex", "_NormalMap", "_MaskMap",
                                        "_DetailMap", "_CoatMask", "_HeightMap", "_EmissiveColorMap",
                                        "_AnisotropyMap", "_TangentMap", "_BaseColorMap2" })
            {
                try { if (m.HasProperty(map)) m.SetTexture(map, null); } catch { }
            }
            try { m.mainTexture = null; } catch { }

            if (m.HasProperty("_EmissiveColor")) m.SetColor("_EmissiveColor", Color.black);
            if (m.HasProperty("_EmissiveIntensity")) m.SetFloat("_EmissiveIntensity", 0f);
            if (m.HasProperty("_DoubleSidedEnable")) m.SetFloat("_DoubleSidedEnable", 1f);
            try
            {
                if (m.HasProperty("_CullMode")) m.SetFloat("_CullMode", 0f);
                if (m.HasProperty("_CullModeForward")) m.SetFloat("_CullModeForward", 0f);
                if (m.HasProperty("_DoubleSidedNormalMode")) m.SetFloat("_DoubleSidedNormalMode", 1f);
                if (m.HasProperty("_DoubleSidedGI")) m.SetFloat("_DoubleSidedGI", 1f);
                SetKeyword(m, "_DOUBLESIDED_ON", true);
            }
            catch { }
            try { if (m.HasProperty("_EmissiveColorMap")) m.SetTexture("_EmissiveColorMap", null); } catch { }
            try { if (m.HasProperty("_EmissiveColorLDR")) m.SetColor("_EmissiveColorLDR", Color.black); } catch { }
            try { if (m.HasProperty("_EmissiveIntensity")) m.SetFloat("_EmissiveIntensity", 0f); } catch { }
            try { if (m.HasProperty("_AlbedoAffectEmissive")) m.SetFloat("_AlbedoAffectEmissive", 0f); } catch { }
            SetKeyword(m, "_EMISSIVE_COLOR_MAP", false);
            SetKeyword(m, "_EMISSIVE_MAP", false);
            SetKeyword(m, "_EMISSIVE_COLOR", false);
            SetKeyword(m, "_EMISSIVE", false);

            if (m.HasProperty("_SurfaceType")) m.SetFloat("_SurfaceType", blend ? 1f : 0f);
            if (m.HasProperty("_BlendMode")) m.SetFloat("_BlendMode", 0f);
            if (m.HasProperty("_AlphaCutoffEnable")) m.SetFloat("_AlphaCutoffEnable", cutout ? 1f : 0f);
            if (m.HasProperty("_AlphaCutoff")) m.SetFloat("_AlphaCutoff", cutoff);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", blend ? 0f : 1f);

            SetKeyword(m, "_SURFACE_TYPE_TRANSPARENT", blend);
            SetKeyword(m, "_BLENDMODE_ALPHA", blend);
            SetKeyword(m, "_ENABLE_FOG_ON_TRANSPARENT", blend);
            SetKeyword(m, "_ALPHATEST_ON", cutout);

            try
            {
                if (blend) m.renderQueue = 3000;
                else if (cutout) m.renderQueue = 2450;
                else m.renderQueue = -1;
                if (m.HasProperty("_TransparentSortPriority")) m.SetFloat("_TransparentSortPriority", 0f);
                if (m.HasProperty("_TransparentWritingToRefraction")) m.SetFloat("_TransparentWritingToRefraction", 0f);
                if (m.HasProperty("_TransparentCullMode")) m.SetFloat("_TransparentCullMode", 2f);
                if (m.HasProperty("_AlphaCutoffPrepassEnabled")) m.SetFloat("_AlphaCutoffPrepassEnabled", 0f);
            }
            catch { }

            try
            {
                var kws = new List<string>();
                if (blend)
                {
                    kws.Add("_SURFACE_TYPE_TRANSPARENT");
                    kws.Add("_BLENDMODE_ALPHA");
                    kws.Add("_ENABLE_FOG_ON_TRANSPARENT");
                }
                if (cutout) kws.Add("_ALPHATEST_ON");
                kws.Add("_DOUBLESIDED_ON");
                m.shaderKeywords = kws.ToArray();
            }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("shaderKeywords: " + e.Message); }

            try { m.renderQueue = blend ? 3000 : (cutout ? 2450 : -1); } catch { }
        }

        static string KeywordState(Material m)
        {
            try
            {
                return "sh=" + (m.shader != null ? m.shader.name : "?") +
                       " surf=" + (m.HasProperty("_SurfaceType") ? m.GetFloat("_SurfaceType").ToString("0") : "-") +
                       " kwT=" + (m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ? 1 : 0) +
                       " kwA=" + (m.IsKeywordEnabled("_ALPHATEST_ON") ? 1 : 0) +
                       " q=" + m.renderQueue +
                       " zw=" + (m.HasProperty("_ZWrite") ? m.GetFloat("_ZWrite").ToString("0") : "-");
            }
            catch (Exception e) { return "kw? " + e.Message; }
        }

        static void SetKeyword(Material m, string kw, bool on)
        {
            try
            {
                if (on) m.EnableKeyword(kw);
                else m.DisableKeyword(kw);
            }
            catch (Exception e)
            {
                if (logBudget-- > 0) PeriImporterPlugin.Logr?.LogWarning("EnableKeyword(" + kw + "): " + e.Message);
            }
        }

        // wаблоны

        class Templates
        {
            public Material Lit;
            public Material Cutout;
            public Material Transparent;
            public bool Scanned;
        }

        static Templates templates;

        static Material FindTemplate(string namePart)
        {
            try
            {
                if (string.IsNullOrEmpty(namePart)) return null;
                string key = namePart.ToLowerInvariant();
                var all = Resources.FindObjectsOfTypeAll<Material>();
                foreach (var m in all)
                {
                    if (m == null || m.name == null) continue;
                    if (m.name.ToLowerInvariant().Contains(key)) return m;
                }
            }
            catch { }
            return null;
        }

        static Material CreateMaterial(bool blend, bool cutout, bool glass)
        {
            try
            {
                if (templates == null) templates = new Templates();
                if (!templates.Scanned)
                {
                    templates.Scanned = true;
                    var all = Resources.FindObjectsOfTypeAll<Material>();
                    if (all != null)
                        foreach (var m in all)
                        {
                            try
                            {
                                if (m == null || m.shader == null) continue;
                                if (!m.shader.name.Contains("HDRP/Lit")) continue;
                                if (m.name != null && m.name.StartsWith("PeriImporter")) continue;
                                bool tr = m.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT");
                                bool cut = m.IsKeywordEnabled("_ALPHATEST_ON")
                                           || (m.HasProperty("_AlphaCutoffEnable") && m.GetFloat("_AlphaCutoffEnable") > 0.5f);
                                bool emissive = m.IsKeywordEnabled("_EMISSIVE_COLOR_MAP") || m.IsKeywordEnabled("_EMISSIVE_COLOR")
                                                || (m.HasProperty("_EmissiveColor") && m.GetColor("_EmissiveColor").maxColorComponent > 0.02f);
                                if (emissive) continue;
                                if (tr && templates.Transparent == null) templates.Transparent = m;
                                else if (cut && templates.Cutout == null) templates.Cutout = m;
                                else if (!tr && !cut && templates.Lit == null && m.HasProperty("_BaseColorMap")) templates.Lit = m;
                            }
                            catch { }
                        }
                    PeriImporterPlugin.Logr?.LogDebug("Шаблоны материалов: lit=" + (templates.Lit != null) +
                        " cutout=" + (templates.Cutout != null) + " transparent=" + (templates.Transparent != null));
                }

                Material tpl = null;
                if (glass && blend) tpl = templates.Transparent;
                else if (cutout) tpl = templates.Cutout;
                if (tpl == null) tpl = templates.Lit;
                if (tpl != null) return new Material(tpl);
            }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("шаблон материала: " + e.Message); }

            Shader sh = Shader.Find("HDRP/Lit");
            if (sh == null) sh = Shader.Find("HDRP/Unlit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Unlit/Texture");
            if (sh == null)
            {
                PeriImporterPlugin.Logr?.LogError("Шейдера умерли!");
                return null;
            }
            return new Material(sh);
        }

        static readonly Dictionary<Texture2D, bool> AlphaCache = new Dictionary<Texture2D, bool>();

        static ulong Hash(byte[] d)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < d.Length; i++)
            {
                h ^= d[i];
                h *= 1099511628211UL;
            }
            return h;
        }

        static bool HasAlpha(Texture2D tex)
        {
            if (AlphaCache.TryGetValue(tex, out bool cached)) return cached;
            bool has = false;
            try
            {
                int w = tex.width, h = tex.height;
                int sx = Mathf.Max(1, w / 16), sy = Mathf.Max(1, h / 16);
                for (int y = 0; y < h && !has; y += sy)
                    for (int x = 0; x < w; x += sx)
                        if (tex.GetPixel(x, y).a < 0.99f) { has = true; break; }
            }
            catch { has = true; }
            AlphaCache[tex] = has;
            return has;
        }

        static readonly Dictionary<Texture2D, float> SoftCache = new Dictionary<Texture2D, float>();

        static float SoftAlphaFraction(Texture2D tex)
        {
            if (SoftCache.TryGetValue(tex, out float cached)) return cached;
            float soft = 0f;
            try
            {
                int w = tex.width, h = tex.height;
                int sx = Mathf.Max(1, w / 24), sy = Mathf.Max(1, h / 24);
                int total = 0, cnt = 0;
                for (int y = 0; y < h; y += sy)
                    for (int x = 0; x < w; x += sx)
                    {
                        total++;
                        float a = tex.GetPixel(x, y).a;
                        if (a > 0.05f && a < 0.95f) cnt++;
                    }
                if (total > 0) soft = (float)cnt / total;
            }
            catch { soft = 0f; }
            SoftCache[tex] = soft;
            return soft;
        }

        static void SetupCutout(Material m, float cutoff)
        {
            if (m.HasProperty("_AlphaCutoffEnable")) m.SetFloat("_AlphaCutoffEnable", 1f);
            if (m.HasProperty("_AlphaCutoff")) m.SetFloat("_AlphaCutoff", cutoff);
            if (m.HasProperty("_SurfaceType")) m.SetFloat("_SurfaceType", 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 1f);
            try { m.EnableKeyword("_ALPHATEST_ON"); } catch { }
            try { m.renderQueue = 2450; } catch { }
        }

        static void SetupTransparent(Material m)
        {
            if (m.HasProperty("_SurfaceType")) m.SetFloat("_SurfaceType", 1f);
            if (m.HasProperty("_BlendMode")) m.SetFloat("_BlendMode", 0f);
            if (m.HasProperty("_AlphaCutoffEnable")) m.SetFloat("_AlphaCutoffEnable", 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_TransparentSortPriority")) m.SetFloat("_TransparentSortPriority", 0f);
            if (m.HasProperty("_EnableFogOnTransparent")) m.SetFloat("_EnableFogOnTransparent", 1f);
            try { m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); } catch { }
            try { m.EnableKeyword("_BLENDMODE_ALPHA"); } catch { }
            try { m.EnableKeyword("_ENABLE_FOG_ON_TRANSPARENT"); } catch { }
            try { m.renderQueue = 3000; } catch { }
        }
    }
}
