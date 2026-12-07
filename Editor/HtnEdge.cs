using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniHTN.Editor
{
    /// <summary>
    /// 近似 Shader Graph 的连线：更长的水平切线 + 更粗的描边。
    /// </summary>
    public sealed class HtnEdge : Edge
    {
        public static readonly Color CompoundToMethod = new Color(0.35f, 0.72f, 0.95f, 1f);
        public static readonly Color MethodToTask = new Color(0.95f, 0.78f, 0.28f, 1f);
        public static readonly Color PlanHighlight = new Color(1f, 0.42f, 0.12f, 1f);

        private bool _planHighlighted;

        public HtnEdge()
        {
            style.flexGrow = 0;
            // 不要在 GeometryChanged 里再 UpdateLayout，会触发布局循环导致拖动时线闪没
        }

        public bool PlanHighlighted
        {
            get => _planHighlighted;
            set
            {
                if (_planHighlighted == value)
                {
                    return;
                }

                _planHighlighted = value;
                ApplyStyle();
            }
        }

        protected override EdgeControl CreateEdgeControl()
        {
            return new HtnEdgeControl
            {
                capRadius = 5f,
                interceptWidth = 12f
            };
        }

        public void ApplyStyle()
        {
            Color color = _planHighlighted ? PlanHighlight : ResolveColor(output);
            ApplyColors(this, color);
            if (edgeControl != null && GetFirstAncestorOfType<GraphView>() != null)
            {
                edgeControl.edgeWidth = _planHighlighted ? 5 : 4;
                UpdateEdgeControl();
            }

            MarkDirtyRepaint();
        }

        public static HtnEdge Create(Port output, Port input)
        {
            var edge = new HtnEdge
            {
                output = output,
                input = input
            };
            output.Connect(edge);
            input.Connect(edge);
            ApplyColors(edge, ResolveColor(output));
            return edge;
        }

        private static Color ResolveColor(Port output)
        {
            // 复合 -> 方法：蓝；方法/任务顺序链：黄
            if (output?.node is CompoundTaskNode compound)
            {
                if (compound.GetMethodIndex(output) >= 0)
                {
                    return CompoundToMethod;
                }

                // 任务级出港才是黄；方法口即使用户数据异常也优先按蓝
                if (!HtnGraphNode.IsSequencePort(output) && output != compound.SequenceOut)
                {
                    return CompoundToMethod;
                }
            }

            return MethodToTask;
        }

        private static void ApplyColors(HtnEdge edge, Color color)
        {
            if (edge.input != null)
            {
                edge.input.portColor = color;
            }

            if (edge.output != null)
            {
                edge.output.portColor = color;
            }

            if (edge.edgeControl != null)
            {
                edge.edgeControl.inputColor = color;
                edge.edgeControl.outputColor = color;
                edge.edgeControl.toCapColor = color;
                edge.edgeControl.fromCapColor = color;
            }
        }
    }

    public sealed class HtnEdgeControl : EdgeControl
    {
        public override void UpdateLayout()
        {
            // 未入树时 base.ComputeLayout 会访问空的 GraphView.minScale
            if (GetFirstAncestorOfType<GraphView>() == null)
            {
                return;
            }

            base.UpdateLayout();
        }

        protected override void ComputeControlPoints()
        {
            base.ComputeControlPoints();

            Vector2[] points = controlPoints;
            if (points == null || points.Length < 4)
            {
                return;
            }

            float dx = to.x - from.x;
            float dy = to.y - from.y;
            float absDx = Mathf.Abs(dx);
            float absDy = Mathf.Abs(dy);

            if (outputOrientation == Orientation.Horizontal)
            {
                // 同水平：直线（共线控制点）；Mesh 仍有线宽，不会消失
                if (absDy <= 2f && dx > 1f)
                {
                    float x1 = from.x + absDx * 0.33f;
                    float x2 = from.x + absDx * 0.66f;
                    float y = (from.y + to.y) * 0.5f;
                    points[0] = new Vector2(from.x, y);
                    points[1] = new Vector2(x1, y);
                    points[2] = new Vector2(x2, y);
                    points[3] = new Vector2(to.x, y);
                    return;
                }

                float offset = Mathf.Clamp(Mathf.Max(absDx * 0.35f, absDy * 0.25f), 40f, 120f);
                if (dx < 0f)
                {
                    offset = Mathf.Min(offset, 64f);
                }

                points[0] = from;
                points[1] = new Vector2(from.x + offset, from.y);
                points[2] = new Vector2(to.x - offset, to.y);
                points[3] = to;
            }
            else
            {
                float offset = Mathf.Clamp(Mathf.Max(absDy * 0.35f, absDx * 0.25f), 40f, 120f);
                points[0] = from;
                points[1] = new Vector2(from.x, from.y + offset);
                points[2] = new Vector2(to.x, to.y - offset);
                points[3] = to;
            }
        }
    }
}
