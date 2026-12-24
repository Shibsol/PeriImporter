using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PeriDrive
{
    public class PaintUI : MonoBehaviour
    {
        public PaintUI(IntPtr ptr) : base(ptr) { }

        public static PaintUI Instance;
        public Vehicle Target;

        bool visible;
        int layer;
        int dragging = -1;

        static Texture2D bgTex, whiteTex;
        static GUIStyle boxStyle, textStyle, titleStyle;

        static readonly List<Rect> rects = new List<Rect>();
        static readonly List<int> rectKind = new List<int>();
        static readonly List<int> rectArg = new List<int>();

        float[] rgb = { 0.85f, 0.85f, 0.85f };
        Rect[] trackRects = new Rect[3];

        void Awake()
        {
            Instance = this;
            if (bgTex == null)
            {
                bgTex = new Texture2D(1, 1);
                bgTex.SetPixel(0, 0, new Color(0.04f, 0.04f, 0.05f, 0.93f));
                bgTex.Apply();
                DontDestroyOnLoad(bgTex);

                whiteTex = new Texture2D(1, 1);
                whiteTex.SetPixel(0, 0, Color.white);
                whiteTex.Apply();
                DontDestroyOnLoad(whiteTex);

                boxStyle = new GUIStyle();
                boxStyle.normal.background = bgTex;

                textStyle = new GUIStyle();
                textStyle.fontSize = 14;
                textStyle.normal.textColor = new Color(0.92f, 0.92f, 0.92f);

                titleStyle = new GUIStyle(textStyle);
                titleStyle.fontSize = 16;
                titleStyle.normal.textColor = new Color(1f, 0.85f, 0.3f);
            }
        }

        void Update()
        {
            try
            {
                if (Input.GetKeyDown(KeyCode.G))
                {
                    if (visible) { visible = false; dragging = -1; return; }
                    var v = Vehicle.LookedAt();
                    if (v != null && v.HasPaint)
                    {
                        Target = v;
                        layer = 0;
                        visible = true;
                        dragging = -1;
                        SyncFrom(v, 0);
                        PeriDrivePlugin.Logr?.LogInfo("Покрас: открыто меню" + v.name);
                    }
                }
                if (visible && Input.GetKeyDown(KeyCode.Escape)) { visible = false; dragging = -1; }

                if (!visible) return;

                Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);

                if (Input.GetMouseButtonDown(0))
                {
                    for (int i = 0; i < 3; i++)
                        if (trackRects[i].width > 0f && trackRects[i].Contains(m)) { dragging = i; break; }
                }
                if (Input.GetMouseButtonUp(0))
                {
                    if (dragging >= 0) Apply();
                    else
                    {
                        for (int i = 0; i < rects.Count; i++)
                        {
                            if (!rects[i].Contains(m)) continue;
                            if (rectKind[i] == 0) { layer = rectArg[i]; SyncFrom(Target, layer); Apply(); }
                            else if (rectKind[i] == 1) visible = false;
                            break;
                        }
                    }
                    dragging = -1;
                }

                if (dragging >= 0)
                {
                    var r = trackRects[dragging];
                    float v2 = Mathf.Clamp01((m.x - r.x) / Mathf.Max(1f, r.width));
                    if (Mathf.Abs(rgb[dragging] - v2) > 0.004f)
                    {
                        rgb[dragging] = v2;
                        Apply();
                    }
                }
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("PaintUI: " + e.Message); }
        }

        void Apply()
        {
            if (Target == null) return;
            Target.ApplyPaint(layer, new Color(rgb[0], rgb[1], rgb[2]));
        }

        public void SyncFrom(Vehicle v, int layerIdx)
        {
            try
            {
                var col = v.GetPaintColor(layerIdx);
                if (col.a > 0f) { rgb[0] = col.r; rgb[1] = col.g; rgb[2] = col.b; }
            }
            catch { }
        }

        void OnGUI()
        {
            if (!visible || Target == null) return;
            try
            {
                rects.Clear(); rectKind.Clear(); rectArg.Clear();

                int w = 260, h = Target.HasPaintTwo ? 212 : 178;
                int x = Screen.width - w - 30, y = 130;

                GUI.Box(new Rect(x, y, w, h), "", boxStyle);
                GUI.Label(new Rect(x + 12, y + 8, w - 24, 20), "ПОКРАС: " + Target.name, titleStyle);

                string[] names = { "R", "G", "B" };
                for (int i = 0; i < 3; i++)
                {
                    int ly = y + 40 + i * 32;
                    GUI.Label(new Rect(x + 12, ly, 16, 18), names[i], textStyle);

                    var track = new Rect(x + 34, ly + 6, w - 110, 12);
                    trackRects[i] = track;

                    GUI.Box(track, "", boxStyle);
                    GUI.Label(new Rect(x + w - 66, ly, 56, 18), Mathf.RoundToInt(rgb[i] * 255f).ToString(), textStyle);

                    float t = Mathf.Clamp01(rgb[i]);
                    var knob = new Rect(track.x + t * (track.width - 10f), track.y - 3f, 10f, 18f);
                    var st = new GUIStyle();
                    st.normal.background = whiteTex;
                    GUI.Box(knob, "", st);
                }

                int by = y + 40 + 3 * 32 + 4;

                if (Target.HasPaintTwo)
                {
                    var r1 = new Rect(x + 12, by, 100, 24);
                    var r2 = new Rect(x + 120, by, 100, 24);
                    GUI.Box(r1, "", boxStyle);
                    GUI.Box(r2, "", boxStyle);
                    GUI.Label(new Rect(r1.x + 8, r1.y + 3, 90, 18), layer == 0 ? "[ Слой 1 ]" : "Слой 1", textStyle);
                    GUI.Label(new Rect(r2.x + 8, r2.y + 3, 90, 18), layer == 1 ? "[ Слой 2 ]" : "Слой 2", textStyle);
                    rects.Add(r1); rectKind.Add(0); rectArg.Add(0);
                    rects.Add(r2); rectKind.Add(0); rectArg.Add(1);
                    by += 30;
                }

                var rc = new Rect(x + w - 100, by, 88, 24);
                GUI.Box(rc, "", boxStyle);
                GUI.Label(new Rect(rc.x + 12, rc.y + 3, 80, 18), "Закрыть (G)", textStyle);
                rects.Add(rc); rectKind.Add(1); rectArg.Add(0);
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("PaintUI.OnGUI: " + e.Message); }
        }
    }
}
