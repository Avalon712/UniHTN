using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 编辑器 UI / 工程级设置，存于 <c>HTN/EditorSettings.json</c>，不使用 EditorPrefs。
    /// </summary>
    public static class HtnEditorSettings
    {
        [Serializable]
        public sealed class Data
        {
            public string domainAssetRoot = "Assets/Resources";
            public string lastDomainPath = string.Empty;

            public bool inspectorVisible = true;
            public int taskTab;
            public int domainTab;
            public int leftPaneTab;
            public float domainRegionH = 160f;
            public float taskRegionH = 200f;
            public float sensorRegionH = 120f;
            public string graphBgColor = string.Empty;
            public bool validityAuto;

            public float floatingInspectorX = -1f;
            public float floatingInspectorY = -1f;
            public float floatingInspectorW = 340f;
            public float floatingInspectorH = 320f;
            public bool floatingInspectorCollapsed;

            public float simWorldH = 220f;
            public float simPlanH = 180f;

            public float worldKeysTagPaneWidth = 220f;
            public bool worldKeysAutoSave = true;
            public string worldKeysColumnWidthsV5 = string.Empty;

            /// <summary>尚无 EditorSettings.json 时为 true，教程窗口打开后清掉。</summary>
            public bool readmePending;

            public TagUiEntry[] worldKeyTagUi = Array.Empty<TagUiEntry>();
        }

        [Serializable]
        public sealed class TagUiEntry
        {
            public int tagId;
            public float height = 140f;
            public bool folded;
        }

        private static Data _data;
        private static bool _loaded;

        public static Data Current
        {
            get
            {
                EnsureLoaded();
                return _data;
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded && _data != null)
            {
                return;
            }

            _loaded = true;
            string path = HtnPaths.EditorSettingsJson;
            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path);
                    _data = JsonUtility.FromJson<Data>(json) ?? new Data();
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"UniHTN: 读取 EditorSettings 失败，使用默认值。\n{ex.Message}");
                    _data = new Data();
                }
            }
            else
            {
                _data = new Data { readmePending = true };
                TryMigrateFromEditorPrefs(_data);
                Save();
            }

            Normalize(_data);
        }

        public static void Save()
        {
            EnsureLoaded();
            Normalize(_data);
            try
            {
                string json = JsonUtility.ToJson(_data, true);
                File.WriteAllText(HtnPaths.EditorSettingsJson, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UniHTN: 写入 EditorSettings 失败。\n{ex.Message}");
            }
        }

        public static float GetTagRegionHeight(int tagId, float defaultHeight)
        {
            EnsureLoaded();
            if (_data.worldKeyTagUi != null)
            {
                for (int i = 0; i < _data.worldKeyTagUi.Length; i++)
                {
                    TagUiEntry e = _data.worldKeyTagUi[i];
                    if (e != null && e.tagId == tagId)
                    {
                        return e.height > 1f ? e.height : defaultHeight;
                    }
                }
            }

            return defaultHeight;
        }

        public static void SetTagRegionHeight(int tagId, float height)
        {
            EnsureLoaded();
            TagUiEntry entry = GetOrCreateTagUi(tagId);
            entry.height = height;
            Save();
        }

        public static bool GetTagFolded(int tagId, bool defaultValue)
        {
            EnsureLoaded();
            if (_data.worldKeyTagUi != null)
            {
                for (int i = 0; i < _data.worldKeyTagUi.Length; i++)
                {
                    TagUiEntry e = _data.worldKeyTagUi[i];
                    if (e != null && e.tagId == tagId)
                    {
                        return e.folded;
                    }
                }
            }

            return defaultValue;
        }

        public static void SetTagFolded(int tagId, bool folded)
        {
            EnsureLoaded();
            TagUiEntry entry = GetOrCreateTagUi(tagId);
            entry.folded = folded;
            Save();
        }

        private static TagUiEntry GetOrCreateTagUi(int tagId)
        {
            var list = new List<TagUiEntry>();
            if (_data.worldKeyTagUi != null)
            {
                for (int i = 0; i < _data.worldKeyTagUi.Length; i++)
                {
                    if (_data.worldKeyTagUi[i] != null)
                    {
                        list.Add(_data.worldKeyTagUi[i]);
                    }
                }
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].tagId == tagId)
                {
                    return list[i];
                }
            }

            var created = new TagUiEntry { tagId = tagId };
            list.Add(created);
            _data.worldKeyTagUi = list.ToArray();
            return created;
        }

        private static void Normalize(Data data)
        {
            if (data == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(data.domainAssetRoot))
            {
                data.domainAssetRoot = DomainAssetService.DefaultAssetRoot;
            }
            else
            {
                data.domainAssetRoot = data.domainAssetRoot.Replace('\\', '/').TrimEnd('/');
            }

            data.worldKeyTagUi ??= Array.Empty<TagUiEntry>();
            data.lastDomainPath ??= string.Empty;
            data.graphBgColor ??= string.Empty;
            data.worldKeysColumnWidthsV5 ??= string.Empty;
        }

        /// <summary>仅在尚无 EditorSettings.json 时，把旧 EditorPrefs 迁入一次并删除对应键。</summary>
        private static void TryMigrateFromEditorPrefs(Data data)
        {
#if UNITY_EDITOR
            try
            {
                data.domainAssetRoot = UnityEditor.EditorPrefs.GetString(
                    "UniHTN.Domain.AssetRoot", data.domainAssetRoot);
                data.lastDomainPath = UnityEditor.EditorPrefs.GetString(
                    "UniHTN.Domain.LastPath", data.lastDomainPath);
                data.inspectorVisible = UnityEditor.EditorPrefs.GetBool(
                    "UniHTN.Domain.Inspector.Visible", data.inspectorVisible);
                data.taskTab = UnityEditor.EditorPrefs.GetInt("UniHTN.Domain.TaskTab", data.taskTab);
                data.domainTab = UnityEditor.EditorPrefs.GetInt("UniHTN.Domain.DomainTab", data.domainTab);
                data.leftPaneTab = UnityEditor.EditorPrefs.GetInt(
                    "UniHTN.Domain.LeftPaneTab", data.leftPaneTab);
                data.domainRegionH = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Left.DomainH", data.domainRegionH);
                data.taskRegionH = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Left.TaskH", data.taskRegionH);
                data.sensorRegionH = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Left.SensorH", data.sensorRegionH);
                data.graphBgColor = UnityEditor.EditorPrefs.GetString(
                    "UniHTN.Domain.Graph.BgColor", data.graphBgColor);
                data.validityAuto = UnityEditor.EditorPrefs.GetBool(
                    "UniHTN.Domain.Validity.Auto", data.validityAuto);

                data.floatingInspectorX = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Inspector.X", data.floatingInspectorX);
                data.floatingInspectorY = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Inspector.Y", data.floatingInspectorY);
                data.floatingInspectorW = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Inspector.W", data.floatingInspectorW);
                data.floatingInspectorH = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Inspector.H", data.floatingInspectorH);
                data.floatingInspectorCollapsed = UnityEditor.EditorPrefs.GetBool(
                    "UniHTN.Domain.Inspector.Collapsed", data.floatingInspectorCollapsed);

                data.simWorldH = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Sim.WorldH", data.simWorldH);
                data.simPlanH = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.Domain.Sim.PlanH", data.simPlanH);

                data.worldKeysTagPaneWidth = UnityEditor.EditorPrefs.GetFloat(
                    "UniHTN.WorldKeys.TagPaneWidth", data.worldKeysTagPaneWidth);
                data.worldKeysAutoSave = UnityEditor.EditorPrefs.GetBool(
                    "UniHTN.WorldKeys.AutoSave", data.worldKeysAutoSave);
                UnityEditor.EditorPrefs.DeleteKey("UniHTN.WorldKeys.KeyColumnWidths.v4");

                string[] keys =
                {
                    "UniHTN.Domain.AssetRoot",
                    "UniHTN.Domain.LastPath",
                    "UniHTN.Domain.Inspector.Visible",
                    "UniHTN.Domain.TaskTab",
                    "UniHTN.Domain.DomainTab",
                    "UniHTN.Domain.LeftPaneTab",
                    "UniHTN.Domain.Left.DomainH",
                    "UniHTN.Domain.Left.TaskH",
                    "UniHTN.Domain.Left.SensorH",
                    "UniHTN.Domain.Graph.BgColor",
                    "UniHTN.Domain.Validity.Auto",
                    "UniHTN.Domain.Inspector.X",
                    "UniHTN.Domain.Inspector.Y",
                    "UniHTN.Domain.Inspector.W",
                    "UniHTN.Domain.Inspector.H",
                    "UniHTN.Domain.Inspector.Collapsed",
                    "UniHTN.Domain.Sim.WorldH",
                    "UniHTN.Domain.Sim.PlanH",
                    "UniHTN.WorldKeys.TagPaneWidth",
                    "UniHTN.WorldKeys.AutoSave",
                    "UniHTN.WorldKeys.KeyColumnWidths.v4"
                };

                for (int i = 0; i < keys.Length; i++)
                {
                    UnityEditor.EditorPrefs.DeleteKey(keys[i]);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"UniHTN: 从 EditorPrefs 迁移设置失败（可忽略）。\n{ex.Message}");
            }
#endif
        }
    }
}
