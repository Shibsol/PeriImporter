using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PeriImporter
{
    public class ImporterUI : MonoBehaviour
    {
        public ImporterUI(IntPtr ptr) : base(ptr) { }

        class Entry
        {
            public string Dir;
            public string FolderName;
            public string ModelFile;
            public string ModelPath;
            public string Title;
            public string Short;
            public string Desc;
            public string Author;
            public float Scale = 1f;
            public string Note;
            public string Type = "prop";
            public float Hp;
            public float Energy;
            public float Alcohol;
            public int Uses = 1;
            public string Kolor;
            public int Capacity;
            public int Dmg;
            public float Rof;
            public float Reload;
            public bool Auto;
            public string Ref;
            public string Caliber;
            public int Price;
            public float Mass;
        }

        List<Entry> entries = new List<Entry>();
        int cat;

        int CategoryOf(Entry e)
        {
            string tp = (e != null && e.Type != null) ? e.Type.ToLowerInvariant() : "prop";
            if (tp == "map") return 3;
            if (tp == "vehicle") return 2;
            if (tp == "food" || tp == "energy" || tp == "drink" || tp == "alcohol" || tp == "hybrid" || tp == "entity" || tp == "weapon")
                return 1;
            return 0;
        }
        List<GameObject> spawned = new List<GameObject>();

        float scrollY;
        int lastSpawnFrame = -10;
        Rect win = new Rect(60f, 60f, 760f, 660f);
        bool open;
        bool rescanWanted = true;
        string status = "";
        KeyCode key = KeyCode.Keypad0;
        bool keyReady;
        CursorLockMode prevLock = CursorLockMode.None;
        bool prevVisible = true;

        GUIStyle stTitle, stHead, stSub, stBtn, stSmall, stBg, stBar, stRow, stTiny;
        bool stylesReady;
        bool autoOpened;
        bool langReady;
        int testFrames = -1;
        List<ItemInfo> pendingInit = new List<ItemInfo>();
        int pendingInitFrame = -1;

        string lastScene;

        void Update()
        {
            try
            {
                var sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (!string.IsNullOrEmpty(sc.name))
                {
                    if (lastScene != null && sc.name != lastScene)
                    {
                        Importer.ClearCache();
                        spawned.Clear();
                        status = L("Лвл сменился: кэш очищен", "Level changed: cache cleared");
                        PeriImporterPlugin.Logr?.LogInfo("Смена карты: кэш почищен");
                    }
                    lastScene = sc.name;
                }
            }
            catch { }

            try
            {
                if (!keyReady)
                {
                    keyReady = true;
                    if (PeriImporterPlugin.ToggleKey != null &&
                        !Enum.TryParse<KeyCode>(PeriImporterPlugin.ToggleKey.Value, true, out key))
                        key = KeyCode.Keypad0;
                }

                if (Input.GetKeyDown(key)) Toggle();

                if (!langReady)
                {
                    langReady = true;
                    try { lang = PeriImporterPlugin.LangEntry?.Value == "en" ? 1 : 0; } catch { }
                }

                if (pendingInit.Count > 0 && Time.frameCount > pendingInitFrame)
                {
                    foreach (var ii in pendingInit) InitItem(ii);
                    pendingInit.Clear();
                }

                if (!autoOpened)
                {
                    autoOpened = true;
                    if (Environment.GetEnvironmentVariable("PERIIMPORTER_OPEN") == "1") Toggle();
                }

                if (open)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                    if (rescanWanted) { rescanWanted = false; Rescan(); }
                }

                if (testFrames < 0)
                {
                    testFrames = Environment.GetEnvironmentVariable("PERIIMPORTER_TEST") == "1" ? 0 : int.MaxValue;
                    PeriImporterPlugin.Logr?.LogDebug("[TEST] first update, testFrames=" + testFrames);
                }
                if (testFrames != int.MaxValue && ++testFrames == 120)
                {
                    Rescan();
                    PeriImporterPlugin.Logr?.LogDebug($"[TEST] Camera.main = {(Camera.main == null ? "null" : "ok")}, mdl: {entries.Count}");
                    foreach (var entry in entries)
                    {
                        status = "";
                        Spawn(entry);
                        PeriImporterPlugin.Logr?.LogDebug($"[TEST] {entry.FolderName} / {entry.ModelFile} -> {status}");
                    }
                    PeriImporterPlugin.Logr?.LogDebug("[TEST] ready");
                    foreach (var g in spawned)
                    {
                        try { var r = g.GetComponent<Rigidbody>(); if (r != null) r.useGravity = false; } catch { }
                    }
                }
                if (testFrames != int.MaxValue && testFrames > 120 && testFrames % 120 == 0 && spawned.Count > 0)
                {
                    int alive = 0;
                    foreach (var g in spawned) { try { if (g != null && g.activeInHierarchy) alive++; } catch { } }
                    PeriImporterPlugin.Logr?.LogDebug($"[TEST] alive: {alive}/{spawned.Count}");
                }
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogError("ImporterUI.Update: " + e.Message);
            }
        }

        void Toggle()
        {
            open = !open;
            if (open)
            {
                prevLock = Cursor.lockState;
                prevVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                rescanWanted = true;
                TryFreeMouse(true);
            }
            else
            {
                Cursor.lockState = prevLock;
                Cursor.visible = prevVisible;
                TryFreeMouse(false);
            }
        }

        CameraPivot pivot;
        bool pivotWasFree;

        void TryFreeMouse(bool free)
        {
            try
            {
                if (pivot == null) pivot = Object.FindObjectOfType<CameraPivot>();
                if (pivot == null) return;
                if (free)
                {
                    pivotWasFree = pivot.freeMouse;
                    pivot.freeMouse = true;
                }
                else
                {
                    pivot.freeMouse = pivotWasFree;
                }
            }
            catch { }
        }

        void LateUpdate()
        {
            if (!open) return;
            try
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (Input.GetMouseButtonUp(0))
                {
                    var mp = Input.mousePosition;
                    clickPos = new Vector2(mp.x, Screen.height - mp.y);
                    clickFrame = Time.frameCount;
                }
            }
            catch { }
        }

        static int lang;

        static string L(string ru, string en) => lang == 1 ? en : ru;

        void InitItem(ItemInfo info)
        {
            if (info == null) return;
            string ok = "ItemInfo готов:";
            try { info.FindScripts(); ok += " FindScripts"; }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("FindScripts: " + e.Message); }
            try { info.grabMaterials(); ok += " grabMaterials"; }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("grabMaterials: " + e.Message); }
            try { info.GenerateAnew(); ok += " GenerateAnew"; }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("GenerateAnew: " + e.Message); }
            PeriImporterPlugin.Logr?.LogDebug(ok);
        }

        ItemInfo template;

        void CopyTemplateFields(ItemInfo info)
        {
            try
            {
                if (template == null || template == info)
                {
                    template = null;
                    var all = Object.FindObjectsOfType<ItemInfo>();
                    if (all != null)
                        foreach (var t in all)
                        {
                            if (t == null || t == info) continue;
                            template = t;
                            if (t.originalMaterials != null) break;
                        }
                }
                if (template == null)
                {
                    PeriImporterPlugin.Logr?.LogWarning("ItemInfo: в сцене нет шаблона предмета (списки материалов не скопированы)");
                    return;
                }
                try { if (template.originalMaterials != null) info.originalMaterials = template.originalMaterials; } catch { }
                try { if (template.inHandMaterials != null) info.inHandMaterials = template.inHandMaterials; } catch { }
                try { if (template.inHandParticles != null) info.inHandParticles = template.inHandParticles; } catch { }
                try { if (template.deleteNames != null) info.deleteNames = template.deleteNames; } catch { }
                PeriImporterPlugin.Logr?.LogDebug("ItemInfo: поля скопированы с '" + template.ItemName + "'");
            }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("template: " + e.Message); }
        }

        void Rescan()
        {
            entries.Clear();
            try
            {
                string root = PeriImporterPlugin.ModelsRoot;
                if (!Directory.Exists(root)) Directory.CreateDirectory(root);

                foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                {
                    var e = EntryFromFolder(dir);
                    if (e == null) continue;
                    try
                    {
                        string rel = dir.Substring(root.Length).TrimStart('\\', '/');
                        if (!string.IsNullOrEmpty(rel)) e.FolderName = rel.Replace('\\', '/');
                    }
                    catch { }
                    entries.Add(e);
                }
                foreach (var f in Directory.GetFiles(root))
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".fbx" && ext != ".gltf" && ext != ".glb") continue;
                    entries.Add(new Entry
                    {
                        Dir = root,
                        FolderName = Path.GetFileName(root),
                        ModelFile = Path.GetFileName(f),
                        ModelPath = f,
                        Title = Path.GetFileNameWithoutExtension(f),
                        Author = ReadAuthorOfFile(f),
                        Scale = ReadScale(root, 1f)
                    });
                }
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogError("Скан моделей: " + e);
                status = L("Ошибка скана: ", "Scan error: ") + e.Message;
            }
            entries = entries.OrderBy(x => x.FolderName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        Entry EntryFromFolder(string dir)
        {
            try
            {
                var files = Directory.GetFiles(dir)
                    .Where(f => { var e = Path.GetExtension(f).ToLowerInvariant(); return e == ".fbx" || e == ".gltf" || e == ".glb"; })
                    .OrderBy(f => ExtRank(Path.GetExtension(f)))
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (files.Count == 0) return null;

                string author = ReadAuthorOfFolder(dir);
                var entry = new Entry
                {
                    Dir = dir,
                    FolderName = Path.GetFileName(dir),
                    ModelFile = Path.GetFileName(files[0]),
                    ModelPath = files[0],
                    Title = Path.GetFileNameWithoutExtension(files[0]),
                    Author = author,
                    Scale = ReadScale(dir, 1f),
                    Note = files.Count > 1 ? L("моделей в папке: ", "models in folder: ") + files.Count : null
                };
                ReadInfo(dir, entry);
                return entry;
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogWarning("Папка " + dir + ": " + e.Message);
                return null;
            }
        }

        static void ReadInfo(string dir, Entry e)
        {
            try
            {
                string p = Path.Combine(dir, "info.txt");
                if (!File.Exists(p)) return;

                string curKey = null;
                var sb = new System.Text.StringBuilder();

                void Flush()
                {
                    if (curKey == null) return;
                    string v = sb.ToString().Trim().Replace("\\n", "\n");
                    if (v.Length > 0)
                    {
                        switch (curKey)
                        {
                            case "name": e.Title = v; break;
                            case "short": e.Short = v; break;
                            case "desc":
                            case "description": e.Desc = v; break;
                            case "author": e.Author = v; break;
                            case "type": e.Type = v.ToLowerInvariant(); break;
                            case "hp": float.TryParse(v.Replace(',', '.'), out e.Hp); break;
                            case "energy": float.TryParse(v.Replace(',', '.'), out e.Energy); break;
                            case "alcohol": float.TryParse(v.Replace(',', '.'), out e.Alcohol); break;
                            case "uses": int.TryParse(v, out e.Uses); break;
                            case "kolor": case "color": case "paint": e.Kolor = v; break;
                            case "capacity": case "ammo": int.TryParse(v, out e.Capacity); break;
                            case "dmg": case "damage": int.TryParse(v, out e.Dmg); break;
                            case "rof": case "rateoffire": float.TryParse(v.Replace(',', '.'), out e.Rof); break;
                            case "reload": float.TryParse(v.Replace(',', '.'), out e.Reload); break;
                            case "auto": e.Auto = v.Trim() == "1" || v.Trim().ToLowerInvariant() == "true" || v.Trim().ToLowerInvariant() == "yes"; break;
                            case "caliber": case "patron": e.Caliber = v.Trim(); break;
                            case "ref": case "template": case "etалон": e.Ref = v; break;
                            case "price": int.TryParse(v, out e.Price); break;
                            case "mass": case "weight": float.TryParse(v.Replace(',', '.'), out e.Mass); break;
                        }
                    }
                    curKey = null;
                    sb.Clear();
                }

                foreach (var raw in File.ReadAllLines(p))
                {
                    string line = raw;
                    int eq = line.IndexOf('=');
                    string key = eq > 0 ? line.Substring(0, eq).Trim().ToLowerInvariant() : null;
                    if (key == "name" || key == "short" || key == "desc" || key == "description" || key == "author"
                        || key == "type" || key == "hp" || key == "energy" || key == "alcohol" || key == "uses"
                        || key == "price" || key == "mass" || key == "weight"
                        || key == "capacity" || key == "ammo" || key == "dmg" || key == "damage"
                        || key == "rof" || key == "rateoffire" || key == "reload" || key == "auto"
                        || key == "ref" || key == "template" || key == "caliber" || key == "patron" || key == "kolor" || key == "color" || key == "paint")
                    {
                        Flush();
                        curKey = key;
                        sb.Append(line.Substring(eq + 1).Trim());
                    }
                    else if (curKey != null && line.Trim().Length > 0)
                    {
                        sb.Append('\n').Append(line.Trim());
                    }
                }
                Flush();
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("info.txt: " + ex.Message); }
        }

        static int ExtRank(string ext)
        {
            switch (ext.ToLowerInvariant())
            {
                case ".glb": return 0;
                case ".gltf": return 1;
                case ".fbx": return 2;
                default: return 9;
            }
        }

        static string ReadAuthorOfFolder(string dir)
        {
            foreach (var name in new[] { "author.txt", "Author.txt", "AUTHOR.txt" })
            {
                string p = Path.Combine(dir, name);
                try { if (File.Exists(p)) return File.ReadAllText(p).Trim(); } catch { }
            }
            return "";
        }

        static string ReadAuthorOfFile(string file)
        {
            string dir = Path.GetDirectoryName(file);
            try
            {
                foreach (var name in new[] { "author.txt", "Author.txt" })
                {
                    string p = Path.Combine(dir, name);
                    if (File.Exists(p)) return File.ReadAllText(p).Trim();
                }
            }
            catch { }
            return "";
        }

        static float ReadScale(string dir, float dflt)
        {
            try
            {
                string p = Path.Combine(dir, "scale.txt");
                if (File.Exists(p) && float.TryParse(File.ReadAllText(p).Trim().Replace(',', '.'),
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s)
                    && s > 0.0001f && s < 1000f)
                    return s;
            }
            catch { }
            return dflt;
        }

        void Spawn(Entry e)
        {
            try
            {
                Importer.AlphaClipAll = string.Equals(e.Type ?? "", "map", StringComparison.OrdinalIgnoreCase);
                var asset = Importer.Get(e.ModelPath);
                if (asset == null || !asset.IsValid)
                {
                    status = L("Не загрузилось: ", "Failed: ") + (asset?.Error ?? "?");
                    return;
                }

                Camera cam = Camera.main;
                Vector3 pos;
                Quaternion rot = Quaternion.identity;
                if (cam != null)
                {
                    var ct = cam.transform;
                    float dist = 2f;
                    if (float.TryParse(Environment.GetEnvironmentVariable("PERIIMPORTER_DIST"), out float dd) && dd > 0f) dist = dd;
                    if (string.Equals(e.Type ?? "", "map", StringComparison.OrdinalIgnoreCase)) dist = Mathf.Max(dist, 12f);
                    pos = ct.position + ct.forward * dist;
                    Vector3 toCam = ct.position - pos;
                    toCam.y = 0f;
                    if (toCam.sqrMagnitude > 0.001f) rot = Quaternion.LookRotation(toCam.normalized, Vector3.up);
                }
                else
                {
                    pos = new Vector3(0f, 2f, 0f);
                    PeriImporterPlugin.Logr?.LogWarning("Camera.main не найдена — спавн в (0,2,0)");
                }

                float scale = e.Scale * (PeriImporterPlugin.DefaultScale?.Value ?? 1f);
                var go = MakeObject(e, asset, pos, rot, scale);
                if (go != null)
                {
                    spawned.Add(go);
                    status = L("Заспавнено: ", "Spawned: ") + $"{e.Title} ({asset.VertexCount}, {asset.MaterialCount})";
                    PeriImporterPlugin.Logr?.LogInfo(status);
                }
            }
            catch (Exception ex)
            {
                status = L("Ошибка спавна: ", "Spawn error: ") + ex.Message;
                PeriImporterPlugin.Logr?.LogError("Спавн: " + ex);
            }
        }

        GameObject MakeObject(Entry e, ModelAsset asset, Vector3 pos, Quaternion rot, float scale)
        {
            string name = e.Title;
            string[] colorKeys;
            {
                var list = new System.Collections.Generic.List<string>();
                bool hasKolor = false, hasTwo = false;
                try
                {
                    foreach (var kv in asset.TriByMat)
                    {
                        string n = (kv.Key ?? "").ToUpperInvariant();
                        if (n.Contains("KOLOR_TWO")) hasTwo = true;
                        else if (n.Contains("KOLOR")) hasKolor = true;
                    }
                }
                catch { }
                if (hasKolor || hasTwo) list.Add("KOLOR");
                colorKeys = list.ToArray();
                if (colorKeys.Length == 0)
                    PeriImporterPlugin.Logr?.LogDebug("Цвет: в модели нет KOLOR/KOLOR_TWO - не красим");
            }
            Color paintColor = Color.HSVToRGB(UnityEngine.Random.value, UnityEngine.Random.Range(0.45f, 1f), UnityEngine.Random.Range(0.55f, 1f));
            Color paintColor2 = Color.HSVToRGB(UnityEngine.Random.value, UnityEngine.Random.Range(0.35f, 0.9f), UnityEngine.Random.Range(0.35f, 0.9f));
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(pos, rot);
            // зеркалkа
            bool mirrorX = PeriImporterPlugin.MirrorX == null || PeriImporterPlugin.MirrorX.Value;
            go.transform.localScale = mirrorX ? new Vector3(-scale, scale, scale) : Vector3.one * scale;

            var renderers = new List<MeshRenderer>();
            var wheels = new List<Transform>();
            Transform seat = null;
            var extraParts = new List<string>();
            var extraTrans = new List<Transform>();
            var extraRend = new List<MeshRenderer>();

            foreach (var chunk in asset.Chunks)
            {
                try
                {
                    var child = new GameObject(string.IsNullOrEmpty(chunk.Part) ? "" : chunk.Part);
                    child.transform.SetParent(go.transform, false);
                    child.transform.localPosition = chunk.Part != null ? chunk.PartCenter : Vector3.zero;
                    var mf = child.AddComponent<MeshFilter>();
                    mf.sharedMesh = chunk.Mesh;
                    var mr = child.AddComponent<MeshRenderer>();

                    // рандомайзер цвета каров
                    Material[] mats = chunk.Materials;
                    Material[] clone = null;
                    for (int mi = 0; mi < mats.Length; mi++)
                    {
                        var mm = mats[mi];
                        if (mm == null) continue;
                        string mn = (mm.name ?? "").ToUpperInvariant();

                        bool second = mn.IndexOf("KOLOR_TWO", StringComparison.Ordinal) >= 0;
                        bool first = !second && InList(colorKeys, mn);
                        if (!first && !second) continue;

                        if (clone == null) { clone = (Material[])mats.Clone(); }
                        var cm = new Material(mm);
                        Color col = second ? paintColor2 : paintColor;
                        if (cm.HasProperty("_BaseColor")) cm.SetColor("_BaseColor", col);
                        if (cm.HasProperty("_UnlitColor")) cm.SetColor("_UnlitColor", col);
                        if (cm.HasProperty("_Color")) cm.SetColor("_Color", col);
                        cm.name = second ? "PAINT_2" : "PAINT_1";
                        clone[mi] = cm;
                        PeriImporterPlugin.Logr?.LogDebug($"KOLOR: {mn} -> {cm.name} {col}");
                    }
                    mr.sharedMaterials = clone ?? mats;
                    renderers.Add(mr);

                    if (!string.IsNullOrEmpty(chunk.Part))
                    {
                        if (chunk.Part.StartsWith("WHEEL") || chunk.Part.StartsWith("RRL") || chunk.Part.StartsWith("RRR")) wheels.Add(child.transform);
                        else if (chunk.Part.StartsWith("SEAT")) { seat = child.transform; mr.enabled = false; }
                        else if (chunk.Part.StartsWith("EXTRA")) { extraParts.Add(chunk.Part); extraTrans.Add(child.transform); extraRend.Add(mr); }
                    }
                }
                catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("чанк: " + ex.Message); }
            }

            try { ApplyExtras(extraParts, extraTrans, extraRend); }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("extras: " + ex.Message); }

            bool isMap = string.Equals(e.Type ?? "", "map", StringComparison.OrdinalIgnoreCase);

            if (isMap)
            {
                try
                {
                    try
                    {
                        var oldFrob = go.GetComponent<frob>(); if (oldFrob != null) UnityEngine.Object.Destroy(oldFrob);
                        var oldInfo = go.GetComponent<ItemInfo>(); if (oldInfo != null) UnityEngine.Object.Destroy(oldInfo);
                        var oldInt = go.GetComponent<Interaction>(); if (oldInt != null) UnityEngine.Object.Destroy(oldInt);
                    }
                    catch { }

                    var mrb = go.AddComponent<Rigidbody>();
                    mrb.isKinematic = true;
                    mrb.useGravity = false;

                    var dyn = new List<Transform>();
                    foreach (Transform ch in go.transform)
                    {
                        if (ch == null) continue;
                        var mf = ch.GetComponent<MeshFilter>();
                        bool isDyn = ch.name != null && ch.name.ToUpperInvariant().StartsWith("DYN_OBJ");
                        bool noCol = ch.name != null && ch.name.ToUpperInvariant().StartsWith("NOCOL");

                        if (isDyn) { dyn.Add(ch); continue; }
                        if (noCol) { PeriImporterPlugin.Logr?.LogDebug("Карта: NOCOL " + ch.name); continue; }

                        if (mf != null && mf.sharedMesh != null)
                        {
                            var mc = ch.gameObject.AddComponent<MeshCollider>();
                            mc.sharedMesh = mf.sharedMesh;
                            mc.convex = false;
                        }
                    }

                    Transform dynRoot = null;
                    if (dyn.Count > 0)
                    {
                        var dro = new GameObject("map_dyn");
                        dro.transform.SetParent(go.transform, true);
                        dynRoot = dro.transform;
                    }

                    foreach (var ch in dyn)
                    {
                        ch.SetParent(dynRoot, true);
                        var rb2 = ch.gameObject.AddComponent<Rigidbody>();
                        var b2 = ch.GetComponent<MeshFilter>()?.sharedMesh?.bounds.size ?? Vector3.one;
                        rb2.mass = Mathf.Clamp(b2.x * b2.y * b2.z * 4f, 0.5f, 200f);
                        rb2.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

                        var mf2 = ch.GetComponent<MeshFilter>();
                        if (mf2 != null && mf2.sharedMesh != null)
                        {
                            var mc2 = ch.gameObject.AddComponent<MeshCollider>();
                            mc2.sharedMesh = mf2.sharedMesh;
                            mc2.convex = true;
                        }
                        PeriImporterPlugin.Logr?.LogDebug("Карта: динамический объект " + ch.name);
                    }

                    int colCount = go.GetComponentsInChildren<Collider>().Length;
                    PeriImporterPlugin.Logr?.LogDebug("Карта: коллайдеров " + colCount);
                    if (colCount == 0)
                        PeriImporterPlugin.Logr?.LogError("Карта: ни одного коллайдера - проверь меши чанков");

                    PeriImporterPlugin.Logr?.LogDebug($"Карта: мешей {go.transform.childCount}, динамики {dyn.Count}");

                    // дамп матов
                    try
                    {
                        var seen = new HashSet<string>();
                        foreach (var mr2 in go.GetComponentsInChildren<MeshRenderer>())
                        {
                            if (mr2 == null) continue;
                            foreach (var mm in mr2.sharedMaterials)
                            {
                                if (mm == null || mm.name == null || seen.Contains(mm.name)) continue;
                                seen.Add(mm.name);
                                bool tex = mm.HasProperty("_BaseColorMap") && mm.GetTexture("_BaseColorMap") != null;
                                string surf = mm.HasProperty("_SurfaceType") ? mm.GetFloat("_SurfaceType").ToString("0") : "?";
                                string zw = mm.HasProperty("_ZWrite") ? mm.GetFloat("_ZWrite").ToString("0") : "?";
                                string cut = mm.HasProperty("_AlphaCutoffEnable") ? mm.GetFloat("_AlphaCutoffEnable").ToString("0") : "?";
                                Color bc = mm.HasProperty("_BaseColor") ? mm.GetColor("_BaseColor") : Color.white;
                                PeriImporterPlugin.Logr?.LogDebug($"[mapmat] {mm.name} surf={surf} zw={zw} clip={cut} tex={(tex ? "yes" : "no")} color={bc} blendkw={mm.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")}");
                            }
                        }
                    }
                    catch { }
                }
                catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("map: " + ex.Message); }
                return go;
            }

            bool isVehicle = wheels.Count >= 2;   // колёса нужны аддону PeriDrive

            // физика
            Rigidbody rb = null;
            try
            {
                rb = go.AddComponent<Rigidbody>();
                var bb = asset.Bounds;
                float vol = Mathf.Max(0.001f, bb.size.x * bb.size.y * bb.size.z);
                float ms = PeriImporterPlugin.MassScale != null ? Mathf.Max(0.05f, PeriImporterPlugin.MassScale.Value) : 1f;
                float volumeMass = Mathf.Clamp(vol * 4f * ms, 0.3f, 60f);
                rb.mass = e.Mass > 0.01f ? Mathf.Clamp(e.Mass, 0.05f, 5000f) : volumeMass;
                rb.useGravity = Environment.GetEnvironmentVariable("PERIIMPORTER_NOGRAVITY") != "1";
                rb.isKinematic = false;
                rb.drag = 0.05f;
                rb.angularDrag = 0.6f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("Rigidbody: " + ex.Message); }

            // коллайдеры
            try
            {
                bool convex = asset.Chunks.Count == 1 && asset.TriangleCount > 0 && asset.TriangleCount <= 200;
                if (convex)
                {
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = asset.Chunks[0].Mesh;
                    mc.convex = true;
                }
                else if (asset.TriangleCount > 200)
                {
                    PeriImporterPlugin.Logr?.LogDebug("MeshCollider пропущен (слишком много треугольников: " + asset.TriangleCount + ")");
                }
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("MeshCollider: " + ex.Message); }

            BoxCollider box = null;
            try
            {
                var b = asset.Bounds;
                Vector3 size = b.size;
                size.x = Mathf.Clamp(size.x, 0.05f, 100f);
                size.y = Mathf.Clamp(size.y, 0.05f, 100f);
                size.z = Mathf.Clamp(size.z, 0.05f, 100f);
                box = go.AddComponent<BoxCollider>();
                box.center = b.center;
                box.size = size;
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("BoxCollider: " + ex.Message); }

            // frob
            frob f = null;
            try
            {
                f = go.AddComponent<frob>();
                f.Fullname = name;
                f.ShortName = name;
                f.LongDescription = string.IsNullOrEmpty(e.Short) ? name : e.Short;
                f.frobRange = 3f;
                f.DetailedDescriptionRange = 3f;
                if (box != null) f.collider = box;
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("frob: " + ex.Message); }

            // ItemInfo + Interaction
            ItemInfo info = null;
            if (PeriImporterPlugin.SpawnItemInfo == null || PeriImporterPlugin.SpawnItemInfo.Value)
            {
                try
                {
                    info = go.AddComponent<ItemInfo>();
                    info.ItemName = name;
                    info.Price = e.Price;
                    info.itemflavor = !string.IsNullOrEmpty(e.Desc) ? e.Desc : (e.Short ?? "");
                    try
                    {
                        info.materials = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Renderer>(renderers.ToArray());
                    }
                    catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("materials: " + ex.Message); }
                    CopyTemplateFields(info);
                    pendingInitFrame = Time.frameCount;
                    pendingInit.Add(info);
                }
                catch (Exception ex)
                {
                    info = null;
                    PeriImporterPlugin.Logr?.LogWarning("ItemInfo: " + ex.Message);
                }
            }

            try
            {
                var it = go.AddComponent<Interaction>();
                it.attachedFrob = f;
                it.iteminfo = info;
                it.isItem = info != null;
                it.rBody = rb;
                if (box != null) it.customInteractionName = "Взять " + name;
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("Interaction: " + ex.Message); }

            if (false && info != null && (e.Capacity > 0 || e.Dmg > 0 || string.Equals(e.Type ?? "", "weapon", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    Shoot tpl = null;
                    var all = UnityEngine.Object.FindObjectsOfType<Shoot>();
                    if (all != null && all.Length > 0)
                    {
                        if (!string.IsNullOrEmpty(e.Ref))
                        {
                            string key = e.Ref.ToLowerInvariant();
                            foreach (var s0 in all)
                                if (s0 != null && s0.name != null && s0.name.ToLowerInvariant().Contains(key)) { tpl = s0; break; }
                        }
                        if (tpl == null) tpl = all[0];
                    }

                    if (tpl == null) PeriImporterPlugin.Logr?.LogWarning("Оружие: эталонный Shoot не найден в сцене");
                    else
                    {
                        var sh = go.AddComponent<Shoot>();
                        try { sh.FireModes = tpl.FireModes; } catch { }
                        try { sh.basicFireModes = tpl.basicFireModes; } catch { }
                        try { sh.ShotSound = tpl.ShotSound; } catch { }
                        try { sh.ReloadSound = tpl.ReloadSound; } catch { }
                        try { sh.audioSource = go.AddComponent<AudioSource>(); } catch { }
                        try { sh.oneHanded = tpl.oneHanded; } catch { }
                        try { sh.pumpAction = false; } catch { }

                        sh.DMG = e.Dmg > 0 ? e.Dmg : tpl.DMG;
                        sh.AmmoCount = e.Capacity > 0 ? e.Capacity : tpl.AmmoCount;
                        if (e.Rof > 0f) sh.RateofFire = e.Rof;
                        if (e.Reload > 0f) sh.ReloadTime = e.Reload;
                        sh.SemiAuto = !e.Auto;

                        PeriImporterPlugin.Logr?.LogDebug($"Оружие: {e.Title} (эталон {tpl.name}) ammo={sh.AmmoCount} dmg={sh.DMG} auto={e.Auto} rof={sh.RateofFire} reload={sh.ReloadTime}");
                    }
                }
                catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("Оружие: " + ex.Message); }
            }
            // расходники
            if (info != null && !string.IsNullOrEmpty(e.Type) && e.Type != "prop")
                AddConsumable(go, info, e);

            return go;
        }

        void ApplyExtras(List<string> parts, List<Transform> trs, List<MeshRenderer> rends)
        {
            if (parts == null || parts.Count == 0) return;

            var groups = new Dictionary<string, List<int>>();
            for (int i = 0; i < parts.Count; i++)
            {
                string p = (parts[i] ?? "").ToUpperInvariant();
                int u = p.IndexOf('_');
                string key = u > 0 ? p.Substring(0, u) : p;
                if (!groups.TryGetValue(key, out var lst)) { lst = new List<int>(); groups[key] = lst; }
                lst.Add(i);
            }

            foreach (var kv in groups)
            {
                bool always = kv.Key == "EXTRAONE";
                bool use = always || UnityEngine.Random.value < 0.15f;

                foreach (int i in kv.Value) if (rends[i] != null) rends[i].enabled = false;

                if (!use) { PeriImporterPlugin.Logr?.LogDebug($"Экстра {kv.Key}: не выпала"); continue; }

                int pick = kv.Value[UnityEngine.Random.Range(0, kv.Value.Count)];
                if (rends[pick] != null) rends[pick].enabled = true;
                PeriImporterPlugin.Logr?.LogDebug($"Экстра {kv.Key}: {parts[pick]}");
            }
        }

        static bool InList(string[] keys, string name)
        {
            foreach (var k in keys)
                if (k.Length > 0 && name.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        void AddConsumable(GameObject go, ItemInfo info, Entry e)
        {
            try
            {
                var c = go.AddComponent<ConsumableItem>();
                c.iteminf = info;
                int uses = Mathf.Clamp(e.Uses <= 0 ? 1 : e.Uses, 1, 20);
                c.uses = uses;
                c.currentUses = uses;
                c.isHealth = e.Hp > 0.01f;
                c.healthRestore = e.Hp;
                c.isEnergy = e.Energy > 0.01f;
                c.energyRestore = e.Energy;
                c.AlcoholContent = Mathf.Clamp(e.Alcohol, 0f, 1f);
                c.canbeUsedUp = uses > 1;
                c.usedUp = false;
                c.UseDescription = string.IsNullOrEmpty(e.Short) ? e.Title : e.Short;

                var tpl = Object.FindObjectOfType<ConsumableItem>();
                if (tpl != null && tpl != c)
                {
                    try { c.healclip = tpl.healclip; } catch { }
                    try { c.useclip = tpl.useclip; } catch { }
                    try { c.healtheffectscontroller = tpl.healtheffectscontroller; } catch { }
                    try { c.canvas = tpl.canvas; } catch { }
                    try { c.aplayer = tpl.aplayer; } catch { }
                }
                PeriImporterPlugin.Logr?.LogDebug($"Consumable '{e.Title}': type={e.Type} hp={e.Hp} energy={e.Energy} " +
                                                 $"alc={e.Alcohol} uses={uses}");
            }
            catch (Exception ex) { PeriImporterPlugin.Logr?.LogWarning("ConsumableItem: " + ex.Message); }
        }

        void ClearSpawned()
        {
            int n = 0;
            foreach (var go in spawned)
            {
                try { if (go != null) { Object.Destroy(go); n++; } } catch { }
            }
            spawned.Clear();
            status = L("Удалено объектов: ", "Removed: ") + n;
        }

        void EnsureStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            stTitle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            stHead = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            stSub = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            stSub.normal.textColor = new Color(0.75f, 0.75f, 0.8f);
            stBtn = new GUIStyle(GUI.skin.button) { fontSize = 15 };
            stSmall = new GUIStyle(GUI.skin.button) { fontSize = 13 };
            stTiny = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            stTiny.normal.textColor = new Color(0.6f, 0.6f, 0.66f);

            Font gameFont = null;
            var names = new System.Text.StringBuilder();
            try
            {
                var fonts = Resources.FindObjectsOfTypeAll<Font>();
                if (fonts != null)
                {
                    foreach (var f in fonts)
                    {
                        if (f == null) continue;
                        if (names.Length < 300) names.Append(f.name).Append("; ");
                        string n = f.name.ToLowerInvariant();
                        if (n.Contains("whit") || n.Contains("rabbit"))
                        {
                            gameFont = f;
                            break;
                        }
                    }
                }
            }
            catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("шрифты: " + e.Message); }

            if (gameFont == null)
            {
                try
                {
                    var assets = Resources.FindObjectsOfTypeAll<TMPro.TMP_FontAsset>();
                    if (assets != null)
                    {
                        foreach (var a in assets)
                        {
                            if (a == null) continue;
                            if (names.Length < 600) names.Append("TMP:").Append(a.name).Append("; ");
                            string n = a.name.ToLowerInvariant();
                            if (n.Contains("whit") || n.Contains("rabbit"))
                            {
                                var sf = a.sourceFontFile;
                                if (sf != null) { gameFont = sf; break; }
                            }
                        }
                    }
                }
                catch (Exception e) { PeriImporterPlugin.Logr?.LogWarning("TMP-шрифты: " + e.Message); }
            }

            if (gameFont != null)
            {
                stTitle.font = gameFont;
                PeriImporterPlugin.Logr?.LogDebug("Шрифт меню: " + gameFont.name);
            }

            try
            {
                stBg = new GUIStyle { normal = { background = Solid(new Color(0.05f, 0.05f, 0.07f, 0.97f)) } };
                stBar = new GUIStyle { normal = { background = Solid(new Color(0.17f, 0.17f, 0.21f, 1f)) } };
                stRow = new GUIStyle { normal = { background = Solid(new Color(0.16f, 0.16f, 0.2f, 0.98f)) } };
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogWarning("стили фона: " + e.Message);
                stBg = new GUIStyle();
                stBar = new GUIStyle();
                stRow = new GUIStyle();
            }
        }

        static string Tail(string path, int parts)
        {
            if (string.IsNullOrEmpty(path)) return "";
            var arr = path.Replace('\\', '/').Split('/' );
            int from = Math.Max(0, arr.Length - parts);
            return string.Join("/", arr, from, arr.Length - from);
        }

        static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.wrapMode = TextureWrapMode.Clamp;
            try { Object.DontDestroyOnLoad(t); } catch { }
            return t;
        }

        void OnGUI()
        {
            try
            {
                if (stylesReady && (stBg == null || stBg.normal.background == null)) stylesReady = false;
                EnsureStyles();
                if (!open) return;
                GUI.depth = -100;
                DrawWindow();
            }
            catch (Exception e)
            {
                PeriImporterPlugin.Logr?.LogError("ImporterUI.OnGUI: " + e);
            }
        }

        void DrawWindow()
        {
            HandleDrag();
            GUI.BeginGroup(win);
            try { DrawContents(); }
            catch (Exception e)
            {
                if (guiErrCount++ < 3) PeriImporterPlugin.Logr?.LogError("GUI: " + e);
            }
            finally { GUI.EndGroup(); }
        }

        int guiErrCount;

        bool dragging;
        Vector2 clickPos;
        int clickFrame = -1;

        bool Click(Rect local, string label, GUIStyle style, Vector2 offset)
        {
            GUI.Box(local, label, style);
            if (clickFrame != Time.frameCount) return false;
            if (Time.realtimeSinceStartup - lastClickAt < 0.12f) { clickFrame = -1; return false; }
            var global = new Rect(win.x + offset.x + local.x, win.y + offset.y + local.y, local.width, local.height);
            if (!global.Contains(clickPos)) return false;
            clickFrame = -1;
            lastClickAt = Time.realtimeSinceStartup;
            var ev = Event.current;
            if (ev != null && ev.type == EventType.MouseUp) ev.Use();
            return true;
        }

        float lastClickAt = -10f;

        void HandleDrag()
        {
            var e = Event.current;
            if (e == null) return;
            var titleRect = new Rect(win.x, win.y, win.width - 90f, 28f);
            if (e.type == EventType.MouseDown && e.button == 0 && titleRect.Contains(e.mousePosition)) dragging = true;
            else if (e.type == EventType.MouseUp && e.button == 0) dragging = false;
            if (dragging && e.type == EventType.MouseDrag)
            {
                win.x += e.delta.x;
                win.y += e.delta.y;
                e.Use();
            }
        }

        void DrawContents()
        {
            int step = 0;
            try
            {
                // фон
                var r = new Rect(0, 0, win.width, win.height);
                step = 1;
                GUI.Box(r, "", stBg);
                step = 2;
                GUI.Box(new Rect(0, 0, win.width, 34), "", stBar);
                step = 3;

                step = 7;
                GUI.Label(new Rect(16, 8, 480, 30), "PeriImporter 1.0", stTitle);
                step = 8;
                GUI.Label(new Rect(16, 36, 300, 20), L("Моделей: ", "Models: ") + entries.Count + "   •   " + Tail(PeriImporterPlugin.ModelsRoot, 3), stSub);

                // категории
                int[] cnt = new int[4];
                foreach (var ce in entries) cnt[CategoryOf(ce)]++;

                string[] cats = lang == 0
                    ? new[] { "Пропы", "Энтити", "Транспорт", "Карты" }
                    : new[] { "Props", "Entities", "Vehicles", "Maps" };
                var shown = new List<Entry>();
                for (int ci = 0; ci < 4; ci++)
                {
                    var tabRect = new Rect(16 + ci * 116, 58, 110, 26);
                    var style = ci == cat ? stBtn : stSmall;
                    if (Click(tabRect, cats[ci] + " " + cnt[ci], style, Vector2.zero))
                    {
                        cat = ci;
                        scrollY = 0f;
                    }
                }
                foreach (var ce in entries) if (CategoryOf(ce) == cat) shown.Add(ce);

                step = 80;
                if (Click(new Rect(win.width - 78, 5, 62, 24), lang == 0 ? "EN" : "RU", stSmall, Vector2.zero))
                {
                    lang = 1 - lang;
                    try
                    {
                        if (PeriImporterPlugin.LangEntry != null) PeriImporterPlugin.LangEntry.Value = lang == 0 ? "ru" : "en";
                        PeriImporterPlugin.Instance?.Config.Save();
                    }
                    catch { }
                }

                float top = 94f;
                float bottomH = 74f;
                var view = new Rect(10, top, win.width - 20, win.height - top - bottomH);
                float rowH = 84f;
                float contentH = shown.Count * rowH + 8f;

                step = 9;
                float maxScroll = Mathf.Max(0f, contentH - view.height);
                scrollY = Mathf.Clamp(scrollY, 0f, maxScroll);
                GUI.BeginGroup(view);
                step = 10;

                if (shown.Count == 0)
                    GUI.Label(new Rect(8, 8, view.width - 40, 60),
                        L("Папка пуста.\nBepInEx/plugins/PeriImporter/Models/<Название>/модель.fbx + текстуры.png",
                          "Folder is empty.\nBepInEx/plugins/PeriImporter/Models/<Name>/model.fbx + textures.png"), stSub);

                for (int i = 0; i < shown.Count; i++)
                {
                    float rowY = i * rowH - scrollY;
                    if (rowY > view.height + 4f || rowY + rowH < -4f) continue;

                    var e = shown[i];
                    var row = new Rect(4, rowY, view.width - 24, rowH - 6);
                    step = 11;
                    GUI.Box(row, "", stRow);

                    step = 12;
                    string author = string.IsNullOrEmpty(e.Author) ? L("неизвестен", "unknown") : e.Author;
                    GUI.Label(new Rect(row.x + 10, row.y + 4, row.width - 130, 24), e.FolderName, stHead);
                    GUI.Label(new Rect(row.x + 10, row.y + 29, row.width - 130, 20), L("файл: ", "file: ") + e.ModelFile, stSub);
                    GUI.Label(new Rect(row.x + 10, row.y + 49, row.width - 130, 20),
                        L("автор: ", "author: ") + author + (e.Scale != 1f ? "   •   scale: " + e.Scale.ToString("0.###") : ""), stSub);

                    step = 13;
                    var btn = new Rect(row.xMax - 108, row.y + 20, 96, 32);
                    if (Click(btn, L("СПАВН", "SPAWN"), stBtn, new Vector2(view.x, view.y)))
                    {
                        Spawn(e);
                    }

                    if (e.Note != null)
                        GUI.Label(new Rect(row.xMax - 108, row.y + 4, 104, 16), e.Note, stSub);
                }

                step = 14;
                GUI.EndGroup();

                // полоска
                if (maxScroll > 0.5f)
                {
                    float barH = Mathf.Max(24f, view.height * view.height / contentH);
                    float barY = top + (view.height - barH) * (scrollY / maxScroll);
                    GUI.Box(new Rect(win.width - 14, barY, 6, barH), "", stBar);
                }

                var ev = Event.current;
                if (ev != null && ev.type == EventType.ScrollWheel && view.Contains(ev.mousePosition))
                {
                    scrollY += ev.delta.y * 26f;
                    ev.Use();
                }

                float y = win.height - bottomH + 8;
                step = 15;
                if (Click(new Rect(12, y, 130, 28), L("Обновить", "Refresh"), stSmall, Vector2.zero)) rescanWanted = true;
                if (Click(new Rect(150, y, 170, 28), L("Удалить заспавн.", "Clear spawned"), stSmall, Vector2.zero)) ClearSpawned();
                if (Click(new Rect(win.width - 92, y, 80, 28), L("Закрыть", "Close"), stSmall, Vector2.zero)) Toggle();

                step = 16;
                GUI.Label(new Rect(12, y + 30, win.width - 380, 20), status ?? "", stSub);
                GUI.Label(new Rect(win.width - 366, y + 32, 354, 20),
                    L(key + " — меню   •   автор: Shibsol", key + " — menu   •   by Shibsol"), stTiny);
            }
            catch (Exception e)
            {
                if (guiErrCount++ < 3) PeriImporterPlugin.Logr?.LogError("GUI шаг " + step + ": " + e);
                throw;
            }
        }
    }
}
