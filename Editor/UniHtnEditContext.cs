using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Domain Editor 内嵌 Inspector 允许编辑；Unity 默认 Inspector 保持只读。
    /// </summary>
    public static class UniHtnEditContext
    {
        private static int _allowDepth;

        public static bool AllowEdit => _allowDepth > 0;

        public static void BeginAllowEdit() => _allowDepth++;

        public static void EndAllowEdit() => _allowDepth = Mathf.Max(0, _allowDepth - 1);

        [InitializeOnLoadMethod]
        private static void ResetOnLoad()
        {
            _allowDepth = 0;
            EditorApplication.update -= SafetyReset;
            EditorApplication.update += SafetyReset;
        }

        /// <summary>防止异常导致 depth 卡死，使 Project Inspector 误开编辑。</summary>
        private static void SafetyReset()
        {
            if (_allowDepth != 0 && EditorWindow.focusedWindow is not DomainEditorWindow)
            {
                _allowDepth = 0;
            }
        }
    }
}
