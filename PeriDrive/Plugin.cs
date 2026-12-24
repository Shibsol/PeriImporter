using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace PeriDrive
{
    [BepInPlugin(Guid, "PeriDrive", "1.0.0")]
    public class PeriDrivePlugin : BasePlugin
    {
        public const string Guid = "shibsol.peridrive";

        public static PeriDrivePlugin Instance;
        public static ManualLogSource Logr;
        public static string ModelsRoot;

        public override void Load()
        {
            Instance = this;
            Logr = Log;

            string root = "";
            try { root = Path.GetDirectoryName(typeof(PeriDrivePlugin).Assembly.Location); } catch { }
            if (string.IsNullOrEmpty(root)) root = Path.Combine(Paths.PluginPath, "PeriImporter");
            ModelsRoot = Path.Combine(root, "Models");

            try
            {
                ClassInjector.RegisterTypeInIl2Cpp<VehicleScanner>();
                ClassInjector.RegisterTypeInIl2Cpp<Vehicle>();
                ClassInjector.RegisterTypeInIl2Cpp<PaintUI>();
                AddComponent<VehicleScanner>();
                AddComponent<PaintUI>();
                Log.LogInfo("PeriDrive загружен. Ждём машины с колёсами WHEEL_* в " + ModelsRoot);
            }
            catch (Exception e)
            {
                Log.LogError("PeriDrive: " + e);
            }
        }
    }
}
