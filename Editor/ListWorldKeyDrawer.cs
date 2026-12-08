using System.Collections.Generic;
using UniHTN.Attributes;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UniHTN.Editor
{
    [CustomPropertyDrawer(typeof(ListWorldKeyAttribute))]
    public sealed class ListWorldKeyDrawer : PropertyDrawer
    {
        private const float TypeWidth = 58f;
        private const float Gap = 2f;
        private static readonly Dictionary<string, ReorderableList> Lists = new Dictionary<string, ReorderableList>();

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            if (property == null || !property.isArray)
            {
                return EditorGUI.GetPropertyHeight(property, label, true);
            }

            return GetOrCreateList(property).GetHeight();
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property == null || !property.isArray)
            {
                EditorGUI.PropertyField(position, property, label, true);
                return;
            }

            GetOrCreateList(property).DoList(position);
        }

        public static void DrawLayout(SerializedProperty listProperty)
        {
            if (listProperty == null || !listProperty.isArray)
            {
                return;
            }

            ReorderableList list = GetOrCreateList(listProperty);
            Rect rect = EditorGUILayout.GetControlRect(false, list.GetHeight());
            list.DoList(rect);
        }

        private static string CacheKey(SerializedProperty property)
        {
            Object target = property.serializedObject != null ? property.serializedObject.targetObject : null;
            int id = target != null ? target.GetInstanceID() : 0;
            return id + ":" + property.propertyPath;
        }

        private static ReorderableList GetOrCreateList(SerializedProperty property)
        {
            SerializedProperty bound = property.Copy();
            string key = CacheKey(property);

            if (Lists.TryGetValue(key, out ReorderableList existing) && existing != null)
            {
                existing.serializedProperty = bound;
                return existing;
            }

            ReorderableList list = null;
            list = new ReorderableList(property.serializedObject, bound, true, true, true, true)
            {
                drawHeaderCallback = rect =>
                {
                    string title = list.serializedProperty != null
                        ? list.serializedProperty.displayName
                        : "WorldKeys";
                    EditorGUI.LabelField(rect, title + " (WorldKey)");
                },
                elementHeight = EditorGUIUtility.singleLineHeight + 4f,
                drawElementCallback = (rect, index, active, focused) =>
                {
                    SerializedProperty listProp = list.serializedProperty;
                    if (listProp == null || !listProp.isArray || index < 0 || index >= listProp.arraySize)
                    {
                        return;
                    }

                    SerializedProperty element = listProp.GetArrayElementAtIndex(index);
                    rect.y += 2f;
                    rect.height = EditorGUIUtility.singleLineHeight;
                    DrawWorldKeyRow(rect, listProp, element, index);
                },
                onAddCallback = l =>
                {
                    SerializedProperty listProp = l.serializedProperty;
                    if (listProp == null || !listProp.isArray)
                    {
                        return;
                    }

                    List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
                    if (options.Count == 0)
                    {
                        EditorUtility.DisplayDialog(
                            "WorldKey",
                            "没有可用的 WorldKey，请先在 World Keys Generator 中定义。",
                            "确定");
                        return;
                    }

                    WorldKeyLookup.WorldKeyOption pick = FindFirstUnused(listProp, options);
                    if (pick.DisplayName == null)
                    {
                        EditorUtility.DisplayDialog(
                            "WorldKey",
                            "当前列表中已包含全部 WorldKey，同一 WorldKey 只能出现一次。",
                            "确定");
                        return;
                    }

                    listProp.arraySize++;
                    listProp.GetArrayElementAtIndex(listProp.arraySize - 1).uintValue = pick.Packed & 0xFFFFFFu;
                    listProp.serializedObject.ApplyModifiedProperties();
                }
            };

            Lists[key] = list;
            return list;
        }

        private static void DrawWorldKeyRow(
            Rect rect,
            SerializedProperty listProp,
            SerializedProperty element,
            int index)
        {
            uint current = element.uintValue & 0xFFFFFFu;
            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();

            // 无效引用 → 自动改到第一个未占用项
            if (options.Count > 0 && !WorldKeyLookup.IsDefined(current))
            {
                WorldKeyLookup.WorldKeyOption fix = FindFirstUnused(listProp, options, index);
                if (fix.DisplayName != null)
                {
                    current = fix.Packed & 0xFFFFFFu;
                    element.uintValue = current;
                    element.serializedObject.ApplyModifiedProperties();
                    EditorUtility.SetDirty(element.serializedObject.targetObject);
                }
            }

            float keyW = Mathf.Max(70f, rect.width - TypeWidth - Gap);
            Rect keyRect = new Rect(rect.x, rect.y, keyW, rect.height);
            Rect typeRect = new Rect(keyRect.xMax + Gap, rect.y, TypeWidth, rect.height);

            HashSet<uint> used = CollectUsedKeys(listProp, index);
            Object target = listProp.serializedObject != null ? listProp.serializedObject.targetObject : null;
            int id = target != null ? target.GetInstanceID() : 0;
            string stableKey = id + ":" + listProp.propertyPath + ":" + index;

            EditorGUI.BeginChangeCheck();
            uint next = WorldKeyPopupGUI.Draw(keyRect, stableKey, current, options, used, out EDataType dataType);
            if (EditorGUI.EndChangeCheck())
            {
                element.uintValue = next & 0xFFFFFFu;
                element.serializedObject.ApplyModifiedProperties();
                EditorUtility.SetDirty(element.serializedObject.targetObject);
            }
            else if (!WorldKeyLookup.TryResolve(current, out _, out dataType))
            {
                dataType = EDataType.Int;
            }

            EditorGUI.BeginDisabledGroup(true);
            EditorGUI.EnumPopup(typeRect, dataType);
            EditorGUI.EndDisabledGroup();
        }

        private static HashSet<uint> CollectUsedKeys(SerializedProperty listProp, int excludeIndex)
        {
            var used = new HashSet<uint>();
            if (listProp == null || !listProp.isArray)
            {
                return used;
            }

            for (int i = 0; i < listProp.arraySize; i++)
            {
                if (i == excludeIndex)
                {
                    continue;
                }

                used.Add(listProp.GetArrayElementAtIndex(i).uintValue & 0xFFFFFFu);
            }

            return used;
        }

        private static WorldKeyLookup.WorldKeyOption FindFirstUnused(
            SerializedProperty listProp,
            List<WorldKeyLookup.WorldKeyOption> options,
            int excludeIndex = -1)
        {
            HashSet<uint> used = CollectUsedKeys(listProp, excludeIndex);
            for (int i = 0; i < options.Count; i++)
            {
                uint packed = options[i].Packed & 0xFFFFFFu;
                if (!used.Contains(packed))
                {
                    return options[i];
                }
            }

            return default;
        }

        public static void DrawWorldKeyPopup(Rect rect, SerializedProperty uintProp)
        {
            WorldKeyPopupGUI.DrawProperty(rect, uintProp);
        }
    }
}
