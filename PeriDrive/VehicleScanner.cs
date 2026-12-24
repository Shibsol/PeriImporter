using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PeriDrive
{
    public class VehicleScanner : MonoBehaviour
    {
        public VehicleScanner(IntPtr ptr) : base(ptr) { }

        int frame;
        static readonly string[] WheelNames = { "WHEEL_FL", "WHEEL_FR", "WHEEL_RL", "WHEEL_RR" };

        void Update()
        {
            try
            {
                if (++frame % 60 != 0) return;
                ScanAll();
            }
            catch (Exception e) { PeriDrivePlugin.Logr?.LogWarning("Scanner: " + e.Message); }
        }

        void ScanAll()
        {
            var all = Object.FindObjectsOfType<Transform>();
            if (all == null) return;

            var roots = new Dictionary<Transform, List<Transform>>();
            foreach (var tr in all)
            {
                if (tr == null) continue;
                string n = tr.name;
                if (n == null) continue;
                bool isWheel = false;
                foreach (var w in WheelNames)
                    if (n.StartsWith(w, StringComparison.OrdinalIgnoreCase)) { isWheel = true; break; }
                if (!isWheel && (n.StartsWith("RRL", StringComparison.OrdinalIgnoreCase) || n.StartsWith("RRR", StringComparison.OrdinalIgnoreCase)))
                    isWheel = true;
                if (!isWheel) continue;

                var root = tr.parent;
                int guard = 0;
                while (root != null && guard++ < 16)
                {
                    if (root.GetComponent<Rigidbody>() != null) break;
                    root = root.parent;
                }
                if (root == null) continue;

                if (!roots.TryGetValue(root, out var list)) { list = new List<Transform>(); roots[root] = list; }
                list.Add(tr);
            }

            foreach (var kv in roots)
            {
                var root = kv.Key;
                if (root == null) continue;
                if (root.GetComponent<Vehicle>() != null) continue;
                if (kv.Value.Count < 2) continue;

                try
                {
                    var v = root.gameObject.AddComponent<Vehicle>();
                    v.Setup(kv.Value.ToArray());
                    PeriDrivePlugin.Logr?.LogInfo($"PeriDrive: машина '{root.name}' с {kv.Value.Count} колёсами");
                }
                catch (Exception e) { PeriDrivePlugin.Logr?.LogError("Vehicle attach: " + e); }
            }
        }
    }
}
