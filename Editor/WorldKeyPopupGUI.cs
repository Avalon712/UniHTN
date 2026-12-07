using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// WorldKey 下拉：按 Tag 作为一级菜单，Key 为二级项。
    /// </summary>
    public static class WorldKeyPopupGUI
    {
        private static string _pendingKey;
        private static uint _pendingPacked;
        private static bool _hasPending;

        public static uint Draw(
            Rect rect,
            string stableKey,
            uint current,
            List<WorldKeyLookup.WorldKeyOption> options,
            HashSet<uint> blockedKeys,
            out EDataType dataType)
        {
            dataType = EDataType.Bool;
            current &= 0xFFFFFFu;

            if (_hasPending && _pendingKey == stableKey)
            {
                _hasPending = false;
                current = _pendingPacked & 0xFFFFFFu;
                GUI.changed = true;
            }

            if (options == null || options.Count == 0)
            {
                EditorGUI.Popup(rect, 0, new[] { "(无 WorldKey)" });
                return current;
            }

            var visible = new List<WorldKeyLookup.WorldKeyOption>(options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                WorldKeyLookup.WorldKeyOption opt = options[i];
                uint packed = opt.Packed & 0xFFFFFFu;
                if (blockedKeys != null && blockedKeys.Contains(packed) && packed != current)
                {
                    continue;
                }

                visible.Add(opt);
            }

            if (visible.Count == 0)
            {
                EditorGUI.Popup(rect, 0, new[] { "(无可用 WorldKey)" });
                return current;
            }

            string buttonLabel = WorldKeyLookup.GetDisplayName(current);
            if (!WorldKeyLookup.IsDefined(current))
            {
                buttonLabel = visible[0].DisplayName;
                current = visible[0].Packed & 0xFFFFFFu;
            }

            for (int i = 0; i < visible.Count; i++)
            {
                if ((visible[i].Packed & 0xFFFFFFu) == current)
                {
                    dataType = visible[i].DataType;
                    buttonLabel = visible[i].DisplayName;
                    break;
                }
            }

            if (EditorGUI.DropdownButton(rect, new GUIContent(buttonLabel), FocusType.Keyboard))
            {
                string capturedKey = stableKey;
                var menu = new GenericMenu();
                for (int i = 0; i < visible.Count; i++)
                {
                    WorldKeyLookup.WorldKeyOption opt = visible[i];
                    uint packed = opt.Packed & 0xFFFFFFu;
                    bool on = packed == current;
                    menu.AddItem(new GUIContent(opt.MenuPath), on, () =>
                    {
                        _pendingKey = capturedKey;
                        _pendingPacked = packed;
                        _hasPending = true;
                        if (EditorWindow.focusedWindow != null)
                        {
                            EditorWindow.focusedWindow.Repaint();
                        }
                    });
                }

                menu.DropDown(rect);
            }

            return current;
        }

        public static void DrawProperty(Rect rect, SerializedProperty uintProp)
        {
            if (uintProp == null)
            {
                return;
            }

            string key = uintProp.serializedObject != null && uintProp.serializedObject.targetObject != null
                ? uintProp.serializedObject.targetObject.GetInstanceID() + ":" + uintProp.propertyPath
                : uintProp.propertyPath;

            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            EditorGUI.BeginChangeCheck();
            uint next = Draw(rect, key, uintProp.uintValue, options, null, out _);
            if (EditorGUI.EndChangeCheck())
            {
                uintProp.uintValue = next;
            }
        }
    }
}
