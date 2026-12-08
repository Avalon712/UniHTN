using System;
using System.Collections.Generic;
using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Shader Graph 风格：出港拖到空白 → 选已有任务或新建任务。
    /// 待连接状态存在 DomainGraphView（SearchWindow 可能复制本 Provider）。
    /// </summary>
    public sealed class DomainNodeSearchWindow : ScriptableObject, ISearchWindowProvider
    {
        private DomainGraphView _graphView;

        public void Initialize(DomainGraphView graphView)
        {
            _graphView = graphView;
        }

        private DomainGraphView ResolveGraphView() =>
            _graphView != null ? _graphView : DomainGraphView.ActiveSearchGraphView;

        public void Open(Vector2 screenPosition)
        {
            if (ResolveGraphView() == null)
            {
                return;
            }

            SearchWindow.Open(new SearchWindowContext(screenPosition), this);
        }

        public List<SearchTreeEntry> CreateSearchTree(SearchWindowContext context)
        {
            DomainGraphView graph = ResolveGraphView();
            var tree = new List<SearchTreeEntry>
            {
                new SearchTreeGroupEntry(new GUIContent("Select Task"), 0)
            };

            string sourceId = graph != null ? graph.PendingLinkSourceId : null;
            DomainGraphView.PortLinkKind kind = graph != null
                ? graph.PendingLinkKind
                : DomainGraphView.PortLinkKind.MethodOut;

            List<BaseTask> existing = graph != null
                ? graph.GetLinkableExistingTasks(sourceId, kind)
                : new List<BaseTask>();

            var primitives = new List<BaseTask>();
            var compounds = new List<BaseTask>();
            for (int i = 0; i < existing.Count; i++)
            {
                BaseTask task = existing[i];
                if (task is PrimitiveTask)
                {
                    primitives.Add(task);
                }
                else if (task is CompoundTask)
                {
                    compounds.Add(task);
                }
            }

            tree.Add(new SearchTreeGroupEntry(new GUIContent("Existing Primitive Tasks"), 1));
            AddExistingEntries(tree, primitives, UniHtnAssetIcons.PrimitiveIcon);

            tree.Add(new SearchTreeGroupEntry(new GUIContent("Existing Compound Tasks"), 1));
            AddExistingEntries(tree, compounds, UniHtnAssetIcons.CompoundIcon);

            tree.Add(new SearchTreeGroupEntry(new GUIContent("Create New Primitive Task"), 1));
            List<Type> primitiveTypes = DomainAssetService.GetConcretePrimitiveTaskTypes();
            if (primitiveTypes.Count == 0)
            {
                tree.Add(new SearchTreeEntry(new GUIContent("(no PrimitiveTask types)"))
                {
                    level = 2,
                    userData = null
                });
            }
            else
            {
                for (int i = 0; i < primitiveTypes.Count; i++)
                {
                    Type type = primitiveTypes[i];
                    tree.Add(new SearchTreeEntry(new GUIContent(type.Name, UniHtnAssetIcons.PrimitiveIcon))
                    {
                        level = 2,
                        userData = NodeSearchChoice.NewPrimitive(type)
                    });
                }
            }

            tree.Add(new SearchTreeGroupEntry(new GUIContent("Create New Compound Task"), 1));
            tree.Add(new SearchTreeEntry(new GUIContent("CompoundTask", UniHtnAssetIcons.CompoundIcon))
            {
                level = 2,
                userData = NodeSearchChoice.NewCompound()
            });

            return tree;
        }

        private static void AddExistingEntries(List<SearchTreeEntry> tree, List<BaseTask> tasks, Texture icon)
        {
            if (tasks.Count == 0)
            {
                tree.Add(new SearchTreeEntry(new GUIContent("(none)"))
                {
                    level = 2,
                    userData = null
                });
                return;
            }

            for (int i = 0; i < tasks.Count; i++)
            {
                BaseTask task = tasks[i];
                tree.Add(new SearchTreeEntry(new GUIContent(task.name, icon))
                {
                    level = 2,
                    userData = NodeSearchChoice.Existing(task)
                });
            }
        }

        public bool OnSelectEntry(SearchTreeEntry entry, SearchWindowContext context)
        {
            DomainGraphView graph = ResolveGraphView();
            if (graph == null || entry?.userData is not NodeSearchChoice choice || !choice.IsValid)
            {
                return false;
            }

            string sourceId = graph.PendingLinkSourceId;
            DomainGraphView.PortLinkKind kind = graph.PendingLinkKind;
            Vector2 graphPos = graph.PendingLinkGraphPosition;

            graph.LinkTaskFromPendingPort(sourceId, kind, choice, graphPos);
            return true;
        }

        public sealed class NodeSearchChoice
        {
            public bool IsExisting { get; private set; }
            public BaseTask ExistingTask { get; private set; }
            public bool IsNewCompound { get; private set; }
            public Type NewPrimitiveType { get; private set; }

            public bool IsValid =>
                (IsExisting && ExistingTask != null)
                || IsNewCompound
                || NewPrimitiveType != null;

            public static NodeSearchChoice Existing(BaseTask task) => new NodeSearchChoice
            {
                IsExisting = true,
                ExistingTask = task
            };

            public static NodeSearchChoice NewCompound() => new NodeSearchChoice
            {
                IsNewCompound = true
            };

            public static NodeSearchChoice NewPrimitive(Type type) => new NodeSearchChoice
            {
                NewPrimitiveType = type
            };
        }
    }

    /// <summary>
    /// 出港拖到空白：打开搜索窗；拖到兼容入港：走 GraphViewChange。
    /// </summary>
    internal sealed class HtnEdgeConnectorListener : IEdgeConnectorListener
    {
        private readonly DomainGraphView _graphView;

        public HtnEdgeConnectorListener(DomainGraphView graphView)
        {
            _graphView = graphView;
        }

        public void OnDropOutsidePort(Edge edge, Vector2 position)
        {
            if (_graphView == null || edge?.output == null)
            {
                return;
            }

            Port output = edge.output;
            if (!_graphView.CanCreateTaskFromOutput(output))
            {
                return;
            }

            _graphView.OpenCreateNodeSearch(output, position);
        }

        public void OnDrop(GraphView graphView, Edge edge)
        {
            if (graphView == null || edge?.input == null || edge.output == null)
            {
                return;
            }

            var toDelete = new List<GraphElement>();
            if (edge.input.capacity == Port.Capacity.Single)
            {
                foreach (Edge connected in edge.input.connections)
                {
                    if (connected != edge)
                    {
                        toDelete.Add(connected);
                    }
                }
            }

            if (edge.output.capacity == Port.Capacity.Single)
            {
                foreach (Edge connected in edge.output.connections)
                {
                    if (connected != edge)
                    {
                        toDelete.Add(connected);
                    }
                }
            }

            if (toDelete.Count > 0)
            {
                graphView.DeleteElements(toDelete);
            }

            var toCreate = new List<Edge> { edge };
            var change = new GraphViewChange
            {
                edgesToCreate = toCreate
            };

            if (graphView.graphViewChanged != null)
            {
                change = graphView.graphViewChanged(change);
            }

            if (change.edgesToCreate == null)
            {
                return;
            }

            for (int i = 0; i < change.edgesToCreate.Count; i++)
            {
                graphView.AddElement(change.edgesToCreate[i]);
            }
        }
    }
}
