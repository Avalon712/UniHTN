using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UniHTN.Editor
{
    /// <summary>
    /// 覆盖 Domain / Task / Sensor 在 Project 窗口中的默认 SO 图标。
    /// Project 窗口使用脚本上的 MonoImporter 图标；Inspector 再用 SetIconForObject。
    /// </summary>
    [InitializeOnLoad]
    public static class UniHtnAssetIcons
    {
        private static string _iconFolder;
        private static bool _iconsImported;
        private static Texture2D _domain;
        private static Texture2D _compound;
        private static Texture2D _primitive;
        private static Texture2D _method;
        private static Texture2D _sensor;
        private static Texture2D _stats;

        static UniHtnAssetIcons()
        {
            EditorApplication.delayCall += ApplyAllDomainIcons;
            EditorApplication.projectChanged += ApplyAllDomainIcons;
        }

        public static Texture2D DomainIcon => Load(ref _domain, "Domain.png");
        public static Texture2D CompoundIcon => Load(ref _compound, "CompoundTask.png");
        public static Texture2D PrimitiveIcon => Load(ref _primitive, "PrimitiveTask.png");
        public static Texture2D MethodIcon => Load(ref _method, "Method.png");
        public static Texture2D SensorIcon => Load(ref _sensor, "Sensor.png");
        public static Texture2D StatsIcon => Load(ref _stats, "Stats.png");

        public static void ApplyIcon(Object asset)
        {
            if (asset == null)
            {
                return;
            }

            Texture2D icon = GetIconFor(asset);
            if (icon != null)
            {
                EditorGUIUtility.SetIconForObject(asset, icon);
            }
        }

        public static void ApplyIconsAtPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
            {
                return;
            }

            Object[] all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (all == null)
            {
                return;
            }

            for (int i = 0; i < all.Length; i++)
            {
                ApplyIcon(all[i]);
            }
        }

        public static Texture2D GetIconFor(Object asset)
        {
            if (asset is Domain) return DomainIcon;
            if (asset is CompoundTask) return CompoundIcon;
            if (asset is PrimitiveTask) return PrimitiveIcon;
            if (asset is Sensor) return SensorIcon;
            return null;
        }

        /// <summary>
        /// 用本文件 MonoScript 的资源路径推导 Editor/Icon。
        /// Package / UPM / 直接放进 Assets 都能用。
        /// </summary>
        private static string GetIconFolder()
        {
            if (_iconFolder != null)
            {
                return _iconFolder;
            }

            string scriptPath = FindOwnScriptPath();
            if (string.IsNullOrEmpty(scriptPath))
            {
                _iconFolder = string.Empty;
                return _iconFolder;
            }

            string editorFolder = Path.GetDirectoryName(scriptPath)?.Replace('\\', '/');
            _iconFolder = string.IsNullOrEmpty(editorFolder) ? string.Empty : editorFolder + "/Icon";
            return _iconFolder;
        }

        private static string FindOwnScriptPath()
        {
            string[] guids = AssetDatabase.FindAssets("UniHtnAssetIcons t:MonoScript");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                if (!path.EndsWith("/UniHtnAssetIcons.cs", System.StringComparison.OrdinalIgnoreCase)
                    && !path.EndsWith("\\UniHtnAssetIcons.cs", System.StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script != null && script.GetClass() == typeof(UniHtnAssetIcons))
                {
                    return path;
                }

                // GetClass 对 static class 可能为 null，文件名已足够唯一时直接采用
                if (script != null)
                {
                    return path;
                }
            }

            return null;
        }

        private static void ApplyAllDomainIcons()
        {
            EnsureIconsImported();
            _ = DomainIcon;
            _ = CompoundIcon;
            _ = PrimitiveIcon;
            _ = MethodIcon;
            _ = SensorIcon;

            SetScriptIcon(typeof(Domain), DomainIcon);
            SetScriptIcon(typeof(CompoundTask), CompoundIcon);

            List<Type> primitives = DomainAssetService.GetConcretePrimitiveTaskTypes();
            for (int i = 0; i < primitives.Count; i++)
            {
                SetScriptIcon(primitives[i], PrimitiveIcon);
            }

            List<Type> sensors = DomainAssetService.GetConcreteSensorTypes();
            for (int i = 0; i < sensors.Count; i++)
            {
                SetScriptIcon(sensors[i], SensorIcon);
            }

            string[] domains = AssetDatabase.FindAssets("t:Domain");
            for (int i = 0; i < domains.Length; i++)
            {
                ApplyIconsAtPath(AssetDatabase.GUIDToAssetPath(domains[i]));
            }
        }

        /// <summary>Project 窗口的 SO 图标来自脚本，不看 SetIconForObject。</summary>
        private static void SetScriptIcon(Type type, Texture2D icon)
        {
            if (type == null || icon == null)
            {
                return;
            }

            MonoScript script = FindScript(type);
            if (script == null)
            {
                return;
            }

            string path = AssetDatabase.GetAssetPath(script);
            if (AssetImporter.GetAtPath(path) is not MonoImporter importer)
            {
                return;
            }

            string want = AssetDatabase.GetAssetPath(icon);
            Texture2D current = importer.GetIcon();
            string have = current != null ? AssetDatabase.GetAssetPath(current) : null;
            if (string.Equals(have, want, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            importer.SetIcon(icon);
            importer.SaveAndReimport();
        }

        private static MonoScript FindScript(Type type)
        {
            string[] guids = AssetDatabase.FindAssets(type.Name + " t:MonoScript");
            for (int i = 0; i < guids.Length; i++)
            {
                MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (script != null && script.GetClass() == type)
                {
                    return script;
                }
            }

            return null;
        }

        private static void EnsureIconsImported()
        {
            if (_iconsImported)
            {
                return;
            }

            _iconsImported = true;
            string folder = GetIconFolder();
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            AssetDatabase.ImportAsset(folder, ImportAssetOptions.ImportRecursive);
            _domain = null;
            _compound = null;
            _primitive = null;
            _method = null;
            _sensor = null;
        }

        private static Texture2D Load(ref Texture2D cache, string fileName)
        {
            if (cache != null)
            {
                return cache;
            }

            string folder = GetIconFolder();
            if (string.IsNullOrEmpty(folder))
            {
                return null;
            }

            cache = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/" + fileName);
            return cache;
        }

        private sealed class Postprocessor : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(
                string[] importedAssets,
                string[] deletedAssets,
                string[] movedAssets,
                string[] movedFromAssetPaths)
            {
                if (importedAssets != null)
                {
                    for (int i = 0; i < importedAssets.Length; i++)
                    {
                        TryApply(importedAssets[i]);
                    }
                }

                if (movedAssets != null)
                {
                    for (int i = 0; i < movedAssets.Length; i++)
                    {
                        TryApply(movedAssets[i]);
                    }
                }
            }

            private static void TryApply(string path)
            {
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                if (AssetDatabase.LoadMainAssetAtPath(path) is Domain
                    || AssetDatabase.LoadAssetAtPath<Domain>(path) != null)
                {
                    Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
                    if (all == null)
                    {
                        return;
                    }

                    for (int i = 0; i < all.Length; i++)
                    {
                        ApplyIcon(all[i]);
                    }
                }
            }
        }
    }
}
