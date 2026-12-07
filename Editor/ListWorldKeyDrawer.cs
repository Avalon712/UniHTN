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
                    DrawWorldKeyPopup(rect, element);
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
                        EditorUtility.DisplayDialog("WorldKey", "没有可用的 WorldKey，请先在 World Keys Generator 中定义。", "确定");
                        return;
                    }

                    listProp.arraySize++;
                    listProp.GetArrayElementAtIndex(listProp.arraySize - 1).uintValue = options[0].Packed;
                    listProp.serializedObject.ApplyModifiedProperties();
                }
            };

            Lists[key] = list;
            return list;
        }

        public static void DrawWorldKeyPopup(Rect rect, SerializedProperty uintProp)
        {
            WorldKeyPopupGUI.DrawProperty(rect, uintProp);
        }
    }
}
