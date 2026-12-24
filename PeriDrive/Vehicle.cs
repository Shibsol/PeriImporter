using System;
using System.Collections.Generic;
using UnityEngine.Networking;
using System.Globalization;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PeriDrive
{
    public class PcmFeeder
    {
        public float[] samples;
        int pos;
        public void Read(float[] buffer)
        {
            if (samples == null || buffer == null) return;
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = pos < samples.Length ? samples[pos] : 0f;
                pos++;
            }
            if (pos >= samples.Length) pos = 0;
        }
    }
    public class Vehicle : MonoBehaviour
    {
        public Vehicle(IntPtr ptr) : base(ptr) { }

        // настройк
        public float SuspHeight = 0.35f;
        public float SuspStiffness = 8000f;
        public float SuspDamping = 3000f;
        public float SteerAngle = 32f;
        public float SteerSpeed = 140f;      // в секу
        public float EnginePower = 12000f;
        public float[] GearRatios = new float[] { 3.2f, 2.1f, 1.5f, 1.1f, 0.85f };
        public float GripFront = 0.85f;
        public float GripRear = 0.85f;
        public float BrakeBias = 0.5f;       // 0 = перед, 1 = зад
        public int Drive = 2;       /// 0 FWD, 1 RWD, 2 AWD

        Transform[] wheels;
        float[] radii;
        Transform seat;
        float[] wheelRestY;
        Rigidbody rb;
        Collider[] carColliders;
        int[] savedLayers;
        PlayerMovement playerMovement;
        Transform player;
        Transform playerParentSaved;
        bool driving;
        int gear = 1;
        float steerCurrent;
        public static Vehicle Active;
        public bool HasPaint { get; private set; }
        public bool HasPaintTwo { get; private set; }
        bool statsLoaded;
        float mirrorSign = 1f;
        Transform seatHolder;
        AudioSource engine;
        UnityWebRequest engineReq;
        AudioType engineType;
        bool powerFromStats;
        float[] spin;
        Quaternion[] origLocal;
        Rigidbody[] playerRbs;
        Collider[] playerColliders;
        bool[] colState, rbKinematic, rbGravity;
        Vector3 playerScaleSaved;
        Transform rearLights, frontLights, turnL, turnR, reverseLights;
        bool headlights, hazard, leftSignal, rightSignal, blinkOn;
        float blinkTimer;
        bool parked = true;   // при спавне машина стоит на ручнике
        List<Material> rearMats, frontMats, turnLMats, turnRMats, reverseMats;
        Transform steerWheel; Quaternion steerInit;
        int lightState = -1;
        bool stiffnessFromStats;
        int savedCamMask;
        bool camMaskSaved;
        const int CarLayer = 31;
        int playerLayer = 0;
        int rayMask = ~0;
        float ignoreTimer;
        float stuckTimer;
        readonly HashSet<Collider> ignoredBlockers = new HashSet<Collider>();

        public void Setup(Transform[] ws)
        {
            try
            {
                wheels = ws;
                rb = GetComponent<Rigidbody>();
                carColliders = GetComponentsInChildren<Collider>();
                savedLayers = new int[carColliders.Length];
                for (int i = 0; i < carColliders.Length; i++) savedLayers[i] = carColliders[i].gameObject.layer;

                mirrorSign = transform.lossyScale.x < 0f ? -1f : 1f;
                radii = new float[wheels.Length];
                spin = new float[wheels.Length];
                origLocal = new Quaternion[wheels.Length];
                wheelRestY = new float[wheels.Length];
                for (int i = 0; i < wheels.Length; i++)
                {
                    if (wheels[i] == null) continue;
                    wheelRestY[i] = wheels[i].localRotation.y;
                    origLocal[i] = wheels[i].localRotation;
                    radii[i] = MakeWheelCollider(wheels[i]);
                }

                foreach (var t in GetComponentsInChildren<Transform>())
                    if (t != null && t.name != null && t.name.ToUpperInvariant().StartsWith("SEAT")) { seat = t; break; }
                PeriDrivePlugin.Logr?.LogInfo("PeriDrive: колёс " + wheels.Length + ", кресло: " + (seat != null ? seat.name : "нет"));
                for (int i = 0; i < wheels.Length && i < 8; i++)
                {
                    var w = wheels[i];
                    PeriDrivePlugin.Logr?.LogInfo($"  колесо {i}: {w.name} local={w.localPosition} radius={(i < radii.Length ? radii[i] : 0):0.00}");
                }

                if (rb != null) FixCarPhysics();
                foreach (var tr in GetComponentsInChildren<Transform>())
                {
                    if (tr == null || tr.name == null) continue;
                    string n = tr.name.ToUpperInvariant();
                    if (n.StartsWith("ZAD_FARI") && rearLights == null) rearLights = tr;
                    else if (n.StartsWith("PERED_FARI") && frontLights == null) frontLights = tr;
                    else if (n.StartsWith("POVOROT_L") && turnL == null) turnL = tr;
                    else if (n.StartsWith("POVOROT_R") && turnR == null) turnR = tr;
                    else if (n.StartsWith("ZAD_OGNI") && reverseLights == null) reverseLights = tr;
                    else if (n.StartsWith("STEER") && steerWheel == null) { steerWheel = tr; steerInit = tr.localRotation; }
                }
                rearMats = CollectMats(rearLights);
                frontMats = CollectMats(frontLights);
                turnLMats = CollectMats(turnL);
                turnRMats = CollectMats(turnR);
                reverseMats = CollectMats(reverseLights);
                PeriDrivePlugin.Logr?.LogInfo($"PeriDrive: фары {frontMats.Count}, стопы {rearMats.Count}, поворотники {turnLMats.Count}/{turnRMats.Count}");

                LoadStats();
                if (rb != null)
                {
                    float needed = rb.mass * 9.81f / Mathf.Max(1, wheels.Length) / 0.85f;
                    if (SuspStiffness > needed * 2.5f || SuspStiffness < needed * 0.4f)
                    {
                        PeriDrivePlugin.Logr?.LogInfo($"PeriDrive: жёсткость {SuspStiffness:0} -> {needed:0} (под массу {rb.mass:0} кг)");
                        SuspStiffness = needed;
                    }
                    if (!powerFromStats)
                        EnginePower = Mathf.Clamp(rb.mass * 12f, 3000f, 400000f);
                    SuspDamping = SuspStiffness * 0.4f;
                    PeriDrivePlugin.Logr?.LogInfo($"PeriDrive: масса {rb.mass:0} кг, stiffness {SuspStiffness:0}, damping {SuspDamping:0}, power {EnginePower:0}");
                }
                CollectPaint();
                NotPickable();
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogError("Vehicle.Setup: " + e); }
        }

        void FixCarPhysics()
        {
            try
            {
                var b = new Bounds(transform.position, Vector3.one * 0.1f);
                bool first = true;
                foreach (var r in GetComponentsInChildren<Renderer>())
                {
                    if (r == null) continue;
                    if (first) { b = r.bounds; first = false; }
                    else b.Encapsulate(r.bounds);
                }
                float vol = Mathf.Max(0.1f, b.size.x * b.size.y * b.size.z);
                float massFromVolume = Mathf.Clamp(vol * 90f, 600f, 3500f);

                if (rb.mass < 200f || rb.mass > 5000f)
                    rb.mass = massFromVolume;
                if (wheels == null || wheels.Length < 4)
                    PeriDrivePlugin.Logr?.LogWarning("PeriDrive: колёс меньше 4 - машина может вести себя странно");

                rb.drag = 0.02f;
                rb.angularDrag = 1.2f;
                try { rb.maxAngularVelocity = 4f; } catch { }
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

                float wheelRadius = 0.35f;
                if (radii != null && radii.Length > 0)
                {
                    wheelRadius = 0f;
                    foreach (var r in radii) wheelRadius = Mathf.Max(wheelRadius, r);
                }

                var box = GetComponent<BoxCollider>();
                if (box != null)
                {
                    float wheelBottomLocal = 0f;
                    if (wheels != null && wheels.Length > 0)
                    {
                        float sum = 0f; int cnt = 0;
                        foreach (var w in wheels)
                            if (w != null) { sum += transform.InverseTransformPoint(w.position).y; cnt++; }
                        if (cnt > 0) wheelBottomLocal = sum / cnt - wheelRadius;
                    }
                    float bottom = box.center.y - box.size.y * 0.5f;
                    float newBottom = Mathf.Max(bottom, wheelBottomLocal + 0.25f);
                    float cut = newBottom - bottom;
                    if (cut > 0.01f)
                    {
                        box.size = new Vector3(box.size.x * 0.95f, Mathf.Max(0.2f, box.size.y - cut), box.size.z * 0.95f);
                        box.center = new Vector3(box.center.x, box.center.y + cut * 0.5f, box.center.z);
                        PeriDrivePlugin.Logr?.LogInfo($"PeriDrive: кузов поднят на {cut:0.00} м над низом колёс");
                    }
                }

                if (wheels != null)
                    foreach (var w in wheels)
                    {
                        if (w == null) continue;
                        var cols = w.GetComponentsInChildren<Collider>();
                        foreach (var c in cols) if (c != null) c.isTrigger = true;
                    }

                Vector3 com = Vector3.zero;
                int n = 0;
                if (wheels != null)
                    foreach (var w in wheels)
                        if (w != null) { com += transform.InverseTransformPoint(w.position); n++; }
                if (n > 0)
                {
                    com /= n;
                    com.y += wheelRadius * 0.3f;
                    rb.centerOfMass = com;
                }
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("FixCarPhysics: " + e.Message); }
        }

        void NotPickable()
        {
            try
            {
                var info = GetComponent<ItemInfo>();
                if (info != null) info.enabled = false;
                var it = GetComponent<Interaction>();
                if (it != null) { it.isItem = false; it.iteminfo = null; }
                var f = GetComponent<frob>();
                if (f != null) f.LongDescription = "Сесть — F";
                var it2 = GetComponent<Interaction>();
                if (it2 != null) it2.customInteractionName = "Сесть";
            }
            catch { }
        }

        float MakeWheelCollider(Transform wheel)
        {
            float radius = 0.35f;
            try
            {
                var mf = wheel.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) return radius;
                var b = mf.sharedMesh.bounds;
                var e = b.extents;
                int axis = 0;
                if (e.y <= e.x && e.y <= e.z) axis = 1;
                else if (e.z <= e.x && e.z <= e.y) axis = 2;
                radius = axis == 0 ? Mathf.Max(e.y, e.z) : axis == 1 ? Mathf.Max(e.x, e.z) : Mathf.Max(e.x, e.y);
                float halfLen = axis == 0 ? e.x : axis == 1 ? e.y : e.z;
                radius = Mathf.Clamp(radius, 0.08f, 0.62f);   // колесо не может быть 2 м
                halfLen = Mathf.Clamp(halfLen, 0.03f, 0.5f);

                var col = new GameObject("wheel_collider");
                col.transform.SetParent(wheel, false);
                if (axis == 0) col.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                else if (axis == 2) col.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

                var mc = col.AddComponent<MeshCollider>();
                mc.sharedMesh = CylinderMesh(radius, halfLen);
                mc.convex = true;
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("wheel collider: " + e.Message); }
            return radius;
        }

        static Mesh CylinderMesh(float r, float halfH)
        {
            const int seg = 14;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                float x = Mathf.Cos(a) * r, z = Mathf.Sin(a) * r;
                verts.Add(new Vector3(x, -halfH, z));
                verts.Add(new Vector3(x, halfH, z));
            }
            for (int i = 0; i < seg; i++)
            {
                int a0 = i * 2, b0 = ((i + 1) % seg) * 2;
                tris.Add(a0); tris.Add(b0); tris.Add(a0 + 1);
                tris.Add(b0); tris.Add(b0 + 1); tris.Add(a0 + 1);
            }
            int c0 = verts.Count; verts.Add(new Vector3(0f, -halfH, 0f));
            int c1 = verts.Count; verts.Add(new Vector3(0f, halfH, 0f));
            for (int i = 0; i < seg; i++)
            {
                int a0 = i * 2, b0 = ((i + 1) % seg) * 2;
                tris.Add(c0); tris.Add(b0); tris.Add(a0);
                tris.Add(c1); tris.Add(a0 + 1); tris.Add(b0 + 1);
            }
            var mesh = new Mesh();
            mesh.name = "PeriCylinder";
            mesh.vertices = verts.ToArray();
            mesh.triangles = tris.ToArray();
            return mesh;
        }

        void Update()
        {
            try
            {
                LightsUpdate();
                if (!driving)
                {
                    if (Input.GetKeyDown(KeyCode.F) && Active == null && LookedAtThis()) Enter();
                }
                else
                {
                    if (Input.GetKeyDown(KeyCode.F)) Exit();
                    Shift();
                    if (Input.GetKeyDown(KeyCode.H) && rb != null)
                    {
                        rb.AddForce(Vector3.up * rb.mass * 3f, ForceMode.Impulse);
                        PeriDrivePlugin.Logr?.LogInfo("PeriDrive: прыжок");
                    }
                }
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("Vehicle.Update: " + e.Message); }
        }

        public bool LookedAtThis()
        {
            var cam = Camera.main;
            if (cam == null) return false;
            if ((cam.transform.position - transform.position).sqrMagnitude > 64f) return false;
            if (!Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore))
                return false;
            if (hit.collider == null) return false;
            return hit.collider.transform.IsChildOf(transform);
        }

        public static Vehicle LookedAt()
        {
            try
            {
                var cam = Camera.main;
                if (cam == null) return null;
                if (!Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 15f, ~0, QueryTriggerInteraction.Ignore))
                    return null;
                if (hit.collider == null) return null;
                var v = hit.collider.GetComponentInParent<Vehicle>();
                return v;
            }
            catch { return null; }
        }

        void Enter()
        {
            try
            {
                var pm = Object.FindObjectOfType<PlayerMovement>();
                if (pm == null) { PeriDrivePlugin.Logr?.LogWarning("PlayerMovement не найден"); return; }

                playerMovement = pm;
                player = pm.transform;
                playerParentSaved = player.parent;


                try
                {
                    playerScaleSaved = player.localScale;
                    playerRbs = player.GetComponentsInChildren<Rigidbody>();
                    rbKinematic = new bool[playerRbs.Length];
                    rbGravity = new bool[playerRbs.Length];
                    for (int i = 0; i < playerRbs.Length; i++)
                    {
                        var r = playerRbs[i];
                        if (r == null) continue;
                        rbKinematic[i] = r.isKinematic;
                        rbGravity[i] = r.useGravity;
                        r.isKinematic = true;
                        r.useGravity = false;
                    }
                    playerColliders = player.GetComponentsInChildren<Collider>();
                    colState = new bool[playerColliders.Length];
                    for (int i = 0; i < playerColliders.Length; i++)
                    {
                        var c = playerColliders[i];
                        if (c == null) continue;
                        colState[i] = c.enabled;
                        c.enabled = false;
                    }
                }
                catch (Exception ex) { PeriDrivePlugin.Logr?.LogWarning("player physics: " + ex.Message); }

                if (seatHolder == null)
                {
                    var h = new GameObject("seat_holder");
                    seatHolder = h.transform;
                    seatHolder.SetParent(transform, false);
                    seatHolder.localPosition = seat != null ? transform.InverseTransformPoint(seat.position) : new Vector3(0f, 0.9f, 0f);
                    seatHolder.localRotation = Quaternion.identity;
                    seatHolder.localScale = mirrorSign < 0f ? new Vector3(-1f, 1f, 1f) : Vector3.one;
                }

                player.SetParent(seatHolder, false);
                player.localPosition = Vector3.zero;
                player.localRotation = Quaternion.identity;
                player.localScale = playerScaleSaved;

                ApplyCarLayer();
                Active = this;
                driving = true;
                parked = false;
                gear = 1;
                PeriDrivePlugin.Logr?.LogInfo("PeriDrive: игрок сел в " + name);
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogError("Enter: " + e); }
        }

        void Exit()
        {
            try
            {
                driving = false;
                if (Active == this) Active = null;
                parked = Input.GetKey(KeyCode.Space);
                if (player != null)
                {
                    Vector3 side = transform.right * 2.4f;
                    Vector3 exitPos = transform.position + side + Vector3.up * 0.5f;
                    if (Physics.Raycast(transform.position + side + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore))
                        exitPos = hit.point + Vector3.up * 0.15f;

                    player.SetParent(playerParentSaved, true);
                    player.position = exitPos;
                    player.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

                    if (playerRbs != null)
                        foreach (var r in playerRbs)
                            if (r != null)
                            {
                                try { r.velocity = Vector3.zero; r.angularVelocity = Vector3.zero; } catch { }
                                try { r.Sleep(); } catch { }
                            }
                }
                try
                {
                    if (playerColliders != null && colState != null)
                        for (int i = 0; i < playerColliders.Length && i < colState.Length; i++)
                            if (playerColliders[i] != null) playerColliders[i].enabled = colState[i];
                    if (playerRbs != null && rbKinematic != null)
                        for (int i = 0; i < playerRbs.Length && i < rbKinematic.Length; i++)
                        {
                            var r = playerRbs[i];
                            if (r == null) continue;
                            r.isKinematic = rbKinematic[i];
                            r.useGravity = i < rbGravity.Length ? rbGravity[i] : true;
                        }
                    if (player != null) player.localScale = playerScaleSaved;
                }
                catch { }

                RestoreCarLayer();
                PeriDrivePlugin.Logr?.LogInfo("PeriDrive: игрок вышел");
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogError("Exit: " + e); }
        }

        void SetLayers(int layer)
        {
            if (carColliders == null || savedLayers == null) return;
            for (int i = 0; i < carColliders.Length; i++)
            {
                if (carColliders[i] == null) continue;
                try { carColliders[i].gameObject.layer = layer < 0 ? savedLayers[i] : layer; } catch { }
            }
        }

        void ApplyCarLayer()
        {
            try
            {
                for (int i = 0; i < 32; i++)
                    Physics.IgnoreLayerCollision(CarLayer, i, false);

                var pm = Object.FindObjectOfType<PlayerMovement>();
                if (pm != null)
                {
                    playerLayer = pm.gameObject.layer;
                    Physics.IgnoreLayerCollision(CarLayer, playerLayer, true);   // игрок внутри
                }

                rayMask = ~((1 << CarLayer) | (1 << 2));

                SetLayers(CarLayer);

                var pivot = Object.FindObjectOfType<CameraPivot>();
                if (pivot != null)
                {
                    savedCamMask = pivot.defaultMask.value;
                    camMaskSaved = true;
                    var m = new LayerMask();
                    m.value = savedCamMask & ~(1 << CarLayer);
                    pivot.defaultMask = m;
                }
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("car layer: " + e.Message); }
        }

        void RestoreCarLayer()
        {
            try
            {
                SetLayers(-1);
                if (camMaskSaved)
                {
                    var pivot = Object.FindObjectOfType<CameraPivot>();
                    if (pivot != null)
                    {
                        var m = new LayerMask();
                        m.value = savedCamMask;
                        pivot.defaultMask = m;
                    }
                    camMaskSaved = false;
                }
            }
            catch { }
        }

        void LateUpdate()
        {
            if (!driving || player == null) return;
            try
            {
                if (playerRbs != null)
                    foreach (var r in playerRbs)
                        if (r != null) { r.velocity = Vector3.zero; r.angularVelocity = Vector3.zero; }
            }
            catch { }
        }

        static List<Material> CollectMats(Transform part)
        {
            var list = new List<Material>();
            if (part == null) return list;
            try
            {
                foreach (var r in part.GetComponentsInChildren<Renderer>())
                {
                    if (r == null) continue;
                    foreach (var m in r.materials) if (m != null) list.Add(m);
                }
            }
            catch { }
            return list;
        }

        static void SetEmission(List<Material> mats, Color c)
        {
            if (mats == null) return;
            bool on = c.maxColorComponent > 0.01f;
            foreach (var m in mats)
            {
                try
                {
                    if (m.HasProperty("_EmissiveColor")) m.SetColor("_EmissiveColor", c);
                    if (m.HasProperty("_EmissiveIntensity")) m.SetFloat("_EmissiveIntensity", 1f);
                    if (on) m.EnableKeyword("_EMISSIVE_COLOR");
                    else m.DisableKeyword("_EMISSIVE_COLOR");
                }
                catch { }
            }
        }

        void LightsUpdate()
        {
            try
            {
                if (driving)
                {
                    if (Input.GetKeyDown(KeyCode.L)) { headlights = !headlights; lightState = -1; }
                    if (Input.GetKeyDown(KeyCode.LeftBracket)) { leftSignal = !leftSignal; rightSignal = false; lightState = -1; }
                    if (Input.GetKeyDown(KeyCode.RightBracket)) { rightSignal = !rightSignal; leftSignal = false; lightState = -1; }
                    if (Input.GetKeyDown(KeyCode.X)) { hazard = !hazard; lightState = -1; }
                }

                blinkTimer += Time.deltaTime;
                if (blinkTimer >= 0.5f) { blinkTimer = 0f; blinkOn = !blinkOn; lightState = -1; }

                float fwdSpeed = rb != null ? Vector3.Dot(rb.velocity, transform.forward) : 0f;
                bool sHeld = driving && Input.GetKey(KeyCode.S);
                bool reverse = sHeld && fwdSpeed < -0.5f;      // реально едем назад
                bool brake = sHeld && !reverse;               // назад - без стопов
                int state = (headlights ? 1 : 0) | (brake ? 2 : 0) | (blinkOn ? 4 : 0) | (reverse ? 32 : 0)
                            | ((leftSignal || hazard) ? 8 : 0) | ((rightSignal || hazard) ? 16 : 0);
                if (state == lightState) return;
                lightState = state;

                var white = new Color(2.2f, 2.2f, 2.1f);
                var redDim = new Color(0.5f, 0.02f, 0.02f);
                var redBrake = headlights ? new Color(2.2f, 0.08f, 0.06f) : new Color(1.5f, 0.05f, 0.03f);
                var amber = new Color(2.0f, 0.75f, 0.06f);

                SetEmission(frontMats, headlights ? white : Color.black);
                SetEmission(rearMats, brake ? redBrake : (headlights ? redDim : Color.black));
                SetEmission(reverseMats, reverse ? new Color(2.2f, 2.2f, 2.2f) : Color.black);
                SetEmission(turnLMats, (leftSignal || hazard) && blinkOn ? amber : Color.black);
                SetEmission(turnRMats, (rightSignal || hazard) && blinkOn ? amber : Color.black);
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("Lights: " + e.Message); }
        }

        void IgnoreInvisibleBlockers()
        {
            try
            {
                if (carColliders == null || carColliders.Length == 0) return;
                float carBottom = transform.position.y;
                var around = Physics.OverlapSphere(transform.position + Vector3.up * 2f, 25f, ~0, QueryTriggerInteraction.Ignore);
                foreach (var c in around)
                {
                    if (c == null || ignoredBlockers.Contains(c)) continue;
                    if (c.transform.IsChildOf(transform)) continue;
                    if (!IsInvisible(c)) continue;

                    var b = c.bounds;
                    if (b.min.y < carBottom + 1.0f) continue;   // невидимый пол/бордюр - пусть держит

                    ignoredBlockers.Add(c);
                    foreach (var own in carColliders)
                        if (own != null) { try { Physics.IgnoreCollision(own, c, true); } catch { } }
                }
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("blockers: " + e.Message); }
        }

        List<Material> paint1, paint2;

        void StartEngineLoad()
        {
            try
            {
                string path = FindModelFile(name, "rev");
                PeriDrivePlugin.Logr?.LogInfo("Звук: поиск rev для '" + name + "' -> " + (path ?? "не найден"));
                if (path == null) return;

                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext != ".wav")
                {
                    PeriDrivePlugin.Logr?.LogWarning("Звук: поддерживается только .wav (файл " + ext + ")");
                    return;
                }

                byte[] data = System.IO.File.ReadAllBytes(path);
                PeriDrivePlugin.Logr?.LogInfo("Звук: файл " + data.Length + " байт");

                AudioClip clip = null;
                try
                {
                    clip = WavToClip(data, System.IO.Path.GetFileNameWithoutExtension(path));
                    PeriDrivePlugin.Logr?.LogInfo("Звук: клип " + (clip == null ? "null" : clip.length.ToString("0.0") + " c / " + clip.frequency + " Гц / ch " + clip.channels));
                }
                catch (Exception ex) { PeriDrivePlugin.Logr?.LogWarning("Звук: WavToClip " + ex.GetType().Name + ": " + ex.Message); return; }
                if (clip == null) { PeriDrivePlugin.Logr?.LogWarning("Звук: не удалось разобрать wav"); return; }

                try { engine = gameObject.AddComponent<AudioSource>(); }
                catch (Exception ex) { PeriDrivePlugin.Logr?.LogWarning("Звук: AudioSource " + ex.GetType().Name + ": " + ex.Message); return; }
                engine.clip = clip;
                engine.loop = true;
                engine.playOnAwake = false;
                engine.spatialBlend = 1f;
                engine.volume = 0f;
                engine.dopplerLevel = 0.2f;
                engine.rolloffMode = AudioRolloffMode.Linear;
                engine.minDistance = 4f;
                engine.maxDistance = 40f;
                PeriDrivePlugin.Logr?.LogInfo("Звук двигателя загружен: " + clip.length.ToString("0.0") + " c, " + clip.frequency + " Гц");
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("Звук: " + e.Message); }
        }

        static AudioClip WavToClip(byte[] d, string clipName)
        {
            if (d == null || d.Length < 44) return null;
            if (d[0] != 'R' || d[1] != 'I' || d[2] != 'F' || d[3] != 'F') return null;

            int pos = 12, channels = 1, freq = 44100, bits = 16, fmt = 1, dataOff = -1, dataLen = 0;
            while (pos + 8 <= d.Length)
            {
                string id = "" + (char)d[pos] + (char)d[pos + 1] + (char)d[pos + 2] + (char)d[pos + 3];
                int size = BitConverter.ToInt32(d, pos + 4);
                int body = pos + 8;
                if (id == "fmt " && body + 16 <= d.Length)
                {
                    fmt = BitConverter.ToInt16(d, body);
                    channels = BitConverter.ToInt16(d, body + 2);
                    freq = BitConverter.ToInt32(d, body + 4);
                    bits = BitConverter.ToInt16(d, body + 14);
                }
                else if (id == "data") { dataOff = body; dataLen = size; break; }
                if (size < 0) break;
                pos = body + size + (size & 1);
            }

            if (dataOff < 0 || dataLen <= 0) return null;
            int bps = bits / 8;
            if (bps <= 0) return null;

            int count = Mathf.Min(dataLen, d.Length - dataOff) / bps;
            if (count <= 1) return null;

            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                int o = dataOff + i * bps;
                float v = 0f;
                if (fmt == 3 && bits == 32) v = BitConverter.ToSingle(d, o);
                else if (bits == 16) v = BitConverter.ToInt16(d, o) / 32768f;
                else if (bits == 8) v = (d[o] - 128) / 128f;
                else if (bits == 24)
                {
                    int s3 = d[o] | (d[o + 1] << 8) | (d[o + 2] << 16);
                    if ((s3 & 0x800000) != 0) s3 |= unchecked((int)0xFF000000);
                    v = s3 / 8388608f;
                }
                else if (bits == 32) v = BitConverter.ToInt32(d, o) / 2147483648f;
                samples[i] = Mathf.Clamp(v, -1f, 1f);
            }

            int frames = count / Mathf.Max(1, channels);
            try
            {
                var feeder = new PcmFeeder { samples = samples };
                var cb = (AudioClip.PCMReaderCallback)Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<AudioClip.PCMReaderCallback>(new Action<float[]>(feeder.Read));
                var sc = AudioClip.Create(clipName, Mathf.Max(1, frames), Mathf.Max(1, channels), Mathf.Max(8000, freq), true, cb);
                if (sc != null)
                {
                    PeriDrivePlugin.Logr?.LogInfo("Звук: клип через PCM-колбэк");
                    return sc;
                }
            }
            catch (Exception ex) { PeriDrivePlugin.Logr?.LogWarning("Звук: PCM-колбэк " + ex.Message); }

            AudioClip clip;
            try { clip = AudioClip.Create(clipName, Mathf.Max(1, frames), Mathf.Max(1, channels), Mathf.Max(8000, freq), false); }
            catch (Exception ex) { PeriDrivePlugin.Logr?.LogWarning("Звук: Create " + ex.Message); return null; }
            if (clip == null) { PeriDrivePlugin.Logr?.LogWarning("Звук: Create вернул null"); return null; }

            try { clip.SetData(samples, 0); }
            catch (Exception ex)
            {
                PeriDrivePlugin.Logr?.LogWarning("Звук: SetData " + ex.Message);
                try
                {
                    var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(samples.Length);
                    for (int i = 0; i < samples.Length; i++) arr[i] = samples[i];
                    clip.SetData(arr, 0);
                    PeriDrivePlugin.Logr?.LogInfo("Звук: SetData через Il2CppStructArray ок");
                }
                catch (Exception ex2) { PeriDrivePlugin.Logr?.LogWarning("Звук: SetData2 " + ex2.Message); return null; }
            }
            return clip;
        }
        static string FindModelFile(string modelName, string baseName)
        {
            try
            {
                string root = PeriDrivePlugin.ModelsRoot;
                if (string.IsNullOrEmpty(root) || !System.IO.Directory.Exists(root)) return null;
                string key = (modelName ?? "").Trim().ToLowerInvariant();
                foreach (var dir in System.IO.Directory.GetDirectories(root, "*", System.IO.SearchOption.AllDirectories))
                {
                    string info = System.IO.Path.Combine(dir, "info.txt");
                    bool match = System.IO.Path.GetFileName(dir).ToLowerInvariant() == key;
                    if (!match && System.IO.File.Exists(info))
                    {
                        foreach (var line in System.IO.File.ReadAllLines(info))
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0) continue;
                            if (line.Substring(0, eq).Trim().ToLowerInvariant() == "name" &&
                                line.Substring(eq + 1).Trim().ToLowerInvariant() == key) { match = true; break; }
                        }
                    }
                    if (!match) continue;
                    foreach (var f in System.IO.Directory.GetFiles(dir))
                    {
                        string n = System.IO.Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                        if (n == baseName) return f;
                    }
                }
            }
            catch { }
            return null;
        }

        void UpdateEngineSound(float speed)
        {
            try
            {
                if (engine == null) return;
                if (!driving) { if (engine.isPlaying) engine.Stop(); return; }

                if (!engine.isPlaying) { engine.volume = 0f; engine.Play(); }

                float sp = Mathf.Abs(speed);
                bool gas = Input.GetKey(KeyCode.W);
                engine.pitch = Mathf.Clamp(0.85f + sp / 45f + (gas ? 0.15f : 0f), 0.8f, 2.1f);
                engine.volume = Mathf.Clamp01(0.18f + sp / 60f * 0.22f);
            }
            catch { }
        }

        void CollectPaint()
        {
            try
            {
                paint1 = new List<Material>();
                paint2 = new List<Material>();
                foreach (var r in GetComponentsInChildren<MeshRenderer>())
                {
                    if (r == null) continue;
                    foreach (var m in r.materials)
                    {
                        if (m == null || m.name == null) continue;
                        string n = m.name.ToUpperInvariant();
                        if (n.IndexOf("PAINT_2", StringComparison.Ordinal) >= 0) paint2.Add(m);
                        else if (n.IndexOf("PAINT_1", StringComparison.Ordinal) >= 0) paint1.Add(m);
                    }
                }
                HasPaint = paint1.Count > 0 || paint2.Count > 0;
                HasPaintTwo = paint2.Count > 0;
                if (HasPaint) PeriDrivePlugin.Logr?.LogInfo($"Покрас: слой1 {paint1.Count}, слой2 {paint2.Count}");
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("CollectPaint: " + e.Message); }
        }

        public Color GetPaintColor(int layerIdx)
        {
            try
            {
                var list = layerIdx == 1 && paint2 != null && paint2.Count > 0 ? paint2 : paint1;
                if (list != null && list.Count > 0 && list[0] != null && list[0].HasProperty("_BaseColor"))
                    return list[0].GetColor("_BaseColor");
            }
            catch { }
            return new Color(0f, 0f, 0f, 0f);
        }

        public void ApplyPaint(int layerIdx, Color c)
        {
            try
            {
                var list = layerIdx == 1 && paint2 != null && paint2.Count > 0 ? paint2 : paint1;
                if (list == null) return;
                foreach (var m in list)
                {
                    if (m == null) continue;
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                    if (m.HasProperty("_Color")) m.SetColor("_Color", c);
                    if (m.HasProperty("_UnlitColor")) m.SetColor("_UnlitColor", c);
                }
                PeriDrivePlugin.Logr?.LogInfo($"Покрас: слой {layerIdx + 1} -> {c}");
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("ApplyPaint: " + e.Message); }
        }

        void Shift()
        {
            if (Input.GetKeyDown(KeyCode.UpArrow)) gear = Mathf.Min(gear + 1, GearRatios.Length);
            if (Input.GetKeyDown(KeyCode.DownArrow)) gear = Mathf.Max(gear - 1, 0);
            for (int i = 1; i <= 8; i++)
                if (i <= GearRatios.Length && Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha0 + i))) gear = i;
            gear = Mathf.Clamp(gear, 0, GearRatios.Length);
        }

        // физика

        void FixedUpdate()
        {
            if (rb == null || wheels == null || wheels.Length == 0) return;
            try
            {
                float dt = Time.fixedDeltaTime;

                ignoreTimer += dt;
                if (ignoreTimer > 1f) { ignoreTimer = 0f; IgnoreInvisibleBlockers(); }
                float throttle = 0f, steerInput = 0f;
                bool brakeKey = false, handbrake = parked;   // на стоянке - ручник
                if (driving)
                {
                    if (Input.GetKey(KeyCode.W)) throttle = 1f;
                    if (Input.GetKey(KeyCode.S)) throttle = -0.6f;
                    brakeKey = Input.GetKey(KeyCode.S);
                    handbrake = Input.GetKey(KeyCode.Space);
                    if (Input.GetKey(KeyCode.A)) steerInput -= 1f;
                    if (Input.GetKey(KeyCode.D)) steerInput += 1f;
                    steerInput *= mirrorSign;   // зеркалка
                }

                float speed = Vector3.Dot(rb.velocity, transform.forward);
                float penetration = 0f;
                float steerLimit = SteerAngle * Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(Mathf.Abs(speed) / 30f));
                if (driving)
                    steerCurrent = Mathf.MoveTowards(steerCurrent, steerInput * steerLimit, SteerSpeed * dt);
                if (steerWheel != null)
                    steerWheel.localRotation = steerInit * Quaternion.Euler(0f, 0f, -steerCurrent * 3f);

                float ratio = GearRatios.Length > 0 ? GearRatios[Mathf.Clamp(gear - 1, 0, GearRatios.Length - 1)] : 1f;

                for (int i = 0; i < wheels.Length; i++)
                {
                    var w = wheels[i];
                    if (w == null) continue;
                    float radius = radii != null && i < radii.Length ? radii[i] : 0.35f;
                    bool front = IsFront(w.name);

                    Vector3 origin = w.position + Vector3.up * (radius * 0.6f);
                    float maxDist = radius * 1.6f + SuspHeight;
                    if (GroundHit(origin, maxDist + 0.1f, out RaycastHit hit))
                    {
                        float wheelBottom = w.position.y - radius;
                        float gap = wheelBottom - hit.point.y;          // >0 - колесо над землёй
                        float compression = Mathf.Clamp01(1f - gap / Mathf.Max(0.05f, SuspHeight));

                        float stiff = SuspStiffness * (1f + compression * 1.5f);
                        rb.AddForceAtPosition(Vector3.up * compression * stiff, w.position, ForceMode.Force);

                        if (gap < 0f) penetration = Mathf.Max(penetration, -gap);   // колесо под землёй

                        float upVel = Vector3.Dot(rb.GetPointVelocity(w.position), Vector3.up);
                        rb.AddForceAtPosition(Vector3.up * (-upVel * SuspDamping), w.position, ForceMode.Force);
                    }

                    Vector3 vel = rb.GetPointVelocity(w.position);
                    Vector3 side = w.right;
                    float sideVel = Vector3.Dot(vel, side);
                    float grip = front ? GripFront : GripRear;
                    if (driving && handbrake && !front) grip *= 0.15f;
                    rb.AddForceAtPosition(-side * sideVel * rb.mass * (1.6f + 3.5f * grip), w.position, ForceMode.Force);

                    bool driven = Drive == 2 || (Drive == 0 && front) || (Drive == 1 && !front);
                    if (driving && driven && !handbrake && Mathf.Abs(throttle) > 0.01f)
                    {
                        float maxSpeedFactor = Mathf.Clamp01(1f - Mathf.Abs(speed) / 45f);
                        float power = throttle * EnginePower * ratio * maxSpeedFactor / Mathf.Max(1f, wheels.Length);
                        rb.AddForceAtPosition(transform.forward * power, w.position, ForceMode.Force);
                    }

                    if (driving && brakeKey && throttle <= 0.01f)
                    {
                        float share = front ? (1f - BrakeBias) : BrakeBias;
                        Vector3 fwdVel = Vector3.Dot(vel, transform.forward) * transform.forward;
                        rb.AddForceAtPosition(-fwdVel * rb.mass * 0.4f * share, w.position, ForceMode.Force);
                    }
                    if (driving && handbrake && !front)
                    {
                        Vector3 fwdVel = Vector3.Dot(vel, transform.forward) * transform.forward;
                        float hb = Mathf.Abs(speed) < 3f ? 2.5f : 0.35f;
                        rb.AddForceAtPosition(-fwdVel * rb.mass * hb, w.position, ForceMode.Force);
                    }
                    if (!driving && parked)
                    {
                        Vector3 fwdVel = Vector3.Dot(vel, transform.forward) * transform.forward;
                        rb.AddForceAtPosition(-fwdVel * rb.mass * 3.5f, w.position, ForceMode.Force);
                    }

                    if (origLocal != null && i < origLocal.Length)
                    {
                        bool locked = handbrake && !front;
                        if (!locked)
                            spin[i] += speed / Mathf.Max(0.05f, radius) * Mathf.Rad2Deg * dt;

                        var rot = origLocal[i] * Quaternion.Euler(spin[i], 0f, 0f);
                        if (front) rot = Quaternion.Euler(0f, steerCurrent, 0f) * rot;
                        w.localRotation = rot;
                    }
                }



                if (penetration > 0.01f)
                {
                    rb.MovePosition(rb.position + Vector3.up * Mathf.Min(penetration * 0.9f, 0.5f));
                    Vector3 up = Vector3.Dot(rb.velocity, Vector3.up) * Vector3.up;
                    if (Vector3.Dot(up, Vector3.up) < 0f) rb.velocity -= up;
                    if (penetration > 0.15f && Mathf.Abs(speed) < 2f)
                    {
                        stuckTimer = 0f;
                        rb.AddForce(Vector3.up * rb.mass * 4f, ForceMode.Impulse);
                    }
                }

                UpdateEngineSound(speed);

                float spd = Mathf.Abs(Vector3.Dot(rb.velocity, transform.forward));
                if (spd > 1f)
                    rb.AddForce(-transform.up * spd * spd * 0.25f, ForceMode.Force);
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("Vehicle.FixedUpdate: " + e.Message); }
        }

        bool GroundHit(Vector3 origin, float dist, out RaycastHit best)
        {
            best = default;
            bool found = false;
            float bestDist = float.MaxValue;
            var hits = Physics.RaycastAll(origin, Vector3.down, dist, rayMask, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.collider == null) continue;
                if (h.collider.transform.IsChildOf(transform)) continue;
                if (IsInvisible(h.collider)) continue;    // невидимые блокеры не держат машину
                if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
            }
            return found;
        }
        static readonly Dictionary<Collider, bool> invisCache = new Dictionary<Collider, bool>();

        static bool IsInvisible(Collider c)
        {
            if (c == null) return true;
            if (invisCache.TryGetValue(c, out bool v)) return v;
            bool inv = false;
            try { inv = c.GetComponentInParent<Renderer>() == null; } catch { }
            invisCache[c] = inv;
            return inv;
        }

        static bool IsFront(string n)
        {
            if (string.IsNullOrEmpty(n)) return true;
            return n.ToUpperInvariant().Contains("_F");
        }

        void LoadStats()
        {
            if (statsLoaded) return;
            statsLoaded = true;
            try
            {
                string path = FindStats(name);
                if (path == null) { PeriDrivePlugin.Logr?.LogInfo("carstats.txt не найден для '" + name + "', дефолт"); return; }

                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    float F() => float.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;

                    switch (k)
                    {
                        case "suspension_height": SuspHeight = Mathf.Clamp(F(), 0.05f, 2f); break;
                        case "suspension_stiffness": SuspStiffness = Mathf.Clamp(F(), 2000f, 300000f); stiffnessFromStats = true; break;
                        case "steer_angle": SteerAngle = Mathf.Clamp(F(), 5f, 70f); break;
                        case "steer_speed": SteerSpeed = Mathf.Clamp(F(), 20f, 600f); break;
                        case "engine_power": EnginePower = Mathf.Clamp(F(), 500f, 300000f); powerFromStats = true; break;
                        case "grip_f": case "grip_front": GripFront = Mathf.Clamp01(F()); break;
                        case "grip_r": case "grip_rear": GripRear = Mathf.Clamp01(F()); break;
                        case "brake_bias": BrakeBias = Mathf.Clamp01(F()); break;
                        case "drivetrain":
                            {
                                var s = v.ToLowerInvariant();
                                Drive = s.Contains("fwd") || s.Contains("перед") ? 0
                                      : s.Contains("rwd") || s.Contains("зад") ? 1 : 2;
                                break;
                            }
                        case "gears":
                            {
                                var list = new List<float>();
                                foreach (var p in v.Split(',', ' ', ';'))
                                    if (float.TryParse(p.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && f > 0f)
                                        list.Add(f);
                                if (list.Count > 0) GearRatios = list.ToArray();
                                break;
                            }
                    }
                }
                PeriDrivePlugin.Logr?.LogInfo($"PeriDrive stats '{name}': susp={SuspHeight}/{SuspStiffness} steer={SteerAngle}/{SteerSpeed} " +
                                              $"power={EnginePower} gripF={GripFront} gripR={GripRear} bias={BrakeBias} drive={Drive} gears={GearRatios.Length}");
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("carstats: " + e.Message); }
        }

        static string FindStats(string modelName)
        {
            try
            {
                string root = PeriDrivePlugin.ModelsRoot;
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
                string key = (modelName ?? "").Trim().ToLowerInvariant();

                foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                {
                    string p = Path.Combine(dir, "carstats.txt");
                    if (!File.Exists(p)) continue;
                    string folder = Path.GetFileName(dir).ToLowerInvariant();
                    if (folder == key) return p;

                    string info = Path.Combine(dir, "info.txt");
                    if (File.Exists(info))
                    {
                        foreach (var line in File.ReadAllLines(info))
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0) continue;
                            if (line.Substring(0, eq).Trim().ToLowerInvariant() == "name")
                            {
                                if (line.Substring(eq + 1).Trim().ToLowerInvariant() == key) return p;
                                break;
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
