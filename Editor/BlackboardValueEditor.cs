using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Blackboard value 的自定义显示。继承后声明关注的 <see cref="valueType"/>，
    /// 在 <see cref="OnDrawBlackvalue"/> 里按给定宽度绘制，并写出占用高度。
    /// 只匹配声明的类型本身。同一类型有多个 Editor 时，调试窗口显示下拉框。
    /// 绘制时用 <see cref="TakeRect"/> 占位，保证每次事件占用的高度一致。
    /// </summary>
    public abstract class BlackboardValueEditor
    {
        public abstract Type valueType { get; }

        public virtual string displayName => GetType().Name;

        public abstract void OnDrawBlackvalue(float width, object value, out float height);

        /// <summary>
        /// 在当前布局里占一块区域，宽度不超过 <paramref name="width"/>。
        /// </summary>
        protected static Rect TakeRect(float width, float height)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
            float limit = Mathf.Max(1f, width);
            if (rect.width > limit)
            {
                rect.width = limit;
            }

            return rect;
        }

        internal virtual bool Builtin => false;
    }

    internal sealed class BlackboardViewState
    {
        private readonly Dictionary<string, bool> _expanded = new Dictionary<string, bool>();
        private readonly Dictionary<string, string> _editorIds = new Dictionary<string, string>();

        public bool Expanded(string key)
        {
            return !_expanded.TryGetValue(key, out bool expanded) || expanded;
        }

        public void SetExpanded(string key, bool expanded)
        {
            _expanded[key] = expanded;
        }

        public string EditorId(string key)
        {
            return _editorIds.TryGetValue(key, out string id) ? id : null;
        }

        public void SetEditorId(string key, string id)
        {
            _editorIds[key] = id;
        }
    }

    internal static class BlackboardValueGUI
    {
        private static readonly List<KeyValuePair<string, object>> Entries = new List<KeyValuePair<string, object>>();
        private static readonly List<BlackboardValueEditor> Candidates = new List<BlackboardValueEditor>();

        public static void Draw(Blackboard blackboard, BlackboardViewState state, float width)
        {
            Entries.Clear();
            try
            {
                foreach (KeyValuePair<string, object> pair in blackboard)
                {
                    Entries.Add(pair);
                }
            }
            catch (InvalidOperationException)
            {
                EditorGUILayout.HelpBox("Blackboard changed while drawing.", MessageType.Warning);
                return;
            }

            Entries.Sort(CompareEntries);
            for (int i = 0; i < Entries.Count; i++)
            {
                DrawEntry(blackboard, Entries[i].Key, Entries[i].Value, state, width);
                GUILayout.Space(2f);
            }
        }

        private static void DrawEntry(Blackboard blackboard, string key, object value, BlackboardViewState state, float width)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            bool expanded = EditorGUILayout.Foldout(state.Expanded(key), key, true);
            state.SetExpanded(key, expanded);
            if (!expanded)
            {
                EditorGUILayout.EndVertical();
                return;
            }

            EditorGUI.indentLevel++;
            try
            {
                if (value is null)
                {
                    EditorGUILayout.LabelField("null", EditorStyles.miniLabel);
                }
                else
                {
                    BlackboardValueEditorCache.Collect(value.GetType(), Candidates);
                    BlackboardValueEditor editor = null;
                    if (Candidates.Count > 1)
                    {
                        int selected = IndexOf(state.EditorId(key));
                        int next = EditorGUILayout.Popup(selected, Labels());
                        if (next != selected)
                        {
                            state.SetEditorId(key, Id(Candidates[next]));
                        }

                        editor = Candidates[next];
                    }
                    else if (Candidates.Count == 1)
                    {
                        editor = Candidates[0];
                    }

                    if (editor != null && !editor.Builtin)
                    {
                        DrawEditor(editor, width, value);
                    }
                    else if (BlackboardValueDraw.EditLayout(width, value, out object edited))
                    {
                        blackboard.SetRef(key, edited);
                    }
                }
            }
            finally
            {
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        private static void DrawEditor(BlackboardValueEditor editor, float width, object value)
        {
            try
            {
                editor.OnDrawBlackvalue(width, value, out _);
            }
            catch (Exception exception)
            {
                EditorGUILayout.HelpBox(editor.GetType().Name + ": " + exception.Message, MessageType.Error);
            }
        }

        private static int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return 0;
            }

            for (int i = 0; i < Candidates.Count; i++)
            {
                if (Id(Candidates[i]) == id)
                {
                    return i;
                }
            }

            return 0;
        }

        private static string[] Labels()
        {
            var labels = new string[Candidates.Count];
            for (int i = 0; i < Candidates.Count; i++)
            {
                string name = Candidates[i].displayName;
                if (string.IsNullOrEmpty(name))
                {
                    name = Candidates[i].GetType().Name;
                }

                int same = 0;
                for (int j = 0; j < Candidates.Count; j++)
                {
                    if (Candidates[j].displayName == name)
                    {
                        same++;
                    }
                }

                labels[i] = same > 1 ? Candidates[i].GetType().Name : name;
            }

            return labels;
        }

        private static string Id(BlackboardValueEditor editor)
        {
            return editor.GetType().FullName + "|" + editor.valueType.FullName;
        }

        private static int CompareEntries(KeyValuePair<string, object> left, KeyValuePair<string, object> right)
        {
            return string.CompareOrdinal(left.Key, right.Key);
        }
    }

    internal static class BlackboardValueDraw
    {
        public static void Draw(Rect rect, object value)
        {
            using (new EditorGUI.DisabledScope(true))
            {
                Control(rect, value);
            }
        }

        public static bool EditLayout(float width, object value, out object edited)
        {
            edited = value;
            if (value == null)
            {
                EditorGUILayout.LabelField("null", EditorStyles.miniLabel);
                return false;
            }

            Rect rect = GUILayoutUtility.GetRect(1f, EditorGUIUtility.singleLineHeight, GUILayout.ExpandWidth(true));
            float limit = Mathf.Max(1f, width);
            if (rect.width > limit)
            {
                rect.width = limit;
            }

            EditorGUI.BeginChangeCheck();
            edited = Control(rect, value);
            return EditorGUI.EndChangeCheck();
        }

        private static object Control(Rect rect, object value)
        {
            switch (value)
            {
                case bool boolean:
                    return EditorGUI.Toggle(rect, boolean);
                case char character:
                {
                    string text = EditorGUI.TextField(rect, character.ToString());
                    return string.IsNullOrEmpty(text) ? character : text[0];
                }
                case byte number:
                    return (byte)Mathf.Clamp(EditorGUI.IntField(rect, number), 0, byte.MaxValue);
                case sbyte number:
                    return (sbyte)Mathf.Clamp(EditorGUI.IntField(rect, number), sbyte.MinValue, sbyte.MaxValue);
                case short number:
                    return (short)Mathf.Clamp(EditorGUI.IntField(rect, number), short.MinValue, short.MaxValue);
                case ushort number:
                    return (ushort)Mathf.Clamp(EditorGUI.IntField(rect, number), 0, ushort.MaxValue);
                case int number:
                    return EditorGUI.IntField(rect, number);
                case uint number:
                {
                    long next = EditorGUI.LongField(rect, number);
                    if (next < 0) next = 0;
                    if (next > uint.MaxValue) next = uint.MaxValue;
                    return (uint)next;
                }
                case long number:
                    return EditorGUI.LongField(rect, number);
                case ulong number:
                {
                    string text = EditorGUI.TextField(rect, number.ToString());
                    return ulong.TryParse(text, out ulong parsed) ? parsed : number;
                }
                case float number:
                    return EditorGUI.FloatField(rect, number);
                case double number:
                    return EditorGUI.DoubleField(rect, number);
                case string text:
                    return EditorGUI.TextField(rect, text ?? string.Empty);
                case Enum enumValue:
                    return Attribute.IsDefined(enumValue.GetType(), typeof(FlagsAttribute), false)
                        ? EditorGUI.EnumFlagsField(rect, enumValue)
                        : EditorGUI.EnumPopup(rect, enumValue);
                case UnityEngine.Object unityObject:
                    return EditorGUI.ObjectField(rect, unityObject, value.GetType(), true);
                default:
                    EditorGUI.LabelField(rect, value != null ? value.ToString() : "null");
                    return value;
            }
        }
    }

    [InitializeOnLoad]
    internal static class BlackboardValueEditorCache
    {
        private static List<BlackboardValueEditor> _editors;
        private static readonly Dictionary<Type, BlackboardValueEditor> EnumEditors = new Dictionary<Type, BlackboardValueEditor>();

        static BlackboardValueEditorCache()
        {
            AssemblyReloadEvents.afterAssemblyReload += () =>
            {
                _editors = null;
                EnumEditors.Clear();
            };
        }

        public static void Collect(Type valueType, List<BlackboardValueEditor> results)
        {
            results.Clear();
            EnsureEditors();
            for (int i = 0; i < _editors.Count; i++)
            {
                BlackboardValueEditor editor = _editors[i];
                if (editor.valueType == valueType)
                {
                    results.Add(editor);
                }
            }

            if (valueType.IsEnum)
            {
                results.Add(EnumEditor(valueType));
            }

            results.Sort(CompareEditors);
        }

        private static void EnsureEditors()
        {
            if (_editors != null)
            {
                return;
            }

            _editors = new List<BlackboardValueEditor>();
            TypeCache.TypeCollection types = TypeCache.GetTypesDerivedFrom<BlackboardValueEditor>();
            for (int i = 0; i < types.Count; i++)
            {
                Type type = types[i];
                if (type.IsAbstract || type.ContainsGenericParameters)
                {
                    continue;
                }

                ConstructorInfo constructor = type.GetConstructor(Type.EmptyTypes);
                if (constructor == null || !constructor.IsPublic)
                {
                    continue;
                }

                try
                {
                    var editor = (BlackboardValueEditor)Activator.CreateInstance(type);
                    if (editor.valueType == null)
                    {
                        continue;
                    }

                    _editors.Add(editor);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"UniHTN skipped BlackboardValueEditor {type.FullName}: {exception.Message}");
                }
            }

            AddBuiltin(new BoolBlackboardValueEditor());
            AddBuiltin(new CharBlackboardValueEditor());
            AddBuiltin(new ByteBlackboardValueEditor());
            AddBuiltin(new SByteBlackboardValueEditor());
            AddBuiltin(new Int16BlackboardValueEditor());
            AddBuiltin(new UInt16BlackboardValueEditor());
            AddBuiltin(new Int32BlackboardValueEditor());
            AddBuiltin(new UInt32BlackboardValueEditor());
            AddBuiltin(new Int64BlackboardValueEditor());
            AddBuiltin(new UInt64BlackboardValueEditor());
            AddBuiltin(new FloatBlackboardValueEditor());
            AddBuiltin(new DoubleBlackboardValueEditor());
            AddBuiltin(new StringBlackboardValueEditor());
        }

        private static void AddBuiltin(BlackboardValueEditor editor)
        {
            for (int i = 0; i < _editors.Count; i++)
            {
                if (_editors[i].GetType() == editor.GetType())
                {
                    return;
                }
            }

            _editors.Add(editor);
        }

        private static BlackboardValueEditor EnumEditor(Type valueType)
        {
            if (!EnumEditors.TryGetValue(valueType, out BlackboardValueEditor editor))
            {
                editor = new EnumBlackboardValueEditor(valueType);
                EnumEditors.Add(valueType, editor);
            }

            return editor;
        }

        private static int CompareEditors(BlackboardValueEditor left, BlackboardValueEditor right)
        {
            int rank = Rank(left).CompareTo(Rank(right));
            if (rank != 0)
            {
                return rank;
            }

            int name = string.CompareOrdinal(left.displayName, right.displayName);
            if (name != 0)
            {
                return name;
            }

            return string.CompareOrdinal(left.GetType().FullName, right.GetType().FullName);
        }

        private static int Rank(BlackboardValueEditor editor)
        {
            return editor.Builtin ? 1 : 0;
        }
    }

    internal sealed class EnumBlackboardValueEditor : BlackboardValueEditor
    {
        private readonly Type _type;
        private readonly bool _flags;

        public EnumBlackboardValueEditor(Type type)
        {
            _type = type;
            _flags = Attribute.IsDefined(type, typeof(FlagsAttribute), false);
        }

        public override Type valueType => _type;

        public override string displayName => _flags ? "Flags" : "Enum";

        internal override bool Builtin => true;

        public override void OnDrawBlackvalue(float width, object value, out float height)
        {
            height = EditorGUIUtility.singleLineHeight;
            Rect rect = TakeRect(width, height);
            BlackboardValueDraw.Draw(rect, value);
        }
    }

    internal abstract class TypedBlackboardValueEditor<T> : BlackboardValueEditor
    {
        public sealed override Type valueType => typeof(T);

        internal override bool Builtin => true;

        public override string displayName => Keyword(typeof(T));

        public override void OnDrawBlackvalue(float width, object value, out float height)
        {
            height = EditorGUIUtility.singleLineHeight;
            Rect rect = TakeRect(width, height);
            BlackboardValueDraw.Draw(rect, value);
        }

        private static string Keyword(Type type)
        {
            if (type == typeof(bool)) return "bool";
            if (type == typeof(char)) return "char";
            if (type == typeof(byte)) return "byte";
            if (type == typeof(sbyte)) return "sbyte";
            if (type == typeof(short)) return "short";
            if (type == typeof(ushort)) return "ushort";
            if (type == typeof(int)) return "int";
            if (type == typeof(uint)) return "uint";
            if (type == typeof(long)) return "long";
            if (type == typeof(ulong)) return "ulong";
            if (type == typeof(float)) return "float";
            if (type == typeof(double)) return "double";
            if (type == typeof(string)) return "string";
            return type.Name;
        }
    }
}
