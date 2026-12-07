using System.Collections.Generic;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 解析 packed WorldKey → 显示名 / 类型，供 Condition / WorldKey 抽屉与 Inspector 使用。
    /// 持有对 <see cref="WorldKeyEditor.Instance"/> 的加载门面；仅在首次或 Invalidate 后 Load。
    /// </summary>
    public static class WorldKeyLookup
    {
        private static bool _dirty = true;

        public static WorldKeyEditor Editor
        {
            get
            {
                EnsureLoaded();
                return WorldKeyEditor.Instance;
            }
        }

        public static void Invalidate()
        {
            _dirty = true;
        }

        public static void EnsureLoaded(bool force = false)
        {
            if (force || _dirty)
            {
                WorldKeyEditor.Instance.Load();
                _dirty = false;
            }
        }

        public static bool TryResolve(uint packed, out string displayName, out EDataType dataType)
        {
            EnsureLoaded();
            packed &= 0xFFFFFFu;
            int tagId = WorldKeyEditor.UnpackTag(packed);
            int index = WorldKeyEditor.UnpackIndex(packed);
            dataType = WorldKeyEditor.UnpackType(packed);

            WorldKeyEditor editor = WorldKeyEditor.Instance;
            TagDefinition tag = editor.FindTagById(tagId);
            if (tag == null)
            {
                displayName = $"(无效 WorldKey 0x{packed:X6})";
                return false;
            }

            KeyDefinition[] keys = tag.keys ?? System.Array.Empty<KeyDefinition>();
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i].index == index)
                {
                    dataType = keys[i].DataType;
                    displayName = $"{tag.name}.{keys[i].name}";
                    return true;
                }
            }

            // Tag 存在但该 index 未定义 Key
            displayName = keys.Length == 0
                ? $"({tag.name} 下无 WorldKey)"
                : $"({tag.name} 缺少 index={index})";
            return false;
        }

        /// <summary>packed WorldKey 是否对应已定义的 Tag.Key。</summary>
        public static bool IsDefined(uint packed)
        {
            return TryResolve(packed, out _, out _);
        }

        public static string GetDisplayName(uint packed)
        {
            TryResolve(packed, out string name, out _);
            return name;
        }

        public readonly struct WorldKeyOption
        {
            public readonly uint Packed;
            public readonly string DisplayName;
            public readonly string TagName;
            public readonly string KeyName;
            public readonly EDataType DataType;

            /// <summary>供 EditorGUI.Popup / GenericMenu 使用的层级路径：Tag/Key。</summary>
            public string MenuPath => string.IsNullOrEmpty(TagName) ? KeyName : $"{TagName}/{KeyName}";

            public WorldKeyOption(uint packed, string tagName, string keyName, EDataType dataType)
            {
                Packed = packed;
                TagName = tagName ?? string.Empty;
                KeyName = keyName ?? string.Empty;
                DisplayName = string.IsNullOrEmpty(TagName) ? KeyName : $"{TagName}.{KeyName}";
                DataType = dataType;
            }
        }

        public static List<WorldKeyOption> GetAllOptions()
        {
            EnsureLoaded();
            var list = new List<WorldKeyOption>();
            IReadOnlyList<TagDefinition> tags = WorldKeyEditor.Instance.Tags;
            for (int t = 0; t < tags.Count; t++)
            {
                TagDefinition tag = tags[t];
                KeyDefinition[] keys = tag.keys ?? System.Array.Empty<KeyDefinition>();
                for (int k = 0; k < keys.Length; k++)
                {
                    KeyDefinition key = keys[k];
                    uint packed = WorldKeyEditor.Pack(tag.id, key.index, key.DataType);
                    list.Add(new WorldKeyOption(packed, tag.name, key.name, key.DataType));
                }
            }

            return list;
        }
    }
}
