using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 覆盖 Domain / Task / Sensor 在 Project 窗口中的默认 SO 图标。
    /// 图标目录相对本脚本定位（同级 Icon/），不依赖 Package 路径写法。
    /// </summary>
    [InitializeOnLoad]
    public static class UniHtnAssetIcons
    {
        private static string _iconFolder;
        private static Texture2D _domain;
        private static Texture2D _compound;
        private static Texture2D _primitive;
        private static Texture2D _method;
        private static Texture2D _sensor;

        static UniHtnAssetIcons()
        {
            EditorApplication.projectWindowItemOnGUI += OnProjectWindowItemGui;
            EditorApplication.delayCall += Warmup;
        }

        public static Texture2D DomainIcon => Load(ref _domain, "Domain.png");
        public static Texture2D CompoundIcon => Load(ref _compound, "CompoundTask.png");
        public static Texture2D PrimitiveIcon => Load(ref _primitive, "PrimitiveTask.png");
        public static Texture2D MethodIcon => Load(ref _method, "Method.png");
        public static Texture2D SensorIcon => Load(ref _sensor, "Sensor.png");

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

        private static void Warmup()
        {
            _ = DomainIcon;
            _ = CompoundIcon;
            _ = PrimitiveIcon;
            _ = MethodIcon;
            _ = SensorIcon;

            string[] domains = AssetDatabase.FindAssets("t:Domain");
            for (int i = 0; i < domains.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(domains[i]);
                Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
                for (int j = 0; j < all.Length; j++)
                {
                    ApplyIcon(all[j]);
                }
            }
        }

        private static void OnProjectWindowItemGui(string guid, Rect selectionRect)
        {
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            Object main = AssetDatabase.LoadMainAssetAtPath(path);
            Texture2D icon = GetIconFor(main);
            if (icon == null)
            {
                return;
            }

            Rect iconRect = selectionRect.height > 20f
                ? new Rect(selectionRect.x, selectionRect.y, selectionRect.height, selectionRect.height)
                : new Rect(selectionRect.x, selectionRect.y, 16f, 16f);

            GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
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
    }
}
