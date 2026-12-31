# GraphProcessor

## 可选调试面板

数学图右侧「调试」页也可从 Atom Graph → 扩展 → 调试打开。打开页面不会执行图。纯数据关系图没有调试入口。

- 「运行副本」在独立副本上执行数学图，包括变量写入、输出参数和 Log。每次点击开启新一轮，固定种子的随机节点沿用本次调试序列。「重置」清除快照并重新开始。运行后恢复 Unity 全局随机状态。编辑、撤销、重做或重载会使旧快照失效。
- 「采集下一帧」用于 Play Mode。将绑定同一资产的 SampleGraphTest 组件拖入场景实例字段，采集这个组件下一次正常 Update 的 Log 读取。不会执行编辑中的图，也不会额外读取任何输出。组件目前只遍历 Log，副本模式会额外执行数学工作流的 Set 和输出参数。实际实例可能与尚未保存的画布不同。等待期间可取消，超时为 15 秒。
- 点击「全部」循环筛选输出、错误、缓存和写入。可搜索 ID、端口、类型和值。上一条和下一条回看已采集记录，不会重跑或暂停游戏。单击记录定位并闪烁，双击选中。子图路径按调用节点逐层展示，定位到当前画布最外层调用节点。每次最多记录 4096 条，每页 60 条。仅保留最近一次快照，超长字符串截断，复杂对象默认只显示类型。

业务图在 Editor 初始化方法中调用 GraphDebugPanel.Register<TProcessor>(create)。每个调试副本通过 create(graph) 创建自己的执行委托。独立状态机可以直接调用 sink.Record(nodeId, "状态切换", "State", stateName)，无需引用数学图或 Dataflow。数学图的接入示例见 Debugging/MathExample/MathDebugAdapter.cs。场景组件实现 IGraphDebugSource，在执行帧调用 ObserveFrame，停用时触发 Disabled。编辑器通过 GraphDebugCapture.Next 发起单次请求，结束后解除监听。回调应避免写入共享资产和外部服务。未请求采集时不会创建快照。

## 按图注册能力

在图处理器首次加载前，通过 GraphNodeRegistry.Configure 配置独立的 GraphFeatures。Use<T> 以服务契约为键，可通过 requires 指定前置依赖、通过 conflicts 声明互斥服务。重复、缺失及双向冲突在注册时拒绝。注册表共享的服务应无文档状态。每个文档自己的状态由工厂生成。首次创建处理器时统一冻结节点声明、能力、诊断、交换格式和本地端口转换配置。需要修改配置时请创建新的注册表。

~~~csharp
var registry = new GraphNodeRegistry("relation").Register<RelationNodeDefinition>()
    .Configure(f => f.Use<IGraphVariablePolicy>(new BlackboardAccess(false))
        .Use<IGraphDocumentReader>(new GraphDocumentReader<RelationGraph>()));
~~~

通过 GraphCapabilities.Get<T>(graph) 获取服务。Node<T> 支持特殊节点准入、处理器创建、属性保护、校验和快照描述。普通节点仍使用独立 NodeDefinition。通过注册 IGraphVariablePolicy 控制变量访问。黑板和转换的数据结构、索引和 v3 编解码随 Core 发布。

需要端口或条件预览的图在创建处理器前通过 `registry.Configure(f => f.Use<Func<IGraphValuePreview>>(GraphEvaluationContext.CreatePreview))` 注册。Unity 与无界面宿主使用同一规则。未注册的图不会创建预览上下文，未接线的本地默认值仍可用于条件判断。

## 按图启用编辑器扩展

打开关系图，在工具栏点击「条目」查看启用数量和按优先级排列的列表。单击定位并闪烁，双击选中。窄窗口可从 Atom Graph → 扩展 → 条目进入。同一菜单也能定位优先级最高的启用条目。关系图允许回路和孤立节点，无需黑板、求值器或运行时调试器。

在 Atom Graph → 导出 → 关系条目表中保存 UTF-8 TSV 文件。首行依次为 id、enabled、priority、label，用制表符分列。保留 ID 前的 #，启用填 1 或 0，优先级为有符号 32 位整数。名称中的制表符、换行、回车、反斜杠分别写作 \t、\n、\r、\\，空引用写作 \N。首字符为 =、+、-、@ 或双引号时用反斜杠转义。

从 Atom Graph → 导入 → 关系条目表打开文件，核对差异后点击「应用」。按 ID 更新已有条目，可以只保留要修改的行。缺行不删除节点，重复或未知 ID 拒绝整批。只导入你确认属于当前图的表格，同 ID 不校验来源资产。布局、分组和连线不受影响。应用只改工作副本，可一次撤销，显式保存后才写入资产。打开预览后若文档发生过编辑，需要重新导入。

### 接入业务图

在 Editor 代码里按处理器具体类型注册。图窗口在打开或重载时读取声明，按标识排序。操作默认显示在「扩展」菜单，可选择加入工具栏。面板默认在左侧，传 right: true 可放到右侧。绘制回调只在页面可见且文档修订变化时重建内容，避免在回调里重复订阅外部事件。启用条件需轻量且无副作用。

~~~csharp
[UnityEditor.InitializeOnLoadMethod]
private static void Register()
{
    GraphEditorExtensions.RegisterAction<RelationGraphProcessor>("frame", "查看全图",
        window => window.GraphView.FrameAll(), window => window.GraphProcessor.Nodes.Count > 0);
    GraphEditorExtensions.RegisterPanel<RelationGraphProcessor>("summary", "统计",
        (window, body) => body.Add(new UnityEngine.UIElements.Label($"节点 {window.GraphProcessor.Nodes.Count}")),
        right: true, toolbar: true);
}
~~~

在图注册表初始化时调用 registry.Formats.Register。导入和导出可分别注册，函数接收 GraphWorkflow.Inspect 生成的快照，不应访问当前窗口或修改资产。无界面宿主使用 GraphExchangeFormats.Export 和 PlanImport，先在 GraphEditSession.Preview 上验证，再按需 Execute。Unity 的 window.PreviewImport(formatId, text) 已接入预览、变更检查和撤销。完整图文档由 GraphDocumentV3 负责。

~~~csharp
registry.Formats.Register("names", "条目名称", "txt",
    export: snapshot => string.Join("\n", snapshot.nodes.ConvertAll(n => n.title)));
~~~

## 图诊断与依赖分析

单击画布底部状态栏，或打开 Atom Graph → 诊断 → 检查当前图。问题列表可按错误、警告及关键词筛选。带节点的条目单击定位并闪烁，双击选中。单选节点后打开「依赖」，查看上下游节点的最短连接层数。分析包含执行线、数据线和停用线，遇到回路自动去重，不执行图。

在图注册表初始化时注册只读规则。规则不能修改传入的工作图。错误收集在 issues，警告收集在 warnings，警告不影响 IsValid。自定义诊断不改变保存、撤销或运行条件。孤立节点检查按需启用。

~~~csharp
registry.Rules.Register("isolation", GraphDiagnostics.IsolatedNodes);
registry.Rules.Register("labels", (graph, report) =>
{
    foreach (var node in graph.Nodes.Values)
        if (node.Model is RelationNode item && string.IsNullOrWhiteSpace(item.label))
            report.Error("EmptyLabel", "请填写名称。", GraphWorkflow.Id(node.ID), "label");
});
var result = GraphDiagnostics.Check(processor);
~~~

窗口检查使用当前工作副本。Tools → Atom Graph → 检查项目图资产批量扫描 Assets 下可识别的 ScriptableObject 图主资产，单击路径定位文件。可中途取消，不保存或修复文件。批量检查会额外检查 Unity 可识别的序列化断链。已删除脚本导致无法识别类型的主资产、子资产及场景组件不在自动发现范围。GraphBatch 的 validate 和 inspect 也使用同一入口，可重复传入 -graphAsset 指定多个路径。CLI validate 支持多个文档，不读取 Unity 资源。

## 运行时和编辑器边界

- Core 定义模型、声明、命令和编辑会话。Unity 画布的 Rect 移动适配位于 UnityEX/Runtime，活动会话通过 RecordsChanges 判断是否能增量刷新。自定义命令默认完整刷新。
- Dataflow 通过 IGraphValuePreview 接入条件和端口预览，缺少服务时连接值标记为 Runtime。GraphEvaluationContext 显式传递给取值接口，EvaluationCache 管理调用及轮次缓存，EvaluationVariables 管理输入与事务，EvaluationPreviewPolicy 判断输出能否预览，EvaluationTrace 记录最多 4096 条追踪信息。BeginRound 会清空当轮缓存、变量覆盖和追踪记录，保留节点的随机序列状态。
- UnityEX/Editor 的 GraphSelectionLayoutController 统一对齐、分布和网格吸附，GraphMiniMapController 在画布尺寸变化时更新停靠位置。画布操作由 BaseGraphView 转发给对应控制器。
- Unity 核心程序集沿用 Atom.GraphProcessor。Unity、Editor、Dataflow、Debugging、Debugging.Editor、Examples 和 Examples.Editor 各自编译。纯数据编辑仅需核心、Unity 和 Editor。通用调试面板独立于 Examples 和 Dataflow。数学调试适配器单独编译为 Examples.Debugging.Editor，移除数学示例或 Dataflow 时一并移除 Debugging/MathExample。移除整个 Debugging 目录即可禁用调试。

## 输入条件

在节点定义中用输入端口 ID 指定条件来源。端口和检查器共用取值规则，节点数据仍然只存本地配置。

```csharp
node.Input("启用限幅", n => n.useLimit, "启用限幅")
    .Input("上限", n => n.limit, "上限").WhenInput<bool>("启用限幅", enabled => enabled);
```

- `WhenInput<T>` 控制端口。关闭时隐藏未连接的端口，已连接的端口置灰并保留连线。断开控制输入后重新使用原来的默认值。
- 属性配置中使用 `p.VisibleWhenInput<bool>("允许暴击", b => b)` 控制显隐，使用 `p.EnabledWhenInput<bool>("可叠加", b => b)` 控制可编辑性。纯模型条件仍使用 `When`、`VisibleWhen`、`EnabledWhen`。属性同时指定本地条件与输入条件时，两者都要满足。
- 条件来源须为类型一致、固定名称的单连接数据输入。注册时检查缺失、类型错误和节点内部的条件环。谓词应为纯函数。
- 预览支持本地默认值、黑板 Get、常量、显式声明为 Pure 的计算输出和允许预览的转换。无法安全取值时保留控件并标记运行时决定。编辑会话沿数据连接刷新下游，不新增历史记录。
- 普通预览和条件预览共用许可规则。计算输出默认的 Auto 不允许预览，确认无副作用后显式指定 EvaluationPolicy.Pure。一次条件刷新中的多个输入可复用纯输出，每次编辑或撤销都重新计算受影响分支。
- ConditionState.Error 表示条件求值失败。端口保留并显示错误，禁止新连线，已有连线仍可断开。检查器属性的条件异常会禁用该属性，悬浮显示原因。Runtime 表示需要运行时数据，仍可配置。
- IsPortActive 查询多级条件时，任意上级关闭会正常返回 false。主动读取已关闭的端口仍会报告停用。一次 `context.ReadAll<T>(port)` 枚举共享同一调用，下一次独立枚举重新采样。
- 运行时请使用当前 `GraphEvaluationContext.IsPortActive(port)` 查询条件，`TryRead` 会自动检查。运行时输入覆盖和变量写入不会修改编辑状态。仅编译 Core 时仍支持本地默认值，连接预览由可选的 Dataflow 模块提供。

## 端口类型与转换

在创建图处理器之前配置图类型持有的 `GraphNodeRegistry.Converters`。每个注册表共享一套规则。跨图通用规则可以在启动时注册到 `PortConverterRegistry.Global`。创建首张图后全局规则冻结，后续图类型的专属规则请在各自的注册表上配置。

```csharp
// 在技能图注册表的初始化方法中注册一次
var rules = registry.Converters;
rules.RegisterType<IPositionProvider>().DisplayName("坐标来源").Color(.3f, .8f, .7f).Icon("target");
rules.RegisterImplicit<IPositionProvider, Vector3>(p => p.Position);
rules.RegisterExplicit<GameObject, IDamageable>("combat.damageable.v1", "获取可受伤对象",
    go => go.GetComponent<IDamageable>() ?? throw new InvalidOperationException("对象没有伤害组件"));
```

- 实现接口的类可以直接接入接口输入。转换依据输出端口声明的类型，先看原生可赋值关系，再找精确自动规则、最具体的基类或接口规则，最后提供显式转换菜单。两个不相关的自动规则同时匹配会拒绝连接，需注册具体类型规则。不会自动串联多步转换。
- `int → long/double`、`float → double`、`int → float`、`Vector2 → Vector3` 可直连。自动转换线中间有金色菱形，悬浮可见说明。整数绝对值大于 16777216 时转单精度可能损失精度，向量补零。输出缓存保持原类型，单个输入、多输入、变量写入和子图实参都在读取时转换。
- 在数学图里将浮点常量接到随机数的种子端口，选择截断、四舍五入、向下或向上取整。四舍五入的中点向远离零的方向取整。取消菜单保留旧线，选择后整次编辑可以一步撤销。还支持长整数转整数、双精度转单精度、字符串解析整数或单精度、Vector3 取 XY。非法格式和越界会产生求值错误。
- 自定义规则默认不参与编辑预览。只有确定无副作用且同一输入产生相同结果的纯函数才应设置 `canPreview: true`。转换失败请抛出带原因的异常。接口外观按声明类型精确匹配。端口与节点共用下方的图标键。
- 显式转换保存在 Unity 原生图或 v3 文档的 `$convert` 节点中，使用稳定规则 ID。旧文档格式无法表示该节点。各宿主需注册相同的规则，缺失规则会产生诊断。规则 ID 不得复用于其他语义。

## 调用子图

1. 创建一张数学图（SampleGraphAsset），在黑板上把需要传入的变量设为「输入参数」，把返回值设为「输出参数」。局部变量保留在子图内。
2. 例如用 Get 读取输入，接到 Add 的 A，B 填 2，再把结果接到输出变量的 Set。保存子图。有输出参数时无需额外添加 Log。
3. 在数学图或冰霜新星示例图里按空格搜索「调用子图」，在检查器指定已保存的数学图。左侧未接线的端口使用子图默认值，右侧返回各输出变量最后的值。双击标题打开子图。

数学图按需调用。同一次调用中多个输出共享采样结果，不同调用节点各自使用独立变量表。编辑预览不会执行子图或随机采样。冰霜新星示例只演示编辑，未提供技能执行器。

### 求值策略

「随机数」的最小值、最大值和种子都支持端口旁编辑、检查器编辑和接线。范围默认 0 到 1，填反会自动交换，相等时直接返回该值并跳过抽样。种子为整数，-1 沿用 Unity 全局随机源，0 及以上使用独立的 System.Random 序列。固定种子时，不同节点和不同子图调用位置分别推进各自的序列，同种子同调用顺序可复现。

连续抽样时复用同一个 `GraphEvaluationContext`。`BeginRound()` 清除本轮缓存，保留序列进度。更换种子或新建上下文从头开始。无上下文的 `MathWorkflow.Run(graph)` 每次都新建上下文。资产只保存范围和种子，交换数据使用 Unity v3 文档。

在数学图中搜索「随机数」，将输出接到两个 Log 或两个输出变量的 Set。每次 `MathWorkflow.Run` 抽取一次，两处读到相同的值。选择父图的「调用子图」节点，在检查器设置求值策略。

| 策略 | 何时复用 |
| --- | --- |
| 自动推导 Auto | 默认。按子图实际读取的输出推导，嵌套时每次调用优先于每轮一次，其余按纯函数处理。 |
| 纯函数 Pure | 本轮内复用同一调用节点上一次相同输入的结果。手动选择会覆盖子图内部的采样策略。 |
| 每轮一次 PerRound | 固定本轮第一次成功执行的结果，即使输入变化也复用，直到 `BeginRound()`。 |
| 每次调用 PerCall | 在每次调用首次取值时执行，一次调用中的多个输出共享结果。 |

普通节点用 `.Output<float>("Value", EvaluationPolicy.PerCall)` 声明采样输出。纯计算使用 `EvaluationPolicy.Pure`，未声明策略的输出继续逐次读取，在子图内保守推导为 PerCall。可变变量总是读取当前值。普通节点的缓存按端口区分，子图的缓存按调用节点区分。

在同一个 `GraphEvaluationContext` 上可多次调用 `MathWorkflow.Run`。自行读端口时用 `using (context.BeginCall()) { ... }` 将多次读取归入一次调用，嵌套作用域沿用外层边界。未分组的每次根读取都算独立调用。图结构或配置发生变化后调用 `BeginRound()` 清空缓存并重新注入输入。

父图记录上次确认的端口。子图保存后自动同步兼容变更。变量改名保留连线，删除、改类型或改变方向涉及断线时，在父图检查器点击「同步端口」确认，可撤销。调用深度上限为 32，禁止循环引用。请使用 Unity 原生资产保存，JSON 交换文档不支持子图引用。

其他图类型可在节点注册表中注册 `SubGraphNodeDefinition` 作为调用方。作为被调用方时，资产实现 `ISubGraphAsset`，图处理器实现 `ISubGraphRunner`，使用传入的求值上下文执行并写回输出变量。

## 通用图编辑

使用 Unity 的 Assets → Create → Atom → Graph → 关系图 创建无需执行器的图。节点库按注册表过滤，检查器支持名称、开关和优先级。关系图可以存在双向连接。示例数学图单独提供求值与追踪。

| 位置 | 职责 |
| --- | --- |
| Core | 模型、端口与连线、图副本、注册参数、事务、结构校验、诊断 |
| Dataflow | 可选的数据流取值扩展、轮内缓存和追踪 |
| UnityEX | 窗口、资产生命周期、批处理与内置关系图 |
| Examples/MathExample | 数学运算、输出、必需输入校验和禁止环路的规则 |

图处理器重写 `NodeDefinitions` 即可使用节点库、检查器、参数编辑、撤销重做和批量编辑。`GraphWorkflow.Inspect` 检查结构，`graph.Validate()` 在结构有效时追加注册的 `GraphValidator` 业务规则。`GraphDiagnostics.Check` 还会运行诊断规则。需要交换 v3 文档时，在 `new GraphNodeRegistry("math")` 中指定稳定的类型标识，导入和导出都需注册 `IGraphDocumentReader`。业务执行命令由 `IGraphOperations` 单独提供。`GraphTransaction.Apply(model, edits, g => g.Validate())` 在独立副本上提交完整批次。窗口、CLI 和 C# 通过 GraphEditCommand 共用 add、remove、move、set、connect、disconnect、insert、setMany。画布一次手势可暂时缺少业务输入。GraphView.Context.Apply(edits) 将完整批次作为单个撤销项，失败回滚后保留原有重做记录。脚本可以用 replay 回放事务和撤销重做。分组和便签仍使用编辑器命令。

在长期运行的无界面宿主中，创建 GraphEditSession 管理文档历史。实时编辑会触发图事件，验证失败时会发送对应的反向变更。需要隔离中间事件时使用 GraphTransaction.Apply，在成功后发布返回的副本。

## 写入与故障恢复

先构建初始图，再创建 `GraphEditDocument`。活动文档的节点、端口、连线及分组结构通过 `Session.Execute` 修改。独立会话允许在第一次编辑之前装配初始图，清空历史后仍保留写入保护。模型保留公开序列化字段，直接写入原始字段会绕开历史。宿主应在外部修改后调用 `InvalidateHistory()`，结构发生变化时重新加载图。

重绑变量使用 `GraphVariables.Rebind(session, node, variableId)`。只接受类型兼容且符合读写权限的目标。独立 .NET 宿主用 `InternalColor` 表示颜色，四维向量用 `System.Numerics.Vector4`。V3 仍按四个分量和变量类型交换。声明式可变端口使用 `GraphEdit.AddDynamicPort` 和 `GraphEdit.RemoveDynamicPort`，差异报告用 `reorderDynamicPorts` 表示共有端口顺序变化，`setPort` 表示端口定义或标签变化，`addInstancePort` 和 `removeInstancePort` 表示实例端口增删。

组合命令在失败时反向补偿已完成的操作，宿主自定义命令负责自行恢复失败步骤的内部修改。回滚、撤销或重做失败时检查 `Session.IsFaulted` 和 `FaultReason`。此时保存与继续编辑均被阻止，保留原资产，关闭工作副本后重新加载上次保存的版本。未保存的内容不会自动恢复。

## 独立只读预览

在 Unity 的 Project 窗口右键图资产，选择「Atom Graph → 只读预览」。在 Editor 代码中引入 `Atom.GraphProcessor.Editors` 后也可以直接打开。预览与编辑窗口可以同时查看同一张图，分别管理选择和视口。预览只显示快照，不创建编辑会话，不执行图逻辑，也不挂载业务编辑器和可写控件。

```csharp
// asset 可替换为 Graph 或 BaseGraphProcessor。查看尚未保存的工作图时传入处理器。
var preview = GraphPreviewWindow.Open(asset);
preview.Refresh();

// 其他模块只需提供稳定的节点 ID、标题、位置和连线。详情和端口名称可省略。
var data = new GraphPreviewData("任务流程")
    .AddNode(1, "准备", new Vector2(0, 0), "检查材料")
    .AddNode(2, "执行", new Vector2(300, 0))
    .Connect(1, 2, "完成", "开始");
var window = GraphPreviewWindow.Open(data);
data.AddNode(3, "结束", new Vector2(600, 0)).Connect(2, 3);
window.Refresh();
```

默认按实例复用预览窗口。传入 `GraphWindowMode.PerType` 可按类型复用，自建的 `GraphPreviewData` 共用同一类型。再次打开或点击「刷新」会重新读取源数据。模块需要替换整张图时调用 `window.Refresh(newData)`，保留视口和仍存在的选中节点。重复 ID、无效坐标和缺失端点会抛出 `ArgumentException`，原预览保持不变。脚本重载后资产可以继续刷新，内存图保留最后一份快照，需要模块重新绑定数据源。

## 编辑器功能配置

完整图编辑器是 `GraphEditorElement : VisualElement`。独立窗口通过 `BaseGraphWindow.Open(asset)?.Editor` 访问它。嵌入已有 UI Toolkit 容器时，直接添加组件。

~~~csharp
var editor = new GraphEditorElement(new GraphEditorOptions { Toolbar = false, StatusBar = false });
container.Add(editor);
editor.LoadFromGraphAsset(asset);

var preview = new GraphEditorElement(new GraphEditorOptions { ReadOnly = true });
container.Add(preview);
preview.LoadFromGraphAsset(asset);
~~~

同一宿主中的组件分别管理编辑会话、快捷键和布局。监听 `DirtyChanged` 处理保存提示，监听 `Notification` 显示消息。临时移除保留会话，永久移除前先处理未保存修改，再调用 `Dispose()`。清空当前文档使用 `ClearDocument()`。`Blackboard`、`CanvasTools`、`Toolbar` 和 `StatusBar` 可独立关闭。

在业务组件中重写 `ConfigureEditor`。普通编辑窗口默认启用检查器、节点库和节点大纲。每次绑定图时读取配置，未启用的面板不会注册到工具栏、菜单和快捷键，也不会从布局中打开。原有停靠偏好保留到下次启用。

```csharp
protected override void ConfigureEditor(GraphEditorOptions options)
{
    options.Inspector = true;
    options.NodeLibrary = false;
    options.Outline = false;
}
```

禁用节点库会同时移除普通画布的添加节点、端口搜索和在线上插入入口。可编辑投影仍使用业务窗口自己的创建逻辑。投影图在 `ConfigureEditor` 中设置 `Title` 和 `Icon`，重写 `BuildToolBar` 时先调用 `base.BuildToolBar()`，再追加业务按钮。

只读投影保留原生工具栏、图标与图名。启用检查器后，菜单和工具栏均提供「检查器」开关。右键 Tab 可停靠左侧、停靠右侧或关闭，也可拖动换侧。只读布局与可编辑布局分别保存。

两种模式共用检查器构建流程和属性绘制回调。只读模式在构建后统一调用 `inspectorBody.contentContainer.SetEnabled(false)`，保留调宽和滚动操作。动态添加的自定义控件继承禁用状态。框架同时限制画布编辑、保存和编辑会话写入。自定义绘制应只读取数据，避免在绘制回调里直接修改业务对象。

## Unity 编辑器窗口

每次调用 `Open` 时可以指定窗口复用方式。双击资产、打开子图和省略模式时默认按实例打开。

```csharp
BaseGraphWindow.Open(asset, GraphWindowMode.PerInstance); // 每个资源实例一个窗口
BaseGraphWindow.Open(asset, GraphWindowMode.PerType);     // 同类资源共用一个窗口
```

两种模式都优先聚焦目标实例的已有窗口。按类型打开其他资源时，匹配具体资产类型和图模型类型。内存图按模型类型单独复用。已有多个同类窗口时优先使用当前聚焦的匹配窗口，其他窗口保持打开。切图前会检查未保存修改，取消时返回 `null` 并保留原文档。

业务窗口可调用 `PingNode(id)` 将节点居中并短暂高亮，目标不存在时返回 false。使用 `CreateNodeLink(id)` 创建导航按钮，单击保留选择、缩放与检查器，双击选中并显示目标属性。黑板引用计数单击依次定位，双击选中全部引用。

`BaseGraphWindow` 管理独立窗口生命周期和复用。覆盖 `CreateEditor()` 返回业务组件。节点通过 `Owner.Context.Editor` 访问当前组件，扩展回调同样接收组件。业务组件可以重写 `BeforeLoad`、`AfterLoad`、`BuildToolBar`、`AddNodeProperties` 和 `Save`。要保留默认界面和保存校验，请调用对应的基类实现。通过 `GraphView.Context.Session` 修改文档，切图后重新获取当前会话。

| 生命周期 | 控制器 | 职责 |
| --- | --- | --- |
| 窗口 | GraphDocumentController | 读取资产、切图确认、版本检查和保存 |
| 窗口根元素 | GraphShortcutController | 捕获全窗口快捷键，输入框失焦提交后再执行保存或历史操作 |
| 当前图 | GraphToolbarController、GraphPanelController | 工具栏、诊断状态、侧栏、画布工具和大纲 |
| 当前图 | GraphInspectorController、GraphVariableController、GraphLibraryController | 检查器与编辑草稿、黑板、节点库与端口搜索 |
| 当前图 | GraphPreviewController、GraphSelectionController | 编辑差异预览、选中与定位 |

切图时，窗口先关闭弹层、取消定时刷新、解除事件订阅，再释放旧上下文。新增延迟操作时，应捕获发起操作的视图或上下文，执行前确认它仍属于当前文档。同一资产重新加载也会创建新的编辑会话。

打开图资产时，窗口从资产读取独立工作副本。通过关联组件打开时也使用资产副本，组件运行中的图保持独立。保存会写入单独的快照，后续编辑、撤销或重做仍只作用于工作副本。没有关联资产时，直接传入的图处理器仍按实例编辑。

### 编辑文档与保存

同一张图只能由一个窗口编辑。重复打开同一资产或工作模型时聚焦原窗口，保留未保存的内容、选择和撤销记录。显式重新加载资产才会替换副本。另存为成功后，原资产可在其他窗口独立打开。

用 `using var document = new GraphEditDocument(processor);` 持有文档，通过 `document.Session` 编辑。每个工作模型仅允许一份活动文档和一个写入会话。关闭文档时释放自动创建的会话，宿主提供的会话仍由宿主释放。无编辑需求的运行时图无需创建文档。统一使用 GraphDocumentV3 交换文档。

- 在文档所属线程串行操作。HistoryChanged、Changed 通知期间只读，禁止重入编辑。监听异常通过 NotificationFailed 报告，LastNotificationError 保留最近的异常。自定义宿主写入前记录 Revision，成功后调用 MarkSaved(revision)，过期保存点会被拒绝。
- Ctrl+S 保存，首次保存和 Ctrl+Shift+S 另存为都要求一个未占用的 Assets 路径。另存为成功后保留工作图和历史，后续保存指向新资产。已有图默认沿用原资产类型。无资产时按图类型名加 Asset 查找，业务窗口可重写 NewGraphAssetType 显式指定。
- 外部更新或存在尚未写盘的资产改动时阻止覆盖，可查看差异、另存为，或从 Atom Graph 菜单重新加载。非交互调用使用 TrySave 和 TrySaveAs，失败时通过 out error 返回原因。
- 未持久化的 Unity 资产按首次保存处理。TrySave 会返回失败并保留修改标记，调用 TrySaveAs 指定新文件。非 Unity 的 IGraphAsset 由宿主实现持久化。
- 活动图上的框架命令必须走 Session.Execute、Undo、Redo。直接调用命令的 Execute 或 Undo 会返回失败。GraphTransaction.Apply 和 Session.Preview 在第一步前绑定副本中的节点、端口和连线，批次内删除并重建同名对象不会恢复旧引用。ApplyOwned 仅用于独占草稿，失败后丢弃草稿。

## 节点版本和动态端口

在冰霜新星图的节点库选择「测试 / 动态端口测试」。连接「技能系数」的数值到 A，B 和结果会一起变为 Single。最后一条类型约束断开后恢复通配。限幅关闭时隐藏未接线的上限，已有连线保留并标明停用，重新开启立即恢复。底部按钮添加数值输入或执行分支，端口旁的减号连同该端口的连线一起删除，可撤销。该示例仅演示编辑交互。

- 在独立 NodeDefinition 中声明稳定 Key 和正整数 Version。节点类型、参数和端口采用当前声明的名称。
- 只接受 v3 图文档，节点 nodeVersion 缺省为 1，必须与节点声明一致。版本不匹配、原始类型不可读或连线缺失时禁止覆盖。
- Graph 持有视口、节点、连线、分组、变量和便签。Graph.data 保存 GraphData 子类，例如行为树入口。IGraphAsset.GraphType 返回业务数据类型。使用 new Graph(new SampleGraph()) 创建图，调用 CreateProcessor() 装配处理器。
- 节点处理器仍按业务数据类型注册，构造函数接收 GraphNode。通过 Record 访问身份与坐标，通过 Model 访问业务数据。新建记录使用 graph.CreateRecord(id, data, position) 或 registry.CreateRecord(id, data, position)，创建时写入类型键和版本。无声明的数据使用类型全名和版本 1。加载、粘贴和撤销重插只校验已有身份。脚本缺失、身份无效或版本不匹配时跳过业务工厂和声明装配，按原始标题及端口快照只读展示。缺少快照的端点仅在处理器中占位。恢复匹配的声明并重新加载后才能保存。
- 连线 ID 在图内唯一。新建与粘贴由图处理器分配，V3 导入先保留显式 ID，再为省略 ID 的记录分配。手工组装一批连线时先用 new GraphConnectionIds(graph.connections) 登记已有 ID，再为每条新连线调用 Allocate()。
- GraphNode 保存 ID、坐标、类型键、版本、标题和有序的 ports 列表。GraphNode.data 只存业务字段。节点处理器通过 Record 访问结构，通过 Model 编辑业务数据。声明和视图按业务类型注册。
- GraphConnection 持有独立 ID 和端点，列表顺序决定分支顺序。普通连线的 data 为空。需要自定义连线时，图处理器声明 ConnectionDataType、ConnectionKey、ConnectionVersion 并实现 CreateConnectionData。FSM 在 GraphConnectionData 中保存转换条件。
- 仅业务数据使用 SerializeReference。缺失脚本时，记录本身仍保留 ID、位置及端点。出现身份、版本或引用错误时阻止写入。独立宿主通过 CreateSaveSnapshot() 校验并生成独立副本。
- 在端口声明后用 When 指定无副作用的条件。停用不释放连线占用，数据流不会通过停用连接读取数据。自定义执行器应检查连接的 IsActive。WildcardInput 和 WildcardOutput 按节点内的组名联动，要求具体类型一致，暂不连接两个通配端口。
- GraphPort 保存稳定 ID、名称、说明、类型键、方向、容量和执行或数据标识。Static 来自声明，Dynamic 来自可变端口模板，Instance 由用户手工添加，Managed 由处理器、节点工厂或子图接口维护。只有 Instance 可通过 RemoveInstancePort 删除，子图接口仅由 BindSubGraphCommand 同步。默认值、条件和求值委托不写入快照。
- 加载时按 ID 绑定。删除静态端口声明后，未接线的旧端口从工作副本移除，已接线的保留为孤立端口。缺失业务脚本时保留所有已保存端口。编辑器用红色虚线显示隔离连线，右键端口可定位对端、逐条恢复、重映射或断开异常连接，也可按端口整体处理。重复连线只激活首条，单连接端口容量冲突时全部隔离。若连线有端点标识却缺少端口快照，按方向显示 Unknown 占位，禁止执行。修复可撤销。恢复脚本后重新加载会按当前声明重新绑定。
- 子图只在 GraphNode.ports 中保存 Managed 端口，变量 ID 对应端口 ID。同步接口保留方向、类型和标识一致的端口对象。无效节点、便签和分组保留原始记录，跳过索引并阻止保存，需要修复源数据后重新打开。
- 有效连接保存在 Connections，隔离连线通过 QuarantinedConnections 查看。原始记录仍在 Graph.connections 中。未解决的错误阻止保存，正常编辑仅在显式保存时写回资产。
- DynamicInputs 和 DynamicOutputs 声明可变端口模板。模板使用无冒号的唯一前缀，实例使用前缀和独立 GUID 标识。通过 GraphEdit.AddDynamicPort 和 GraphEdit.RemoveDynamicPort 提交给 Session，撤销恢复原端口和连线顺序。可变端口提供接线能力，默认值使用固定 Input 声明绑定。创建编辑会话后禁止直接增删端口。手工装配且没有节点声明的处理器通过 GraphEdit.AddInstancePort 和 GraphEdit.RemoveInstancePort 编辑实例端口。两类操作共用编辑会话、回滚和撤销逻辑。子图接口由绑定命令同步。
- 端口只能挂在一个节点上。删除后 Owner 置空，撤销恢复原对象、顺序及连线。编辑历史仍引用的节点和端口不能通过旧引用修改或挂载到别处。清空历史、淘汰历史项、丢弃重做分支或关闭会话会释放对应的已移除对象。需要复制时使用独立副本。类型、标识、方向和容量对外只读。通配端口在接线时推导类型，快照保留声明类型。保存会核对端口字典、输入输出列表、所属节点、快照和连线类型。
- 手工实例端口按类型键恢复。内置支持基础标量、object、黑板变量类型和执行信号 ExecutionSignal。自定义类型应在打开图前调用 registry.Converters.RegisterType<T>()。未注册的类型不能通过 AddInstancePort 添加。已有快照中的未知类型和执行标记冲突会保留为占位并阻止保存。

## 增量刷新

订阅 GraphEditSession.Changed 获取 GraphChangeSet。Properties 和 Variables 记录直接变更，AddedNodes、RemovedNodes、MovedNodes 和 Connections 记录实际结构操作。AffectedNodes 包含需要更新计算结果的节点，沿数据输出向下游传播，环路只访问一次。只移动节点不触发求值。撤销和重做按实际写入方向报告。FullRefresh 为真时忽略局部范围，重新读取文档。自定义命令默认走全量刷新。宿主直接改模型后调用 InvalidateHistory。

编辑器预览通过 InvalidatePreview 失效相关的缓存，节点增删时清空预览缓存。该机制要求纯输出只依赖声明的输入、节点参数和变量引用。运行时仍用 BeginRound 划分独立求值轮次。

在仓库根目录运行 dotnet run --project Tools/GraphProcessor/IntegrationTests -c Release，可核对 100、500、1000、5000 节点长链首尾编辑的传播范围和五次采样的中位耗时。此项测量不包含 Unity 绘制。

## 编辑边界与运行时错误处理

- 活动文档中的分组、便签和连线也受写入及撤销历史保护。通过图和会话修改成员，删除后不要借用旧记录创建其他图。撤销会恢复分组和便签的原始顺序。
- 端口、连线、属性及图事件在会话提交或预览更新后派发，回调只能观察。需要继续编辑时，在通知返回后重新校验对象并提交下一条命令。自定义命令直接改动的业务数据仍由命令负责回滚。
- Unity 画布使用资产 GUID 和局部 ID 在 SessionState 中记录平移和缩放。关闭编辑器后恢复资产的初始视口。V3 继续交换初始视口数据。
- 运行时默认保留业务取值异常。将 GraphEvaluationContext.CaptureProviderErrors 设为 true 后，TryRead 返回 false 并通过 LastError 提供原因。已移除的端口不再参与预览。根图同 ID 的新节点从独立状态开始，子图按调用路径延续采样。

## 业务字段与文档完整性

- 在外部节点声明中用 `.Property(n => n.amount)` 注册编辑参数，用 `.Persist(n => n.extra, "extra")` 仅注册持久化字段。后者不提供检查器参数或脚本 set 入口。自定义属性可用 `.Property(n => n.Amount, backingField: nameof(MyNode.storage))` 声明同类型的底层字段，避免差异重复。导入后会核对属性读回值。嵌套和顶层的 [NonSerialized] 字段都不参与持久化比较。
- CLI 与 Unity 导入会在反序列化前检查必填结构、坐标、分量、端口和布尔标记。文档必须提供声明的全部参数，零值和 false 仍然有效。缺字段的旧文件应从完整原始资产重新导出。导出时试读每个节点，无法还原的业务字段会阻止导出。
- 差异报告新增 setGraphData、setNodeData、setConnectionData，parameter 标识字段，节点或连线使用各自的 id。通过 GraphFeatures.Use<GraphFieldComparison> 注册展示比较规则，scope 分为 graph、node、connection 和 parameter。返回 true 视为相同，false 视为变化，null 使用默认深比较。规则仅用于展示。编辑预览、应用前检查和保存验证均使用实际值。预览与校验副本必须和工作图共用同一份节点注册表。请使用当前进程内的两份 Inspect 报告比较，序列化后的报告不保留内部业务快照。
- 保存快照对照图、节点和连线的业务内容及编辑信息，写入前再次检查资产接收的模型。原位写入失败时尝试恢复内存副本，Unity 资产写入本身不保证磁盘事务原子性。

## 编辑会话与属性撤销

- 有业务字段的 GraphData 需要显式注册图级编解码器。GraphDocumentReader<T> 接受编码和解码函数，在 V3 的 graphData 字符串中保存载荷。以 FlowGraph 为例，入口 ID 以十进制字符串保存。无业务字段的图可以省略载荷。缺失编解码器、往返结果不一致或处理器注册表不匹配时拒绝交换，原生资产格式保持不变。
- 节点规则的 accepts 在创建、参数修改和保存时都必须成立。修复旧值可用预览和严格事务，提交后的图必须通过检查。GraphValidator 与显式事务校验回调接收独立副本。使用自定义构造参数的处理器需重写 CreatePreviewProcessor。回调不得通过闭包写入外部对象或修改引用的 Unity 资源。
- 通过 GraphEdit 的 set、setMany 提交列表、字典和嵌套对象时，命令冻结输入，每个目标节点独立持有副本。图报告及 v3 内存文档也保存参数快照。UnityEngine.Object 保留资源引用。直接写入模型字段仍会绕过会话。
- GraphEdit.value 已由字段改为属性，依赖反射读取字段的调用方需改读属性。显式传入 null 可清空允许为空的引用参数，省略 value 不会清空参数。脚本的 JSON 操作文件仍限标量和 null。
- 修改已声明参数的嵌套成员时，先复制父参数再校验并提交。预览默认调用当前处理器接收图模型的公开构造函数。宿主需要注入注册表或其他依赖时，重写 CreatePreviewProcessor，返回使用所传模型副本的同类型处理器。

每份活动文档独占一个 GraphEditSession，在文档所属线程串行调用。处理器可独立运行。Unity 从 GraphView.Context.Session 获取会话。WPF 可将按钮绑定到 Undo、Redo，订阅 HistoryChanged 更新 CanExecute、IsDirty 和历史描述，订阅 Changed 或处理器事件刷新属性。关闭视图时解除订阅。不要将控件捕获到历史命令里。

~~~csharp
var session = new GraphEditSession(graph, historyLimit: 100);
var node = (RelationNode)graph.Nodes[1].Model;
session.SetValue(node, x => x.label, "初稿");
// 在宿主成功写入磁盘之后标记保存点。
session.MarkSaved();
using (var change = session.BeginValueEdit(node, x => x.priority))
{
    change.Update(20);
    change.Update(30);
    change.Commit();
}
session.Undo();
// 此时 IsDirty 为 false，重做后重新变为 true。
session.Redo();
~~~

- SetValue 只接受从当前节点出发的字段或属性链，例如 x => x.Config.Damage。禁止修改基础 ID 和位置，移动用 GraphEdit.Move。外部定义的成员会自动映射到参数名。参数名与成员名不一致时，使用 Execute 的 set 操作或 BeginParameterEdit(nodeProcessor, name)，以调用对应处理器的校验和通知。
- BeginValueEdit 和 BeginParameterEdit 允许在连续交互期间调用 Update，检查返回的 CommandResult，结束时 Commit。Cancel 或未提交即释放会恢复原值。BeginGroup(name) 可以合并多个已执行的命令，命令失败时自动回滚该组。不支持嵌套或同时开启多个编辑范围。
- EditCollection(node, x => x.Items, list => list.RemoveAt(0)) 在独立副本上改集合，以前后快照支持撤销。默认策略适合普通数据类、List 和 Dictionary，成本与目标值大小有关。外部资源、只读集合、共享对象身份或特殊构造规则请传入 IValueSnapshot<T>。Unity 对象保留引用。内置检查器的 Odin 绘制依赖 Unity 可序列化字段及 GUI 变更事件，不包含仅由 Odin 序列化的数据。
- 直接给字段赋值不会自动进入历史。若在会话外替换数据，调用 InvalidateHistory 清除旧历史并标记修改。ClearHistory 保留保存状态。默认最多 100 个历史项，0 表示不限制，recordHistory 设为 false 可关闭记录。历史不会写入图资产。
- Preview 在独立副本上返回 Graph 和 Diff。Execute 默认允许草稿，提交业务批次时传入 `g => g.Validate()`。CLI replay 已复用会话。编辑和撤销重做统一使用 GraphViewContext.Session，每个编辑手势显式提交。

## 安全编辑

- 右键普通连线，选择「在线上插入」和一组输入、输出端口。新节点位于两端中点，原分支次序保留。自定义连线的拆分规则由业务层处理。
- 检查器只在单选时显示属性。多选只列出选中项，保留移动、分组和删除。脚本仍可通过 setMany 批量修改。插入节点先在副本上预览，按 Esc 取消，应用后一次撤销。预览期间节点、注册参数、位置或连线变化会阻止旧预览提交。
- 工具栏「差异」比较关联资产和当前画布。GraphDiff.Between 接收两份 GraphWorkflow.Inspect 快照。范围包括节点 ID 和类型、注册参数、坐标、连线与顺序，还包括黑板、分组、便签、图级业务字段、节点额外字段和自定义连线数据。传入 `layout: false` 忽略坐标、分组和便签。视口不参与比较。差异用于审阅，不能作为命令数组回放。

## 编辑器图标

从图窗口左上角的 **Atom Graph → 图标库** 或 Unity 的 **Tools → Atom Graph → 图标库** 打开。单击预览，复制键或完整的 .Icon(...) 声明。Unity 栏列出当前编辑器可解析的常用图标。下方可以输入其他键，或用对象选择框选择项目内的 Texture2D。

- 内置键继续使用 .Icon("bolt")，log 是 layers 的别名。未找到资源时回退到 graph。
- Unity 类型图标使用 .Icon("unity:GameObject Icon")。项目图片可以直接使用 .Icon("Assets/Art/Icons/Fire.png")，移动文件后要更新路径。
- 资产字符串字段添加 [GraphIcon] 即可通过选择器应用或清空图标。冰霜新星示例的图标字段已接入。选择器不会改写节点声明源文件。
- 自定义键在编辑器域重载后需要重新注册。把下面的代码放入引用 Atom.GraphProcessor.Editor 的 Editor 程序集，将示例路径换成项目内的纹理。随后在节点或端口样式声明中使用 .Icon("skill.fire")。

    using Atom.GraphProcessor.Editors;
    using UnityEditor;

    internal static class SkillIcons
    {
        [InitializeOnLoadMethod]
        private static void Register()
        {
            GraphIconRegistry.Register("skill.fire", "Assets/Art/Icons/Fire.png");
        }
    }

注册支持资源路径和 Texture2D。彩色纹理默认保留原色，单色图标可传 tintable: true。注册键区分大小写，不能覆盖内置键、别名或已有注册。使用 GraphIconRegistry.Unregister 解除注册。运行时节点声明仅保存字符串。


## 示例节点声明

数学、冰霜新星、流程和关系图示例统一通过独立的 `NodeDefinition<TNode>` 描述菜单、分类、颜色、图标、说明、搜索词、端口和参数。图注册表负责装配定义，数据类保存业务字段，处理器负责计算或调度。修改显示名称时应保留已有的类型键、端口 ID 和参数名。

- 数学示例中，`LogNode.cs` 中的 `LogNodeDefinition` 用 `RequiredInput<object>` 接收普通数据。`FloatNode` 提供常量输出，`AddNode` 和 `SubNode` 使用可编辑默认值与计算输出。
- 冰霜新星通过 `DataOutput<T>` 描述由宿主传递的中心点、目标组和数值，不触发数学求值。动态端口示例演示类型联动、条件和可重复端口。
- 流程图用 `ExecutionInput` 和 `ExecutionOutput` 声明可多连的执行端口。关系图通过固定的 `in` 和 `out` 表示引用，名称由业务数据更新。

## 接入约定

通过 GraphNodeRegistry.Define 或独立 NodeDefinition 声明节点。所有业务图统一通过处理器的 NodeDefinitions 提供注册表。节点工厂、端口转换和图能力从 NodeDefinitions 读取，首次创建图时冻结能力配置。仅声明菜单不会自动开启文档导入或运行时执行。节点标题、颜色、提示、搜索关键词和菜单可见性均从声明读取。子图处理器在 ISubGraphCall.Policy 声明求值策略。

端口缓存只使用 `DataflowPort.Policy`。自定义计算节点实现 `IGetPortValue<T>.GetValue(GraphEvaluationContext context, string portName)` 或非泛型版本。节点内复用传入的 `context.Read<T>(input)`，失败会传到根调用。根调用使用 `context.TryRead(input, out T value)` 并检查 `LastError`。外部扩展需迁移签名并重新编译。结果端口由数学图声明。GraphEdit.value 支持类型化标量，GraphBatch.Item.document 使用 GraphDocumentV3，evaluation 由业务执行器决定类型。Unity 批处理使用 export 和 import，C# 使用 GraphBatch.Serialize 和 GraphBatch.Import。

独立 CLI、格式定义和示例见 Atom 主仓库 Tools/GraphProcessor/README.md。通过 kinds 与 catalog relation 可发现命令和参数，Unity 批处理使用 GraphBatch.Execute。

由[NodeGraphProcessor](https://github.com/alelievr/NodeGraphProcessor.git)魔改而来的节点编辑器

MVVM架构

依赖[0.0_Common](https://github.com/HalfLobsterMan/0.0_Common.git)

依赖[Odin Inspector](https://odininspector.com)



> 截图
# ![](ScreenShot_1.png)
# ![](ScreenShot_2.png)

## 外部节点定义

数据类只保存业务值。由图的 `NodeDefinitions` 决定可用节点，每个注册表为每种模型保存一份只读定义。每个节点实例拥有独立的端口、连线和运行状态。

~~~csharp
[Serializable]
public sealed class PriceNode : GraphNodeData
{
    public float amount;
    public string note = "";
}

public sealed class PriceDefinition : NodeDefinition<PriceNode>
{
    protected override void Define(NodeBuilder<PriceNode> node)
    {
        node.Key("price").Menu("商品/价格").Category("常量").Icon("number")
            .Keywords("单价", "price")
            .ConstantOutput(n => n.amount, id: "result", label: "单价", parameter: "value")
            .Property(n => n.note, label: "备注");
    }
}
~~~

在图的注册表中使用 `new GraphNodeRegistry().Register<PriceDefinition>()`。简单节点也可用 `registry.Define<PriceNode>(n => n.ConstantOutput(x => x.amount))`。两种写法任选其一。批量注册时让定义类实现业务标记接口，使用 `registry.Discover<IMyNodeFamily>()` 只发现该范围内的定义。仅从可信宿主加载定义，文档只可引用已注册的键。

- `Key`、端口 ID 和参数名用于持久化。未指定时，节点键取类名，参数名取成员名。重命名成员或类时应显式保留旧标识。
- `Input` 绑定未接线时的默认值，`RequiredInput` 声明无默认值的输入，必连校验由图的规则负责，`Property` 只进入检查器。选择器仅接受直接可写业务成员。
- `ConstantOutput` 由框架直接读取模型，无需专用处理器。`Output<T>` 的计算逻辑由处理器的 `IGetPortValue` 提供。按调用或轮次采样的节点应显式声明对应的策略。
- 端口声明用 `label` 设置显示名，`vertical: true` 将输入放在顶部、输出放在底部，`hideLabel: true` 只隐藏文字。端口 ID 仍用于连线和查找。垂直执行输入省略名称时默认隐藏，传入 `hideLabel: false` 可以直接显示 ID。异常端口始终显示警告。
- 通配端口保留显示名并附加推导类型。动态端口继承模板的方向，可通过 `GraphEdit.AddDynamicPort(node, "branch", label: "命中")` 指定单个分支的显示名。实例端口使用已有的 Direction 指定方向，支持命名参数 `label` 和 `hideLabel`。
- `ExecutionInput` 与 `ExecutionOutput` 创建执行端口，执行顺序由业务调度器控制。可重复添加的端口使用 DynamicInputs 和 DynamicOutputs 声明。
- 通过图的 `CreateProcessor`、`NewNode` 或 `AddNode(model)` 装配节点。手工装配的处理器可用于临时运行。保存时通过独立副本验证手工端口能否按当前宿主规则重建，无法重建时拒绝保存。外部定义的端口不要在处理器构造函数中重复添加。

## 通用属性编辑器

在外部声明中通过可选的 configure 设置属性，不需要给模型添加 UI 特性。Input、ConstantOutput 和 Property 共用配置。

~~~csharp
node.Input("Damage", n => n.damage, "伤害", configure: p => p.Min(0f).Step(.1).Precision(2));
node.Property(n => n.critical, label: "允许暴击", configure: p => p.Order(1));
node.Property(n => n.multiplier, label: "倍率", configure: p => p.Group("暴击设置").Order(2)
    .VisibleWhen(n => n.critical).Range(1f, 10f).Step(.01).Tooltip("暴击时生效"));
node.Property(n => n.note, label: "备注", configure: p => p.Multiline().Validate(s => s.Length <= 120, "备注过长"));
~~~

- Min、Max、Range 和 Validate 在 Core 的 Parameter.Normalize 校验，适用于注册参数写入、会话拖动和批量命令。校验委托应无副作用，可重复执行。默认值和已保存的数据应满足规则，添加更严格的规则前请迁移旧值。直接写模型字段不会触发校验。
- VisibleWhen 和 EnabledWhen 控制值控件，不改变图拓扑或清空隐藏值。已连接输入保留来源和断开操作。Group、Order 用于检查器高级配置，端口按声明顺序排列。
- Step 是每像素拖动的数值变化量，适用于 int、float、double。Precision 控制浮点控件的小数位。long 使用原生 LongField，保留整数精度。
- Unity 端按类型注册工厂。例如在构建视图前调用 PropertyEditorRegistry.Default.Register<float>(c => new FloatField(c.Label) { isDelayed = true })。也可以给 GraphViewContext.Editors 分配独立注册表，只影响该上下文之后新建的控件。工厂每次返回新的 BaseField<T>，依据 Mode 区分端口、检查器和黑板，框架负责读写和刷新。Vector2、Vector3、Vector4 在黑板独占一行，支持直接输入和拖动分量调值，与检查器同步。

### 复杂属性与自定义控件

用 node.Property(n => n.effects, label: "附加效果") 声明列表或嵌套对象。右侧内置检查器优先查找 RegisterComposite<T> 注册的复合控件，再匹配原生字段和枚举、资源引用。其余支持的复杂类型交给 Odin 单独绘制。画布中不会创建 Odin 属性树。

复合控件在创建视图前注册。示例中的 EffectConfig 是项目自己的可序列化配置类。

~~~csharp
PropertyEditorRegistry.Default.RegisterComposite<EffectConfig>((info, draft) =>
{
    var root = new VisualElement();
    var count = new IntegerField(info.Label) { isDelayed = true };
    root.Add(count);
    void Refresh() => count.SetValueWithoutNotify(((EffectConfig)draft.Value)?.count ?? 0);
    draft.Refreshed += Refresh;
    Refresh();
    count.RegisterValueChangedCallback(e =>
    {
        var value = (EffectConfig)draft.Value ?? new EffectConfig();
        value.count = e.newValue;
        if (!draft.Submit(value)) Debug.LogWarning(draft.Error);
    });
    return root;
});
~~~

- 只修改 draft.Value 中的工作副本。连续操作使用 Submit(value, continuous: true)，结束时 Commit()，放弃时 Cancel()。撤销、重做、校验失败后从 Refreshed 重新取值。需要清理外部资源时订阅 Disposed。
- 复杂属性按整个属性做深快照，UnityEngine.Object 保留引用。避免在属性中持有指向其他节点的对象引用或原生句柄。引用跨属性共享时请采用稳定 ID。
- Odin 绘制能力与资产持久化分开。Unity 默认支持符合序列化规则的嵌套字段、列表及带 SerializeReference 的多态字段。普通 Dictionary 不随默认 Unity 资产保存。需要持久化时可声明 public Atom.Unity.SerializableDictionary<string, int> damage = new()。它继承 Dictionary，由 Unity 回调在保存和读取时转换为键值对列表，键和值应符合 Unity 字段序列化规则。重复键保留最后一项，空引用键会跳过。只注册 C# 属性不会自动使其可序列化。编辑器不更改旧资产格式。
