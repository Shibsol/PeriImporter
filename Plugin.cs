using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace PeriImporter
{
    [BepInPlugin(Guid, "PeriImporter", "1.0.0")]
    public class PeriImporterPlugin : BasePlugin
    {
        public const string Guid = "shibsol.periimporter";

        public static PeriImporterPlugin Instance;
        public static ManualLogSource Logr;
        public static string Root;
        public static string ModelsRoot;

        public static ConfigEntry<float> DefaultScale;
        public static ConfigEntry<bool> SpawnItemInfo;
        public static ConfigEntry<string> ToggleKey;
        public static ConfigEntry<string> LangEntry;
        public static ConfigEntry<float> MassScale;
        public static ConfigEntry<bool> AlphaClipBlend;
        public static ConfigEntry<bool> DebugMaterials;
        public static ConfigEntry<bool> MirrorX;

        public override void Load()
        {
            Instance = this;
            Logr = Log;

            // dll лежит в BepInEx/plugins/PeriImporter/ImportP.dll
            try { Root = Path.GetDirectoryName(typeof(PeriImporterPlugin).Assembly.Location); }
            catch { Root = Path.Combine(BepInEx.Paths.PluginPath, "PeriImporter"); }
            if (string.IsNullOrEmpty(Root)) Root = Path.Combine(BepInEx.Paths.PluginPath, "PeriImporter");

            ModelsRoot = Path.Combine(Root, "Models");
            try { Directory.CreateDirectory(ModelsRoot); } catch { }

            DefaultScale = Config.Bind("General", "Scale", 1f, "Масштаб спавна (1 = как в модели)");
            SpawnItemInfo = Config.Bind("General", "AddItemInfo", true, "Вешать ItemInfo/Interaction, чтобы предмет можно было взять в инвентарь");
            ToggleKey = Config.Bind("General", "ToggleKey", "Keypad0", "Клавиша открытия меню (KeyCode)");
            LangEntry = Config.Bind("General", "Lang", "ru", "Язык меню: ru / en");
            MassScale = Config.Bind("General", "MassScale", 1f, "Множитель веса спавна (1 = по объёму модели)");
            AlphaClipBlend = Config.Bind("General", "AlphaClipBlend", true, "Alpha Clip (MASK): мягкая альфа = прозрачность, жёсткая = вырез");
            DebugMaterials = null;

            MirrorX = Config.Bind("General", "MirrorX", true, "Зеркалить модель по X (импорт приходит отражённым)");


            try
            {
                ClassInjector.RegisterTypeInIl2Cpp<ImporterUI>();
                AddComponent<ImporterUI>();
                Log.LogInfo("UI-компонент создан.");
            }
            catch (Exception e)
            {
                Log.LogError("Не удалось создать UI: " + e);
            }

            Log.LogInfo("PeriImporter загружен. Папка моделей: " + ModelsRoot);
        }
    }
}
