#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphLibraryController : IDisposable
    {
        private readonly BaseGraphWindow window;
        internal GraphLibraryController(BaseGraphWindow window) => this.window = window;

        private VisualElement itemLibraryBody => window.Panels.LibraryBody;
        internal void FocusSearch() => itemLibrarySearch?.Focus();
        private TextField itemLibrarySearch;
        private NodeCatalog catalog;
        private readonly Dictionary<NodeDescriptor, NodeMenuWindow.INodeEntry> factories = new Dictionary<NodeDescriptor, NodeMenuWindow.INodeEntry>();
        private LibraryPane sidebarLibrary, popupLibrary;
        private readonly Dictionary<Type, BaseNodeProcessor> samples = new Dictionary<Type, BaseNodeProcessor>();
        private VisualElement libraryLayer;
        private string catalogKey;
        private const string CatalogDragKey = "Atom.GraphProcessor.LibraryEntry";
        private readonly HashSet<string> starred = new HashSet<string>();
        private readonly HashSet<string> collapsedSections = new HashSet<string>();
        private readonly List<string> recentlyCreated = new List<string>();

        private sealed class LibraryItem
        {
            public NodeDescriptor Descriptor;
            public string Section;
            public string Caption;
            public int Depth;
            public PortProcessor Target;
            public GraphVariable Variable;
            public GraphReplacementPlan Plan;
            public GraphEdit Insert;
        }

        private sealed class LibraryPane
        {
            public PortProcessor Source;
            public BaseNodeProcessor Replace;
            public BaseConnectionProcessor Edge;
            public VisualElement Mapping;
            public bool ShowAll;
            public long Revision;
            public Action Unsubscribe;
            public readonly Dictionary<Type, GraphReplacementPlan> Plans = new Dictionary<Type, GraphReplacementPlan>();
            public InternalVector2Int Position;
            public readonly List<LibraryItem> Rows = new List<LibraryItem>();
            public TextField Search;
            public ListView List;
            public Label Empty;
        }

        private static string[] LibraryKeywords(string title)
        {
            switch (title.ToLowerInvariant())
            {
                case "multiply": case "mul": return new[] { "*", "乘法", "cf", "math", "数学" };
                default: return Array.Empty<string>();
            }
        }

        internal void BuildItemLibraryPanel()
        {
            catalogKey = "Atom.GraphProcessor.Library." + Application.dataPath + "." + window.GraphProcessor.ModelType.FullName;
            string[] Prefs(string key) => EditorPrefs.GetString(catalogKey + key, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            starred.UnionWith(Prefs(".Stars"));
            collapsedSections.UnionWith(Prefs(".Collapsed"));
            recentlyCreated.AddRange(Prefs(".Recent"));
            foreach (var entry in window.GraphView.CollectNodeMenuEntries())
            {
                if (entry?.NodeType == null || entry.NodeType == typeof(GraphVariableNode) || string.IsNullOrWhiteSpace(entry.Path)) continue;
                if (!samples.TryGetValue(entry.NodeType, out var sample))
                    samples.Add(entry.NodeType, sample = window.GraphView.CreateTemporaryNode(entry.NodeType));
                var title = entry.Path.Substring(entry.Path.LastIndexOf('/') + 1);
                factories.Add(new NodeDescriptor(entry.NodeType, entry.Path, sample, LibraryKeywords(title)), entry);
            }
            catalog = new NodeCatalog(factories.Keys);
            sidebarLibrary = BuildLibraryPane(itemLibraryBody, false);
            itemLibrarySearch = sidebarLibrary.Search;
            window.GraphView.RegisterCallback<DragUpdatedEvent>(OnCatalogDrag, TrickleDown.TrickleDown);
            window.GraphView.RegisterCallback<DragPerformEvent>(OnCatalogDrop, TrickleDown.TrickleDown);
        }

        public void Dispose()
        {
            CloseLibraryPopup(false);
            if (window.GraphView != null)
            {
                window.GraphView.UnregisterCallback<DragUpdatedEvent>(OnCatalogDrag, TrickleDown.TrickleDown);
                window.GraphView.UnregisterCallback<DragPerformEvent>(OnCatalogDrop, TrickleDown.TrickleDown);
            }
            samples.Clear();
            factories.Clear();
            recentlyCreated.Clear();
            collapsedSections.Clear();
            starred.Clear();
            itemLibrarySearch = null;
            sidebarLibrary = null;
            catalog = null;
        }

        private NodeDescriptor DroppedDescriptor() => DragAndDrop.GetGenericData(CatalogDragKey) as NodeDescriptor;
        private void OnCatalogDrag(DragUpdatedEvent evt)
        {
            var node = DroppedDescriptor();
            if (node == null || !factories.ContainsKey(node)) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            evt.StopPropagation();
        }
        private void OnCatalogDrop(DragPerformEvent evt)
        {
            var node = DroppedDescriptor();
            if (node == null || !factories.ContainsKey(node)) return;
            DragAndDrop.AcceptDrag();
            CreateLibraryNode(new LibraryItem { Descriptor = node }, null, window.GraphView.contentViewContainer.WorldToLocal(evt.mousePosition).ToInternalVector2Int());
            evt.StopPropagation();
        }

        private bool CreateLibraryNode(LibraryItem item, PortProcessor source, InternalVector2Int position)
        {
            var descriptor = item.Descriptor;
            if (!factories.TryGetValue(descriptor, out var factory) || !window.GraphView.CreateFromCatalog(factory, position, source, item.Target?.Name)) return false;
            recentlyCreated.Remove(descriptor.Id);
            recentlyCreated.Insert(0, descriptor.Id);
            if (recentlyCreated.Count > 6) recentlyCreated.RemoveRange(6, recentlyCreated.Count - 6);
            EditorPrefs.SetString(catalogKey + ".Recent", string.Join("\n", recentlyCreated));
            CloseLibraryPopup();
            RefreshItemLibraryPanel();
            return true;
        }

        private void ChooseLibraryItem(LibraryPane pane, LibraryItem item)
        {
            if (pane != sidebarLibrary && pane != popupLibrary) return;
            if (item == null) return;
            if (item.Plan != null || item.Insert != null) { ChooseOperation(pane, item); return; }
            if (item.Variable != null)
            {
                if (pane != popupLibrary || pane.Source == null) return;
                // 弹窗打开期间变量可能被删除、改型或变为只读，提交时重新按 ID 解析。
                var variable = window.Variables.FindVariable(item.Variable.id);
                if (variable == null || !GraphVariableController.CanDropVariable(variable, pane.Source, false))
                {
                    window.ShowNotification(new GUIContent("变量或端口已变化，请重新选择"));
                    PopulateLibrary(pane);
                    return;
                }
                if (window.Variables.CreateVariableAt(variable, !pane.Source.Direction.IsInput(), pane.Position, pane.Source)) CloseLibraryPopup();
                else PopulateLibrary(pane);
                return;
            }
            if (item.Section != null)
            {
                if (!collapsedSections.Add(item.Section)) collapsedSections.Remove(item.Section);
                EditorPrefs.SetString(catalogKey + ".Collapsed", string.Join("\n", collapsedSections));
                RefreshItemLibraryPanel();
                return;
            }
            var position = pane == popupLibrary ? pane.Position : window.GraphView.contentViewContainer.WorldToLocal(window.GraphView.worldBound.center).ToInternalVector2Int();
            CreateLibraryNode(item, pane.Source, position);
        }

        private LibraryPane BuildLibraryPane(VisualElement host, bool popup)
        {
            var pane = new LibraryPane();
            var search = pane.Search = new TextField { name = popup ? "NodePopupSearch" : "ItemLibrarySearch" };
            search.textEdition.placeholder = "搜索名称、别名或端口类型";
            search.style.height = 29;
            search.style.marginTop = search.style.marginBottom = 8;
            search.style.marginLeft = search.style.marginRight = 8;
            search.style.alignItems = Align.Center;
            search.Insert(0, BlueprintArt.Glyph("search", 14, "#97a8bc"));
            search.RegisterValueChangedCallback(_ => PopulateLibrary(pane));
            host.Add(search);
            var list = pane.List = new ListView { name = popup ? "NodePopupResults" : "NodeLibraryList", fixedItemHeight = 29,
                selectionType = SelectionType.Single, horizontalScrollingEnabled = false };
            list.style.flexGrow = 1;
            list.style.minHeight = 0;
            list.makeItem = () => MakeLibraryRow(pane, popup);
            list.bindItem = (row, index) => BindLibraryRow(row, pane.Rows[index]);
            list.unbindItem = (row, _) =>
            {
                if (previewRow == row) HideLibraryPreview();
                row.userData = null;
            };
            list.Q<ScrollView>().verticalScroller.valueChanged += _ => { if (previewPane == pane) HideLibraryPreview(); };
            list.itemsSource = pane.Rows;
            pane.Empty = new Label("没有匹配的节点") { style = { marginLeft = 16, color = BlueprintArt.ColorOf("#aeb9c6") } };
            host.Add(pane.Empty);
            host.Add(list);
            return pane;
        }

        private VisualElement MakeLibraryRow(LibraryPane pane, bool popup)
        {
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, height = 29 } };
            row.Add(BlueprintArt.Glyph("graph", 15));
            row.Add(new Label { enableRichText = false, style = { marginLeft = 7, flexGrow = 1, overflow = Overflow.Hidden, textOverflow = TextOverflow.Ellipsis } });
            var star = new Button(() =>
            {
                if (!(row.userData is LibraryItem item) || item.Descriptor == null) return;
                var id = item.Descriptor.Id;
                if (!starred.Add(id)) starred.Remove(id);
                EditorPrefs.SetString(catalogKey + ".Stars", string.Join("\n", starred));
                RefreshItemLibraryPanel();
                if (popupLibrary != null) PopulateLibrary(popupLibrary);
            }) { name = "Favorite", style = { width = 25, height = 23, backgroundColor = Color.clear, fontSize = 15 } };
            star.style.borderTopWidth = star.style.borderRightWidth = star.style.borderLeftWidth = star.style.borderBottomWidth = 0;
            row.Add(star);
            row.RegisterCallback<MouseEnterEvent>(evt => { if (evt.pressedButtons == 0) ShowLibraryPreview(pane, row); });
            row.RegisterCallback<MouseLeaveEvent>(_ => { if (previewRow == row) HideLibraryPreview(); });
            row.RegisterCallback<DetachFromPanelEvent>(_ => { if (previewRow == row) HideLibraryPreview(); });
            row.RegisterCallback<ClickEvent>(evt =>
            {
                if (evt.button != 0 || evt.target == star || !(row.userData is LibraryItem item)) return;
                if (item.Section != null || popup || evt.clickCount == 2) ChooseLibraryItem(pane, item);
            });
            if (popup) return row;
            Vector2? start = null;
            row.RegisterCallback<MouseDownEvent>(evt => start = evt.button == 0 && evt.target != star ? evt.mousePosition : (Vector2?)null);
            row.RegisterCallback<MouseUpEvent>(_ => start = null);
            row.RegisterCallback<MouseMoveEvent>(evt =>
            {
                if (!start.HasValue || (evt.pressedButtons & 1) == 0 || (evt.mousePosition - start.Value).sqrMagnitude < 16) return;
                start = null;
                if (!(row.userData is LibraryItem item) || item.Descriptor == null) return;
                HideLibraryPreview();
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.SetGenericData(CatalogDragKey, item.Descriptor);
                DragAndDrop.StartDrag(item.Descriptor.Title);
                evt.StopPropagation();
            });
            return row;
        }

        private void BindLibraryRow(VisualElement row, LibraryItem item)
        {
            var node = item.Descriptor;
            var label = (Label)row[1];
            var star = (Button)row[2];
            row.userData = item;
            row.style.paddingLeft = 10 + 13 * item.Depth;
            label.text = item.Caption;
            if (item.Plan != null) label.tooltip = $"{item.Descriptor.Category} · 保留 {item.Plan.KeptLinks}/{item.Plan.LinkCount} 条连线 · 迁移 {item.Plan.Parameters.Values.Count(p => p != null)}/{item.Plan.Parameters.Count} 个参数";
            else label.tooltip = null;
            label.style.color = BlueprintArt.ColorOf(node == null ? "#aebfd1" : "#e4e7ed");
            label.style.unityFontStyleAndWeight = node == null ? FontStyle.Bold : FontStyle.Normal;
            row[0].style.display = star.style.display = node == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (item.Variable != null)
            {
                var glyph = (Image)row[0];
                glyph.style.display = DisplayStyle.Flex;
                BlueprintArt.Icon(glyph, "number", 15);
                glyph.tintColor = GraphVariableController.VariableColor(item.Variable.kind);
                label.style.unityFontStyleAndWeight = FontStyle.Normal;
                label.style.color = BlueprintArt.ColorOf("#e4e7ed");
                return;
            }
            if (node == null) return;
            var icon = (Image)row[0];
            BlueprintArt.Icon(icon, node.Icon, 15, "#9bcaff");
            var display = (window.GraphProcessor as IGraphProfile)?.Registry.Find(node.Type)?.Presentation;
            var info = GraphProcessorUtil.GetNodeStaticInfo(node.Type);
            if (display != null && display.Color.a > 0) icon.tintColor = display.Color.ToColor();
            else if (info != null && info.CustomTitleColor.Active) icon.tintColor = info.CustomTitleColor.Value.ToColor();
            bool saved = starred.Contains(node.Id);
            star.text = saved ? "★" : "☆";
            star.tooltip = saved ? "取消收藏" : "收藏";
            star.style.color = BlueprintArt.ColorOf(saved ? "#ffc76b" : "#909cac");
        }

        internal void RefreshItemLibraryPanel()
        {
            if (sidebarLibrary != null) PopulateLibrary(sidebarLibrary);
        }

        private void AddVariableChoices(LibraryPane pane)
        {
            var source = pane.Source;
            if (source == null || source.IsExecution) return;
            var action = source.Direction.IsInput() ? "Get 读取" : "Set 写入";
            var words = (pane.Search.value ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            foreach (var item in window.GraphProcessor.Model.variables)
            {
                if (string.IsNullOrEmpty(item?.id) || !GraphVariableController.CanDropVariable(item, source, false)) continue;
                var caption = $"黑板  /  {action}  {item.name}    ·    {item.kind}";
                var keywords = $"{caption} {GraphVariableController.ScopeLabel(item.scope)} {item.category} {item.description}";
                if (words.Any(word => keywords.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                pane.Rows.Add(new LibraryItem { Caption = caption, Variable = item });
            }
        }

        private void PopulateLibrary(LibraryPane pane)
        {
            if (previewPane == pane) HideLibraryPreview();
            var list = pane.List;
            var previous = string.IsNullOrWhiteSpace(pane.Search.value) ? list.selectedItem as LibraryItem : null;
            list.ClearSelection();
            var rows = pane.Rows;
            rows.Clear();
            if (GraphCapabilities.AllowsVariables(window.GraphProcessor, pane.Source?.Direction.IsOutput() == true)) AddVariableChoices(pane);
            var entries = catalog.Search(pane.Search.value, pane.Source, starred, recentlyCreated).ToList();
            void Node(NodeDescriptor n, int depth)
            {
                if (pane.Source == null) rows.Add(new LibraryItem { Caption = n.Title, Descriptor = n, Depth = depth });
                else foreach (var port in n.CompatiblePorts(pane.Source)) rows.Add(new LibraryItem {
                    Caption = n.Title + "    ·    " + (port.DisplayName ?? port.Name) + "  (" + NodeDescriptor.PortLabel(port) + ")",
                    Descriptor = n, Target = port });
            }
            bool Section(string key, string title, int count, int depth)
            {
                if (count == 0) return false;
                bool open = !collapsedSections.Contains(key);
                rows.Add(new LibraryItem { Caption = (open ? "▾   " : "▸   ") + title + "   " + count, Depth = depth, Section = key });
                return open;
            }
            void Categories(IEnumerable<NodeDescriptor> items, int depth)
            {
                var groups = items.GroupBy(n => n.Category.Split('/').ElementAtOrDefault(depth)).OrderBy(g => g.Key, StringComparer.Ordinal);
                foreach (var group in groups)
                {
                    if (group.Key == null) foreach (var n in group.OrderBy(n => n.Title, StringComparer.Ordinal)) Node(n, depth);
                    else if (Section("category/" + string.Join("/", group.First().Category.Split('/').Take(depth + 1)), group.Key, group.Count(), depth))
                        Categories(group, depth + 1);
                }
            }
            if (pane.Replace != null || pane.Edge != null) AddOperationRows(pane, entries);
            else if (pane == popupLibrary || !string.IsNullOrWhiteSpace(pane.Search.value))
                foreach (var n in entries) Node(n, 0);
            else
            {
                var stars = entries.Where(n => starred.Contains(n.Id)).ToList();
                if (Section("stars", "★ 收藏", stars.Count, 0)) foreach (var n in stars) Node(n, 1);
                var recent = entries.Where(n => recentlyCreated.Contains(n.Id)).OrderBy(n => recentlyCreated.IndexOf(n.Id)).ToList();
                if (Section("recent", "最近使用", recent.Count, 0)) foreach (var n in recent) Node(n, 1);
                Categories(entries, 0);
            }
            pane.Empty.style.display = rows.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            list.RefreshItems();
            int index = previous == null ? -1 : rows.FindIndex(row => row.Variable?.id == previous.Variable?.id && row.Descriptor == previous.Descriptor && row.Target == previous.Target && row.Section == previous.Section);
            if (index < 0) index = rows.FindIndex(row => row.Descriptor != null || row.Variable != null);
            if (index >= 0) list.selectedIndex = index;
            if (index >= 0 && list.panel != null) list.ScrollToItem(index);
        }

        private VisualElement previewRow, previewCard;
        private LibraryPane previewPane;

        internal void HideLibraryPreview()
        {
            if (popupLibrary?.Mapping == null) ClearGhost();
            previewCard?.RemoveFromHierarchy();
            previewCard = previewRow = null;
            previewPane = null;
        }

        private void ShowLibraryPreview(LibraryPane pane, VisualElement row)
        {
            if (previewRow == row || pane != (popupLibrary ?? sidebarLibrary)) return;
            HideLibraryPreview();
            if (!(row.userData is LibraryItem item) || item.Section != null || row.panel == null) return;
            if (item.Plan != null)
            {
                if (!Current(pane)) return;
                ShowGhost(item.Plan);
                // 原位展示替换节点，避免第二张预览卡遮住画布中的连线。
                previewRow = row;
                previewPane = pane;
                return;
            }
            var root = window.rootVisualElement;
            var bounds = root.contentRect;
            var anchor = root.WorldToLocal(pane.List.parent.worldBound);
            const float gap = 8;
            float right = bounds.xMax - anchor.xMax - 2 * gap, left = anchor.xMin - bounds.xMin - 2 * gap;
            bool flip = right < 328 && left > right;
            float width = Mathf.Clamp(flip ? left : right, Mathf.Min(200, bounds.width - 2 * gap), 328);
            float x = flip ? anchor.xMin - gap - width : anchor.xMax + gap;
            var card = new VisualElement { name = "LibraryHoverPreview" };
            card.style.width = width;
            card.style.maxHeight = bounds.height - 2 * gap;
            card.style.left = Mathf.Clamp(x, bounds.xMin + gap, bounds.xMax - width - gap);
            var head = new VisualElement { name = "LibraryPreviewHeader" };
            card.Add(head);
            BaseNodeProcessor sample;
            string heading, description;
            if (item.Variable is GraphVariable variable)
            {
                bool write = pane.Source.Direction.IsOutput();
                var model = new GraphVariableNode { variableId = variable.id, kind = variable.kind, write = write };
                sample = (BaseNodeProcessor)ViewModelFactory.ProduceViewModel(model);
                sample.Title = (write ? "Set " : "Get ") + variable.name;
                heading = item.Caption;
                description = $"{GraphVariableController.ScopeLabel(variable.scope)}    ·    默认值 {variable.Value}" +
                    (variable.readOnly ? "    ·    只读" : "") + (string.IsNullOrWhiteSpace(variable.description) ? "" : "\n" + variable.description);
            }
            else
            {
                var node = item.Descriptor;
                sample = samples[node.Type];
                heading = string.IsNullOrEmpty(node.Category) ? node.Title : node.Category + "   /   " + node.Title;
                description = string.IsNullOrWhiteSpace(node.Tooltip) ? sample?.Tooltip : node.Tooltip;
                if (string.IsNullOrWhiteSpace(description))
                    description = node.Ports.Count == 0 ? "暂无描述" : string.Join("    ", node.Ports.Select(p =>
                        (p.Direction.IsInput() ? "输入 " : "输出 ") + (p.DisplayName ?? p.Name) + " · " + NodeDescriptor.PortLabel(p)));
            }
            head.Add(new Label(heading) { name = "LibraryPreviewTitle", enableRichText = false });
            head.Add(new Label(description) { name = "LibraryPreviewDescription", enableRichText = false });
            VisualElement stage = sample == null ? new VisualElement() : new GraphNodePreview(window.GraphView, sample);
            stage.name = "LibraryPreviewStage";
            if (sample == null) stage.Add(new Label("无法生成节点预览"));
            card.Add(stage);

            float y = root.WorldToLocal(row.worldBound).yMin;
            card.RegisterCallback<GeometryChangedEvent>(evt =>
                card.style.top = Mathf.Clamp(y, bounds.yMin + gap, bounds.yMax - gap - evt.newRect.height));
            GraphNodePreview.MakeReadOnly(head);
            stage.pickingMode = card.pickingMode = PickingMode.Ignore;
            if (sample == null) GraphNodePreview.MakeReadOnly(stage);
            previewCard = card;
            previewRow = row;
            previewPane = pane;
            root.Add(card);
        }

        internal void OpenLibrarySearch(Vector2 panelPosition, PortProcessor source = null) => OpenPicker(panelPosition, source, null, null);

        private void OpenPicker(Vector2 panelPosition, PortProcessor source, BaseNodeProcessor replace, BaseConnectionProcessor edge)
        {
            if (catalog == null) return;
            CloseLibraryPopup(false);
            var layer = libraryLayer = new VisualElement { name = "NodeSearchLayer" };
            layer.StretchToParentSize();
            window.rootVisualElement.Add(layer);
            layer.RegisterCallback<PointerDownEvent>(evt => { if (evt.target == layer) { CloseLibraryPopup(); evt.StopPropagation(); } });
            var anchor = window.rootVisualElement.WorldToLocal(panelPosition);
            var bounds = window.rootVisualElement.contentRect;
            float width = Mathf.Min(354, bounds.width), height = Mathf.Min(426, bounds.height);
            var box = new VisualElement { name = "NodeSearchPopup", style = { position = Position.Absolute,
                left = Mathf.Clamp(anchor.x, 0, bounds.width - width), top = Mathf.Clamp(anchor.y, 0, bounds.height - height),
                width = width, height = height, backgroundColor = BlueprintArt.ColorOf("#24282f") } };
            box.AddToClassList("bp-overlay");
            box.style.display = DisplayStyle.Flex;
            box.style.flexDirection = FlexDirection.Column;
            box.style.alignItems = Align.Stretch;
            layer.Add(box);
            var header = new Label(source == null ? "添加节点" : (source.Direction.IsInput() ? "连接至  " : "来自  ") +
                (source.DisplayName ?? source.Name) + "    ·    " + NodeDescriptor.PortLabel(source)) { style = { marginLeft = 10, marginTop = 7, unityFontStyleAndWeight = FontStyle.Bold } };
            if (replace != null)
            {
                header.text = "替换节点  ·  " + replace.Title;
                var nodeView = window.GraphView.GetNodeView(replace.ID);
                if (nodeView != null)
                {
                    var rect = window.rootVisualElement.WorldToLocal(nodeView.worldBound);
                    box.style.left = Mathf.Clamp(rect.center.x < bounds.width / 2 ? bounds.width - width - 12 : 12, 0, bounds.width - width);
                }
            }
            if (edge != null) header.text = "在线上插入  ·  " + edge.FromNode.Title + " → " + edge.ToNode.Title;
            box.Add(header);
            var pane = popupLibrary = BuildLibraryPane(box, true);
            pane.Source = source;
            pane.Replace = replace;
            pane.Edge = edge;
            pane.Revision = window.EditDocument.Revision;
            if (replace != null || edge != null)
            {
                var session = window.Context.Session;
                void Invalidate(GraphChangeSet change)
                {
                    if (pane == popupLibrary && session.Revision != pane.Revision) CloseLibraryPopup(false);
                }
                session.Changed += Invalidate;
                pane.Unsubscribe = () => session.Changed -= Invalidate;
            }
            if (replace != null)
            {
                var show = new Toggle("显示不兼容节点") { name = "ShowIncompatible", style = { marginLeft = 10 } };
                show.RegisterValueChangedCallback(evt => { pane.ShowAll = evt.newValue; PopulateLibrary(pane); });
                box.Insert(1, show);
            }
            if (source != null && !source.IsExecution) pane.Search.textEdition.placeholder = "搜索节点、黑板变量或端口类型";
            pane.Position = window.GraphView.contentViewContainer.WorldToLocal(panelPosition).ToInternalVector2Int();
            box.Add(new Label(replace != null ? "绿  保留      黄  待映射      红  断开      Esc  取消" : "↑ ↓  选择      Enter  确认      Esc  取消") { style = { marginLeft = 10, height = 23, color = BlueprintArt.ColorOf("#aeb9c6") } });
            PopulateLibrary(pane);
            if (pane.Search.panel != null) pane.Search.Focus();
        }

        private void CloseLibraryPopup(bool focus = true)
        {
            HideLibraryPreview();
            if (libraryLayer == null) return;
            ClearGhost();
            popupLibrary?.Unsubscribe?.Invoke();
            libraryLayer.RemoveFromHierarchy();
            libraryLayer = null;
            popupLibrary = null;
            if (focus && window.GraphView?.panel != null) window.GraphView.Focus();
        }

        internal bool HandleLibraryShortcut(KeyDownEvent evt)
        {
            var pane = popupLibrary;
            if (pane == null)
            {
                if (sidebarLibrary == null || !(evt.target is VisualElement target) || !itemLibraryBody.Contains(target)) return false;
                pane = sidebarLibrary;
            }
            if (pane.Mapping != null)
            {
                if (evt.keyCode == KeyCode.Escape) { CloseLibraryPopup(); evt.StopImmediatePropagation(); }
                return true;
            }
            switch (evt.keyCode)
            {
                case KeyCode.Escape:
                    if (pane == popupLibrary) CloseLibraryPopup(); else pane.Search.value = "";
                    break;
                case KeyCode.DownArrow:
                case KeyCode.UpArrow:
                    if (pane.Rows.Count > 0)
                    {
                        HideLibraryPreview();
                        pane.List.selectedIndex = Mathf.Clamp(pane.List.selectedIndex + (evt.keyCode == KeyCode.DownArrow ? 1 : -1), 0, pane.Rows.Count - 1);
                        pane.List.ScrollToItem(pane.List.selectedIndex);
                        if (pane.List.selectedItem is LibraryItem selected && selected.Plan != null && Current(pane)) ShowGhost(selected.Plan);
                    }
                    break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    ChooseLibraryItem(pane, pane.List.selectedItem as LibraryItem);
                    break;
                default: return true;
            }
            evt.StopImmediatePropagation();
            return true;
        }
    }
}
#endif
