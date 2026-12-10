using System;
using System.Collections.Generic;
using UniHTN.Attributes;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// PrimitiveTask.effects 列表绘制：WorldKey 显示名、按数据类型限制 EffectType、除法/取模禁止 0。
    /// </summary>
    public static class EffectListDrawer
    {
        private static readonly Dictionary<string, ReorderableList> Lists = new Dictionary<string, ReorderableList>();

        public static float GetHeight(SerializedProperty listProperty)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                return EditorGUIUtility.singleLineHeight;
            }

            return GetOrCreateList(listProperty).GetHeight();
        }

        public static void DrawLayout(SerializedProperty listProperty)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                return;
            }

            GetOrCreateList(listProperty).DoLayoutList();
        }

        public static void Draw(Rect position, SerializedProperty listProperty)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                EditorGUI.PropertyField(position, listProperty, true);
                return;
            }

            GetOrCreateList(listProperty).DoList(position);
        }

        internal static string FormatBrief(Effect effect)
        {
            string keyName = WorldKeyLookup.GetDisplayName(effect.WorldKey & 0xFFFFFFu);
            if (keyName.Contains('.'))
            {
                int dot = keyName.LastIndexOf('.');
                keyName = keyName.Substring(dot + 1);
            }

            WorldKeyLookup.TryResolve(effect.WorldKey, out _, out EDataType dataType);
            string value = FormatRaw(dataType, effect.Raw);

            switch (effect.Type)
            {
                case EEffectType.Custom:
                    return $"{keyName} (Custom) {value}";
                case EEffectType.Add:
                    return $"{keyName} +{value}";
                case EEffectType.Subtract:
                    return $"{keyName} -{value}";
                case EEffectType.Multiply:
                    return $"{keyName} *{value}";
                case EEffectType.Divide:
                    return $"{keyName} /{value}";
                case EEffectType.Modulo:
                    return $"{keyName} %{value}";
                case EEffectType.Invert:
                    return $"{keyName} !";
                case EEffectType.Set:
                    return $"{keyName} {value}";
                case EEffectType.Unsatisfy:
                    return $"{keyName} unsatisfy";
                default:
                    return keyName;
            }
        }

        public static EEffectType[] AllowedTypes(EDataType dataType)
        {
            switch (dataType)
            {
                case EDataType.Bool:
                    return new[]
                    {
                        EEffectType.Custom,
                        EEffectType.Set,
                        EEffectType.Invert,
                        EEffectType.Unsatisfy
                    };
                default:
                    return new[]
                    {
                        EEffectType.Custom,
                        EEffectType.Add,
                        EEffectType.Subtract,
                        EEffectType.Multiply,
                        EEffectType.Divide,
                        EEffectType.Modulo,
                        EEffectType.Set,
                        EEffectType.Unsatisfy
                    };
            }
        }

        private static string CacheKey(SerializedProperty property)
        {
            UnityEngine.Object target = property.serializedObject != null ? property.serializedObject.targetObject : null;
            int id = target != null ? target.GetInstanceID() : 0;
            return id + ":" + property.propertyPath;
        }

        private static ReorderableList GetOrCreateList(SerializedProperty property)
        {
            string key = CacheKey(property);
            if (Lists.TryGetValue(key, out ReorderableList existing) && existing != null)
            {
                existing.serializedProperty = property;
                return existing;
            }

            ReorderableList list = null;
            list = new ReorderableList(property.serializedObject, property, true, true, true, true)
            {
                drawHeaderCallback = rect => EditorGUI.LabelField(rect, "Effects"),
                elementHeight = EditorGUIUtility.singleLineHeight + 4f,
                drawElementCallback = (rect, index, active, focused) =>
                {
                    SerializedProperty listProp = list.serializedProperty;
                    if (listProp == null || index < 0 || index >= listProp.arraySize)
                    {
                        return;
                    }

                    rect.y += 2f;
                    rect.height = EditorGUIUtility.singleLineHeight;
                    DrawEffectRow(rect, listProp.GetArrayElementAtIndex(index), listProp, index);
                },
                onAddCallback = l =>
                {
                    SerializedProperty listProp = l.serializedProperty;
                    List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
                    listProp.arraySize++;
                    SerializedProperty created = listProp.GetArrayElementAtIndex(listProp.arraySize - 1);
                    uint packed = options.Count > 0 ? options[0].Packed & 0xFFFFFFu : 0u;
                    created.ulongValue = Effect.Pack(packed, EEffectType.Set, 0);
                    listProp.serializedObject.ApplyModifiedProperties();
                }
            };

            Lists[key] = list;
            return list;
        }

        private static void DrawEffectRow(Rect rect, SerializedProperty element, SerializedProperty listProp, int index)
        {
            Effect packed = element.ulongValue;
            uint worldKey = packed.WorldKey & 0xFFFFFFu;
            EEffectType type = packed.Type;
            int raw = packed.Raw;

            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            UnityEngine.Object target = listProp.serializedObject.targetObject;
            int id = target != null ? target.GetInstanceID() : 0;
            string stableKey = id + ":" + listProp.propertyPath + ":" + index;

            const float typeW = 78f;
            const float gap = 2f;
            float valueW = Mathf.Max(48f, rect.width * 0.22f);
            float keyW = Mathf.Max(70f, rect.width - typeW - valueW - gap * 2f);
            Rect keyRect = new Rect(rect.x, rect.y, keyW, rect.height);
            Rect typeRect = new Rect(keyRect.xMax + gap, rect.y, typeW, rect.height);
            Rect valueRect = new Rect(typeRect.xMax + gap, rect.y, valueW, rect.height);

            EditorGUI.BeginChangeCheck();
            uint nextKey = WorldKeyPopupGUI.Draw(keyRect, stableKey, worldKey, options, null, out EDataType dataType);
            if (EditorGUI.EndChangeCheck())
            {
                worldKey = nextKey;
                raw = DefaultRaw(dataType);
                type = ClampType(type, dataType);
                element.ulongValue = Effect.Pack(worldKey, type, raw);
                listProp.serializedObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(listProp.serializedObject.targetObject);
            }
            else if (!WorldKeyLookup.TryResolve(worldKey, out _, out dataType))
            {
                dataType = EDataType.Int;
            }

            EEffectType[] allowed = AllowedTypes(dataType);
            type = ClampType(type, dataType);
            int selected = 0;
            var labels = new string[allowed.Length];
            for (int i = 0; i < allowed.Length; i++)
            {
                labels[i] = allowed[i].ToString();
                if (allowed[i] == type)
                {
                    selected = i;
                }
            }

            EditorGUI.BeginChangeCheck();
            int next = EditorGUI.Popup(typeRect, selected, labels);
            if (EditorGUI.EndChangeCheck())
            {
                type = allowed[Mathf.Clamp(next, 0, allowed.Length - 1)];
                if ((type == EEffectType.Divide || type == EEffectType.Modulo) && IsZeroOperand(dataType, raw))
                {
                    raw = DefaultNonZero(dataType);
                }

                element.ulongValue = Effect.Pack(worldKey, type, raw);
                listProp.serializedObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(listProp.serializedObject.targetObject);
            }

            // Custom 仍可编辑 effect 值，供动作自定义逻辑读取；Invert/Unsatisfy 不需要操作数
            bool needsValue = type != EEffectType.Invert && type != EEffectType.Unsatisfy;
            if (needsValue)
            {
                EditorGUI.BeginChangeCheck();
                int nextRaw = DrawTypedValue(valueRect, dataType, raw);
                if (EditorGUI.EndChangeCheck())
                {
                    if ((type == EEffectType.Divide || type == EEffectType.Modulo) && IsZeroOperand(dataType, nextRaw))
                    {
                        nextRaw = DefaultNonZero(dataType);
                    }

                    raw = nextRaw;
                    element.ulongValue = Effect.Pack(worldKey, type, raw);
                    listProp.serializedObject.ApplyModifiedProperties();
                    EditorUtility.SetDirty(listProp.serializedObject.targetObject);
                }
            }
            else
            {
                EditorGUI.LabelField(valueRect, "—");
            }
        }

        private static EEffectType ClampType(EEffectType type, EDataType dataType)
        {
            EEffectType[] allowed = AllowedTypes(dataType);
            for (int i = 0; i < allowed.Length; i++)
            {
                if (allowed[i] == type)
                {
                    return type;
                }
            }

            return allowed[0];
        }

        private static bool IsZeroOperand(EDataType dataType, int raw)
        {
            switch (dataType)
            {
                case EDataType.Float:
                    return Mathf.Approximately(BitConverter.Int32BitsToSingle(raw), 0f);
                case EDataType.Bool:
                    return (raw & 0xFF) == 0;
                default:
                    return raw == 0;
            }
        }

        private static int DefaultNonZero(EDataType dataType)
        {
            return dataType == EDataType.Float
                ? BitConverter.SingleToInt32Bits(1f)
                : 1;
        }

        private static int DefaultRaw(EDataType dataType)
        {
            return dataType == EDataType.Bool ? 1 : 0;
        }

        private static string FormatRaw(EDataType dataType, int raw)
        {
            switch (dataType)
            {
                case EDataType.Bool:
                    return (raw & 0xFF) != 0 ? "true" : "false";
                case EDataType.Float:
                    return BitConverter.Int32BitsToSingle(raw).ToString("G");
                case EDataType.UInt:
                    return ((uint)raw).ToString();
                case EDataType.Short:
                    return ((short)raw).ToString();
                case EDataType.UShort:
                    return ((ushort)raw).ToString();
                case EDataType.Byte:
                    return ((byte)raw).ToString();
                default:
                    return raw.ToString();
            }
        }

        private static int DrawTypedValue(Rect rect, EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                {
                    bool v = (raw & 0xFF) != 0;
                    v = EditorGUI.Toggle(rect, v);
                    return v ? 1 : 0;
                }
                case EDataType.Float:
                {
                    float v = BitConverter.Int32BitsToSingle(raw);
                    v = EditorGUI.FloatField(rect, v);
                    return BitConverter.SingleToInt32Bits(v);
                }
                case EDataType.UInt:
                {
                    long v = (uint)raw;
                    v = EditorGUI.LongField(rect, v);
                    return (int)(uint)Mathf.Clamp(v, uint.MinValue, uint.MaxValue);
                }
                case EDataType.Short:
                {
                    int v = (short)raw;
                    v = EditorGUI.IntField(rect, v);
                    return (short)Mathf.Clamp(v, short.MinValue, short.MaxValue);
                }
                case EDataType.UShort:
                {
                    int v = (ushort)raw;
                    v = EditorGUI.IntField(rect, v);
                    return (ushort)Mathf.Clamp(v, ushort.MinValue, ushort.MaxValue);
                }
                case EDataType.Byte:
                {
                    int v = (byte)raw;
                    v = EditorGUI.IntField(rect, v);
                    return (byte)Mathf.Clamp(v, byte.MinValue, byte.MaxValue);
                }
                default:
                    return EditorGUI.IntField(rect, raw);
            }
        }

        public static void DrawReadonlyLayout(IReadOnlyList<ulong> values)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Effects", EditorStyles.boldLabel);
            if (values == null || values.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
                return;
            }

            for (int i = 0; i < values.Count; i++)
            {
                Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                DrawReadonlyEffectRow(rect, values[i]);
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawReadonlyEffectRow(Rect rect, ulong packedValue)
        {
            Effect packed = packedValue;
            uint worldKey = packed.WorldKey & 0xFFFFFFu;
            EEffectType type = packed.Type;
            int raw = packed.Raw;
            if (!WorldKeyLookup.TryResolve(worldKey, out _, out EDataType dataType))
            {
                dataType = EDataType.Int;
            }

            const float typeW = 78f;
            const float gap = 2f;
            float valueW = Mathf.Max(48f, rect.width * 0.22f);
            float keyW = Mathf.Max(70f, rect.width - typeW - valueW - gap * 2f);
            var keyRect = new Rect(rect.x, rect.y, keyW, rect.height);
            var typeRect = new Rect(keyRect.xMax + gap, rect.y, typeW, rect.height);
            var valueRect = new Rect(typeRect.xMax + gap, rect.y, valueW, rect.height);
            IgnorePointer(rect);
            EditorGUI.DropdownButton(keyRect, new GUIContent(WorldKeyLookup.GetDisplayName(worldKey)), FocusType.Passive);
            EEffectType[] allowed = AllowedTypes(dataType);
            type = ClampType(type, dataType);
            var labels = new string[allowed.Length];
            int selected = 0;
            for (int i = 0; i < allowed.Length; i++)
            {
                labels[i] = allowed[i].ToString();
                if (allowed[i] == type)
                {
                    selected = i;
                }
            }

            EditorGUI.Popup(typeRect, selected, labels);
            if (type == EEffectType.Invert || type == EEffectType.Unsatisfy)
            {
                EditorGUI.LabelField(valueRect, "-");
            }
            else
            {
                DrawTypedValue(valueRect, dataType, raw);
            }
        }

        private static void IgnorePointer(Rect rect)
        {
            Event current = Event.current;
            if (current.type == EventType.MouseDown && rect.Contains(current.mousePosition))
            {
                current.Use();
            }
        }
    }

    [CustomPropertyDrawer(typeof(ListEffectAttribute))]
    public sealed class EffectPropertyDrawer : PropertyDrawer
    {
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property == null || !property.isArray)
            {
                return EditorGUI.GetPropertyHeight(property, label, true);
            }

            return EffectListDrawer.GetHeight(property);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property == null || !property.isArray)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            EffectListDrawer.Draw(position, property);
        }
    }
}
