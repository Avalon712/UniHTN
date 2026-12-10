using System.Collections.Generic;
using UniHTN.Attributes;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Condition 列表绘制。Unity 对 List&lt;T&gt; 常忽略 Attribute PropertyDrawer，
    /// 因此同时提供 <see cref="DrawLayout"/> 供 Inspector 直接调用。
    /// </summary>
    [CustomPropertyDrawer(typeof(ListConditionAttribute))]
    public sealed class ListConditionDrawer : PropertyDrawer
    {
        private const float RowPad = 4f;
        private static readonly Dictionary<string, ReorderableList> Lists = new Dictionary<string, ReorderableList>();

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property == null || !property.isArray)
            {
                return EditorGUI.GetPropertyHeight(property, label, true);
            }

            return GetHeight(property);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property == null || !property.isArray)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            Draw(position, property);
        }

        public static float GetHeight(SerializedProperty listProperty, bool lockWorldKey = false)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                return EditorGUIUtility.singleLineHeight;
            }

            return GetOrCreateList(listProperty, lockWorldKey).GetHeight();
        }

        public static void DrawLayout(SerializedProperty listProperty, bool lockWorldKey = false)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                return;
            }

            ReorderableList list = GetOrCreateList(listProperty, lockWorldKey);
            Rect rect = EditorGUILayout.GetControlRect(false, list.GetHeight());
            list.DoList(rect);
        }

        public static void Draw(Rect position, SerializedProperty listProperty, bool lockWorldKey = false)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                return;
            }

            GetOrCreateList(listProperty, lockWorldKey).DoList(position);
        }

        private static string CacheKey(SerializedProperty property, bool lockWorldKey)
        {
            Object target = property.serializedObject != null ? property.serializedObject.targetObject : null;
            int id = target != null ? target.GetInstanceID() : 0;
            return id + ":" + property.propertyPath + (lockWorldKey ? ":lock" : "");
        }

        private static ReorderableList GetOrCreateList(SerializedProperty property, bool lockWorldKey)
        {
            string key = CacheKey(property, lockWorldKey);

            if (Lists.TryGetValue(key, out ReorderableList existing) && existing != null)
            {
                existing.serializedProperty = property;
                return existing;
            }

            bool locked = lockWorldKey;
            ReorderableList list = null;
            list = new ReorderableList(property.serializedObject, property, true, true, !locked, !locked)
            {
                drawHeaderCallback = rect =>
                {
                    string title = list.serializedProperty != null
                        ? list.serializedProperty.displayName
                        : "Preconditions";
                    EditorGUI.LabelField(rect, title);
                },
                elementHeight = EditorGUIUtility.singleLineHeight + RowPad,
                drawElementCallback = (rect, index, active, focused) =>
                {
                    SerializedProperty listProp = list.serializedProperty;
                    if (listProp == null || !listProp.isArray || index < 0 || index >= listProp.arraySize)
                    {
                        return;
                    }

                    rect.y += 1f;
                    rect.height = EditorGUIUtility.singleLineHeight;
                    DrawConditionRow(rect, listProp.GetArrayElementAtIndex(index), listProp, index, locked);
                },
                onAddCallback = l =>
                {
                    if (locked)
                    {
                        return;
                    }

                    SerializedProperty listProp = l.serializedProperty;
                    if (listProp == null || !listProp.isArray)
                    {
                        return;
                    }

                    List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
                    if (options.Count == 0)
                    {
                        EditorUtility.DisplayDialog("Condition", "没有可用的 WorldKey。", "确定");
                        return;
                    }

                    WorldKeyLookup.WorldKeyOption pick = FindFirstUnused(listProp, options);
                    if (pick.DisplayName == null)
                    {
                        EditorUtility.DisplayDialog("Condition", "当前列表中已包含全部 WorldKey，同一 WorldKey 只能出现一次。", "确定");
                        return;
                    }

                    listProp.arraySize++;
                    listProp.GetArrayElementAtIndex(listProp.arraySize - 1).ulongValue =
                        Condition.Pack(pick.Packed, EOperator.Equal, DefaultRaw(pick.DataType));
                    listProp.serializedObject.ApplyModifiedProperties();
                }
            };

            Lists[key] = list;
            return list;
        }

        private static WorldKeyLookup.WorldKeyOption FindFirstUnused(
            SerializedProperty listProp,
            List<WorldKeyLookup.WorldKeyOption> options,
            int ignoreIndex = -1)
        {
            var used = new HashSet<uint>();
            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (i == ignoreIndex)
                {
                    continue;
                }

                Condition c = listProp.GetArrayElementAtIndex(i).ulongValue;
                uint key = c.WorldKey & 0xFFFFFFu;
                if (WorldKeyLookup.IsDefined(key))
                {
                    used.Add(key);
                }
            }

            for (int i = 0; i < options.Count; i++)
            {
                if (!used.Contains(options[i].Packed & 0xFFFFFFu))
                {
                    return options[i];
                }
            }

            return default;
        }

        private static void DrawConditionRow(
            Rect rect,
            SerializedProperty element,
            SerializedProperty listProp,
            int index,
            bool lockWorldKey)
        {
            Condition condition = element.ulongValue;
            uint worldKey = condition.WorldKey & 0xFFFFFFu;
            EOperator op = condition.Operator;
            int raw = (int)condition.RawData;

            List<WorldKeyLookup.WorldKeyOption> allOptions = WorldKeyLookup.GetAllOptions();

            // 当前引用的 WorldKey 已不存在（例如 Tag 下没有 Key）→ 自动改到第一个可用项
            if (!lockWorldKey && allOptions.Count > 0 && !WorldKeyLookup.IsDefined(worldKey))
            {
                WorldKeyLookup.WorldKeyOption fix = FindFirstUnused(listProp, allOptions, index);
                if (fix.DisplayName != null)
                {
                    worldKey = fix.Packed & 0xFFFFFFu;
                    raw = DefaultRaw(fix.DataType);
                    element.ulongValue = Condition.Pack(worldKey, op, raw);
                    element.serializedObject.ApplyModifiedProperties();
                    EditorUtility.SetDirty(element.serializedObject.targetObject);
                }
            }

            const float typeW = 58f;
            const float opW = 44f;
            const float gap = 2f;
            float w = rect.width;
            float keyW = Mathf.Max(60f, w - typeW - opW - w * 0.28f - gap * 3f);
            float dataW = w - keyW - typeW - opW - gap * 3f;
            Rect keyRect = new Rect(rect.x, rect.y, keyW, rect.height);
            Rect typeRect = new Rect(keyRect.xMax + gap, rect.y, typeW, rect.height);
            Rect opRect = new Rect(typeRect.xMax + gap, rect.y, opW, rect.height);
            Rect dataRect = new Rect(opRect.xMax + gap, rect.y, dataW, rect.height);

            bool changed = false;
            EDataType dataType;

            if (lockWorldKey)
            {
                WorldKeyLookup.TryResolve(worldKey, out _, out dataType);
                EditorGUI.BeginDisabledGroup(true);
                EditorGUI.DropdownButton(keyRect, new GUIContent(WorldKeyLookup.GetDisplayName(worldKey)), FocusType.Passive);
                EditorGUI.EndDisabledGroup();
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                uint nextKey = DrawWorldKeyPopup(keyRect, listProp, index, worldKey, allOptions, out dataType);
                if (EditorGUI.EndChangeCheck())
                {
                    worldKey = nextKey;
                    raw = DefaultRaw(dataType);
                    changed = true;
                }
            }

            EditorGUI.BeginDisabledGroup(true);
            EditorGUI.EnumPopup(typeRect, dataType);
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginChangeCheck();
            EOperator nextOp = DrawOperatorPopup(opRect, dataType, op);
            if (EditorGUI.EndChangeCheck() || nextOp != op)
            {
                op = nextOp;
                changed = true;
            }

            EditorGUI.BeginChangeCheck();
            raw = DrawTypedValue(dataRect, dataType, raw);
            if (EditorGUI.EndChangeCheck())
            {
                changed = true;
            }

            if (!changed)
            {
                return;
            }

            element.ulongValue = Condition.Pack(worldKey, op, raw);
            element.serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(element.serializedObject.targetObject);
        }

        private static uint DrawWorldKeyPopup(
            Rect rect,
            SerializedProperty listProp,
            int index,
            uint current,
            List<WorldKeyLookup.WorldKeyOption> options,
            out EDataType selectedType)
        {
            var used = new HashSet<uint>();
            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (i == index)
                {
                    continue;
                }

                Condition c = listProp.GetArrayElementAtIndex(i).ulongValue;
                used.Add(c.WorldKey & 0xFFFFFFu);
            }

            Object target = listProp.serializedObject != null ? listProp.serializedObject.targetObject : null;
            int id = target != null ? target.GetInstanceID() : 0;
            string stableKey = id + ":" + listProp.propertyPath + ":" + index;
            return WorldKeyPopupGUI.Draw(rect, stableKey, current, options, used, out selectedType);
        }

        private static readonly EOperator[] NumericOperators =
        {
            EOperator.Equal,
            EOperator.NotEqual,
            EOperator.Less,
            EOperator.LessOrEqual,
            EOperator.Greater,
            EOperator.GreaterOrEqual
        };

        private static readonly string[] NumericOperatorSymbols =
        {
            "==",
            "!=",
            "<",
            "<=",
            ">",
            ">="
        };

        private static readonly EOperator[] BoolOperators =
        {
            EOperator.Equal,
            EOperator.NotEqual
        };

        private static readonly string[] BoolOperatorSymbols =
        {
            "==",
            "!="
        };

        private static void GetOperatorsForType(
            EDataType dataType,
            out EOperator[] values,
            out string[] symbols)
        {
            if (dataType == EDataType.Bool)
            {
                values = BoolOperators;
                symbols = BoolOperatorSymbols;
                return;
            }

            values = NumericOperators;
            symbols = NumericOperatorSymbols;
        }

        private static EOperator ClampOperator(EDataType dataType, EOperator op)
        {
            GetOperatorsForType(dataType, out EOperator[] values, out _);
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] == op)
                {
                    return op;
                }
            }

            return EOperator.Equal;
        }

        private static EOperator DrawOperatorPopup(Rect rect, EDataType dataType, EOperator current)
        {
            GetOperatorsForType(dataType, out EOperator[] values, out string[] symbols);
            current = ClampOperator(dataType, current);

            int selected = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] == current)
                {
                    selected = i;
                    break;
                }
            }

            int next = EditorGUI.Popup(rect, selected, symbols);
            next = Mathf.Clamp(next, 0, values.Length - 1);
            return values[next];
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
                    float v = System.BitConverter.Int32BitsToSingle(raw);
                    v = EditorGUI.FloatField(rect, v);
                    return System.BitConverter.SingleToInt32Bits(v);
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

        private static int DefaultRaw(EDataType type)
        {
            return type == EDataType.Bool ? 1 : 0;
        }

        public static void DrawReadonlyLayout(IReadOnlyList<ulong> values)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Preconditions", EditorStyles.boldLabel);
            if (values == null || values.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
                return;
            }

            for (int i = 0; i < values.Count; i++)
            {
                Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                DrawReadonlyConditionRow(rect, values[i]);
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawReadonlyConditionRow(Rect rect, ulong packed)
        {
            Condition condition = packed;
            uint worldKey = condition.WorldKey & 0xFFFFFFu;
            WorldKeyLookup.TryResolve(worldKey, out _, out EDataType dataType);
            const float typeW = 58f;
            const float opW = 44f;
            const float gap = 2f;
            float keyW = Mathf.Max(60f, rect.width - typeW - opW - rect.width * 0.28f - gap * 3f);
            float dataW = rect.width - keyW - typeW - opW - gap * 3f;
            var keyRect = new Rect(rect.x, rect.y, keyW, rect.height);
            var typeRect = new Rect(keyRect.xMax + gap, rect.y, typeW, rect.height);
            var opRect = new Rect(typeRect.xMax + gap, rect.y, opW, rect.height);
            var dataRect = new Rect(opRect.xMax + gap, rect.y, Mathf.Max(24f, dataW), rect.height);
            IgnorePointer(rect);
            EditorGUI.DropdownButton(keyRect, new GUIContent(WorldKeyLookup.GetDisplayName(worldKey)), FocusType.Passive);
            EditorGUI.EnumPopup(typeRect, dataType);
            DrawOperatorPopup(opRect, dataType, condition.Operator);
            DrawTypedValue(dataRect, dataType, (int)condition.RawData);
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
}
