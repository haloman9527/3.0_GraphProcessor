# GraphProcessor

## 通用图编辑

使用 Unity 的 Assets → Create → Atom → Graph → 关系图 创建无需执行器的图。节点库按注册表过滤，检查器支持名称、开关和优先级。关系图可以存在双向连接。示例数学图单独提供求值与追踪。

| 位置 | 职责 |
| --- | --- |
| Core | 模型、端口与连线、图副本、注册参数、事务、结构校验、诊断 |
| Dataflow | 可选的数据流取值扩展、轮内缓存和追踪 |
| UnityEX | 窗口、资产生命周期、批处理与内置关系图 |
| Examples/MathExample | 数学运算、输出、必需输入校验和禁止环路的规则 |

图处理器通过 IGraphProfile 声明 Kind、Registry 和 Validate。IGraphExporter 提供可选导出，IGraphOperations 提供可选业务命令。只有实现这些接口的图才获得相应批处理能力。已有图仍可用 GraphWorkflow.Inspect 读取拓扑。GraphTransaction.Apply 在独立模型上编辑并返回副本，批量修改请传入对应的业务校验器。窗口、CLI 和 C# 通过 GraphEditCommand 共用 add、remove、move、set、connect、disconnect、layout、insert、replace、setMany。画布一次手势可暂时缺少业务输入。GraphView.Context.Apply(edits) 将完整批次作为单个撤销项，失败回滚后保留原有重做记录。脚本可以用 replay 回放事务和撤销重做。分组、便签、背景区域仍使用编辑器命令。

在长期运行的无界面宿主中，创建 GraphEditSession 管理文档历史。实时编辑会触发图事件，验证失败时会发送对应的反向变更。需要隔离中间事件时使用 GraphTransaction.Apply，在成功后发布返回的副本。

## 写入与故障恢复

先构建初始图，再创建 `GraphEditDocument`。活动文档的节点、端口、连线及分组结构通过 `Session.Execute` 修改。独立会话允许在第一次编辑之前装配初始图，清空历史后仍保留写入保护。模型保留公开序列化字段，直接写入原始字段会绕开历史。宿主应在外部修改后调用 `InvalidateHistory()`，结构发生变化时重新加载图。

重绑变量使用 `GraphVariables.Rebind(session, node, variableId)`。只接受类型兼容且符合读写权限的目标。独立 .NET 宿主用 `InternalColor` 表示颜色，四维向量用 `System.Numerics.Vector4`。V3 仍按四个分量和变量类型交换。声明式可变端口使用 `GraphEdit.AddPin` 和 `GraphEdit.RemovePin`，差异报告用 `reorderPins` 表示共有端口顺序变化。

组合命令在失败时反向补偿已完成的操作，宿主自定义命令负责自行恢复失败步骤的内部修改。回滚、撤销或重做失败时检查 `Session.IsFaulted` 和 `FaultReason`。此时保存与继续编辑均被阻止，保留原资产，关闭工作副本后重新加载上次保存的版本。未保存的内容不会自动恢复。

## Unity 编辑器窗口

业务窗口可调用 `PingNode(id)` 将节点居中并短暂高亮，目标不存在时返回 false。使用 `CreateNodeLink(id)` 创建导航按钮，单击保留选择、缩放与检查器，双击选中并显示目标属性。黑板引用计数单击依次定位，双击选中全部引用。

`BaseGraphWindow` 负责窗口生命周期、装配控制器和业务扩展入口。业务窗口仍可重写 `BeforeLoad`、`AfterLoad`、`BuildToolBar`、`AddNodeProperties` 和 `Save`。要保留默认界面和保存校验，请调用对应的基类实现。通过 `GraphView.Context.Session` 修改文档，切图后重新获取当前会话。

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

用 `using var document = new GraphEditDocument(processor);` 持有文档，通过 `document.Session` 编辑。每个工作模型仅允许一份活动文档和一个写入会话。关闭文档时释放自动创建的会话，宿主提供的会话仍由宿主释放。无编辑需求的运行时图无需创建文档。GraphDocument 和 GraphDocumentV3 继续用于数据交换。

- 在文档所属线程串行操作。HistoryChanged、Changed 通知期间只读，禁止重入编辑。监听异常通过 NotificationFailed 报告，LastNotificationError 保留最近的异常。自定义宿主写入前记录 Revision，成功后调用 MarkSaved(revision)，过期保存点会被拒绝。
- Ctrl+S 保存，首次保存和 Ctrl+Shift+S 另存为都要求一个未占用的 Assets 路径。另存为成功后保留工作图和历史，后续保存指向新资产。已有图默认沿用原资产类型。无资产时按图类型名加 Asset 查找，业务窗口可重写 NewGraphAssetType 显式指定。
- 外部更新或存在尚未写盘的资产改动时阻止覆盖，可查看差异、另存为，或从 Atom Graph 菜单重新加载。非交互调用使用 TrySave 和 TrySaveAs，失败时通过 out error 返回原因。
- 未持久化的 Unity 资产按首次保存处理。TrySave 会返回失败并保留修改标记，调用 TrySaveAs 指定新文件。非 Unity 的 IGraphAsset 由宿主实现持久化。
- 活动图上的框架命令必须走 Session.Execute、Undo、Redo。直接调用命令的 Execute 或 Undo 会返回失败。GraphTransaction.Apply 和 Session.Preview 在第一步前绑定副本中的节点、端口和连线，批次内删除并重建同名对象不会恢复旧引用。ApplyOwned 仅用于独占草稿，失败后丢弃草稿。

## 节点版本和动态端口

在冰霜新星图的节点库选择「测试 / 动态端口测试」。连接「技能系数」的数值到 A，B 和结果会一起变为 Single。最后一条类型约束断开后恢复通配。限幅关闭时隐藏未接线的上限，已有连线保留并标明停用，重新开启立即恢复。底部按钮添加数值输入或执行分支，端口旁的减号连同该端口的连线一起删除，可撤销。该示例仅演示编辑交互。

- 在独立 NodeDefinition 中声明稳定 Key、FormerKey、Version、ParameterAlias、PortAlias 和逐版 Migrate。别名参数顺序为旧名、新名。版本从 1 开始，每次迁移一步，空缺或冲突会拒绝注册。迁移函数只应读写 NodeMigration 提供的参数副本。用注册项的 Create 创建新节点，手工构造未标版本的模型作为历史图载入时按 v1 处理。
- 通用 GraphDocument 和 GraphDocumentV3 使用可选 nodeVersion、pins 字段，v1 节点省略版本。原生 Unity 读取发生在迁移之前，字段和脚本更名仍需使用 FormerlySerializedAs、MovedFrom 或兼容脚本。读取过程中升级工作副本，资产对比列出升级记录，显式保存后写回。保存时记录节点索引，脚本缺失时按可信索引展示位置和关联线索。原始类型不可读、迁移失败或连线缺失时禁止覆盖。无法从旧索引推断丢失的业务参数。
- 在端口声明后用 When 指定无副作用的条件。停用不释放连线占用，数据流不会通过停用连接读取数据。自定义执行器应检查连接的 IsActive。WildcardInput 和 WildcardOutput 按节点内的组名联动，要求具体类型一致，暂不连接两个通配端口。
- VariableInputs 和 VariableOutputs 声明可变端口模板。模板使用无冒号的唯一前缀，实例使用前缀和独立 GUID 标识。通过 GraphEdit.AddPin 和 GraphEdit.RemovePin 提交给 Session，撤销恢复原端口和连线顺序。可变端口提供接线能力，默认值使用固定 Input 声明绑定。

## 增量刷新

订阅 GraphEditSession.Changed 获取 GraphChangeSet。Properties 和 Variables 记录直接变更，AddedNodes、RemovedNodes、MovedNodes 和 Connections 记录实际结构操作。AffectedNodes 包含需要更新计算结果的节点，沿数据输出向下游传播，环路只访问一次。只移动节点不触发求值。撤销和重做按实际写入方向报告。FullRefresh 为真时忽略局部范围，重新读取文档。自定义命令默认走全量刷新。宿主直接改模型后调用 InvalidateHistory。

编辑器预览通过 InvalidatePreview 失效相关的缓存，节点增删时清空预览缓存。该机制要求纯输出只依赖声明的输入、节点参数和变量引用。运行时仍用 BeginRound 划分独立求值轮次。

在仓库根目录运行 dotnet run --project Tools/GraphProcessor/IntegrationTests -c Release，可核对 100、500、1000、5000 节点长链首尾编辑的传播范围和五次采样的中位耗时。此项测量不包含 Unity 绘制。

## 编辑会话与属性撤销

- 通过 GraphEdit 的 set、setMany 提交列表、字典和嵌套对象时，命令冻结输入，每个目标节点独立持有副本。图报告及 v1、v3 内存文档也保存参数快照。UnityEngine.Object 保留资源引用。直接写入模型字段仍会绕过会话。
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

- SetValue 只接受从当前节点出发的字段或属性链，例如 x => x.Config.Damage。禁止修改基础 ID 和位置，移动用 GraphEdit.Move。外部定义的成员会自动映射到参数名。旧版手写参数的名称与成员不一致时，使用 Execute 的 set 操作或 BeginParameterEdit(nodeProcessor, name)，以调用对应处理器的校验和通知。
- BeginValueEdit 和 BeginParameterEdit 允许在连续交互期间调用 Update，检查返回的 CommandResult，结束时 Commit。Cancel 或未提交即释放会恢复原值。BeginGroup(name) 可以合并多个已执行的命令，命令失败时自动回滚该组。不支持嵌套或同时开启多个编辑范围。
- EditCollection(node, x => x.Items, list => list.RemoveAt(0)) 在独立副本上改集合，以前后快照支持撤销。默认策略适合普通数据类、List 和 Dictionary，成本与目标值大小有关。外部资源、只读集合、共享对象身份或特殊构造规则请传入 IValueSnapshot<T>。Unity 对象保留引用。Odin 检查器兼容路径依赖 Unity 可序列化字段及 GUI 变更事件，不包含仅由 Odin 序列化的数据。
- 直接给字段赋值不会自动进入历史。若在会话外替换数据，调用 InvalidateHistory 清除旧历史并标记修改。ClearHistory 保留保存状态。默认最多 100 个历史项，0 表示不限制，recordHistory 设为 false 可关闭记录。历史不会写入图资产。
- Preview 在独立副本上返回 Graph 和 Diff。Execute 默认允许草稿，提交业务批次时传入 g => ((IGraphProfile)g).Validate(false)。CLI replay 已复用会话。GraphViewContext.CommandService 现在通过 ICommandService 转发，FrameEnd 仅用于兼容旧调用。

## 布局与安全编辑

- 工具栏「布局」整理全图，多选后右键可只整理选区。按连线分层，环内节点同列，同层按数字 ID 排列。以选区最小坐标为起点，采用 300 × 180 固定间距。宽节点和选区外节点可能重叠。
- 右键普通连线，选择「在线上插入」和一组输入、输出端口。新节点位于两端中点，原分支次序保留。自定义连线的拆分规则由业务层处理。
- 右键节点选择「替换节点…」，可搜索、收藏和筛选候选。悬停时在原位预览，绿线表示保留，黄线表示待映射，红色虚线表示无兼容目标。Esc 取消。
- 替换保留 ID、位置和分组。已连接端口依次按稳定 ID、显示名、端口别名和唯一兼容目标匹配，检查方向、执行或数据类型、容量和条件。参数按注册名或别名及相同类型迁移。未注册字段需要业务迁移。兼容性标记仅覆盖已连接端口及注册参数，最终提交前还会在独立副本上校验。
- 部分兼容时手动选择目标端口及注册参数，确认后才会舍弃未匹配项。映射以端口为单位，同一端口的多条线一起保留或断开。不兼容候选默认隐藏。每次应用只占一步历史。
- 无界面宿主可用 `GraphReplacementService.Analyze(source, typeKey, ports, parameters)` 分析，传入的映射值为 null 时表示明确放弃。通过 `plan.BuildEdit()` 生成命令，有损计划需显式传入 `confirmLoss: true`，再交给编辑会话预演和执行。
- 检查器只在单选时显示属性。多选只列出选中项，保留移动、分组、删除和选区布局。脚本仍可通过 setMany 批量修改。上述布局、替换与插入先在副本上预览，按 Esc 取消，应用后一次撤销。预览期间节点、注册参数、位置或连线变化会阻止旧预览提交。
- 工具栏「差异」比较关联资产和当前画布。GraphDiff.Between 接收两份 GraphWorkflow.Inspect 快照。范围包括节点 ID 和类型、注册参数、坐标、连线与顺序，排除分组、便签、背景和其他自定义数据。差异用于审阅，不能作为命令数组回放。

## 示例节点声明

数学、冰霜新星、流程和关系图示例统一通过独立的 `NodeDefinition<TNode>` 描述菜单、分类、颜色、图标、说明、搜索词、端口和参数。图注册表负责装配定义，数据类保存业务字段，处理器负责计算或调度。修改显示名称时应保留已有的类型键、端口 ID 和参数名。

- 数学示例中，`LogNode.cs` 中的 `LogNodeDefinition` 用 `RequiredInput<object>` 接收普通数据。`FloatNode` 提供常量输出，`AddNode` 和 `SubNode` 使用可编辑默认值与计算输出。
- 冰霜新星通过 `DataOutput<T>` 描述由宿主传递的中心点、目标组和数值，不触发数学求值。动态端口示例演示类型联动、条件和可重复端口。
- 流程图用 `ExecutionInput` 和 `ExecutionOutput` 声明可多连的执行端口。关系图通过固定的 `in` 和 `out` 表示引用，名称由业务数据更新。

## 兼容性

缓存标记移到 DataflowPort。GetConnectionValue 和 GetConnectionValues 改为扩展方法，沿用 Atom.GraphProcessor 命名空间，已有二进制调用方需重新编译。结果端口由数学图声明。GraphEdit.value 支持类型化标量，GraphBatch.Item.document 与 evaluation 按图类型返回 object，C# 调用方应检查结果类型。通用文档只包含注册字段、节点位置和拓扑。

独立 CLI、格式定义和示例见 Atom 主仓库 Tools/GraphProcessor/README.md。通过 kinds 与 catalog relation 可发现命令和参数，Unity 批处理使用 GraphBatch.Execute。

由[NodeGraphProcessor](https://github.com/alelievr/NodeGraphProcessor.git)魔改而来的节点编辑器

MVVM架构

依赖[0.0_Common](https://github.com/HalfLobsterMan/0.0_Common.git)

依赖[Odin Inspector](https://odininspector.com)



> 截图
# ![](ScreenShot_1.png)
# ![](ScreenShot_2.png)

## 外部节点定义

数据类只保存业务值。由图的 `IGraphProfile.Registry` 决定可用节点，每个注册表为每种模型保存一份只读定义。每个节点实例拥有独立的端口、连线和运行状态。

~~~csharp
[Serializable]
public sealed class PriceNode : BaseNode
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
- `ConstantOutput` 由框架直接读取模型，无需专用处理器。`Output<T>` 的计算逻辑由处理器的 `IGetPortValue` 提供。仅纯计算适合开启轮次缓存。
- `ExecutionInput` 与 `ExecutionOutput` 创建执行端口，执行顺序由业务调度器控制。已有图可以继续用原有特性和动态端口。
- 通过图的 `CreateProcessor`、`NewNode` 或 `AddNode(model)` 装配节点。显式传入已建立端口的处理器时保留自定义端口。外部定义的端口不要在处理器构造函数中重复添加。

## 通用属性编辑器

在外部声明中通过可选的 configure 设置属性，不需要给模型添加 UI 特性。Input、ConstantOutput、Property 和旧版 Parameter.Bind 共用配置。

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
- Unity 端按类型注册工厂。例如在构建视图前调用 PropertyEditorRegistry.Default.Register<float>(c => new FloatField(c.Label) { isDelayed = true })。也可以给 GraphViewContext.Editors 分配独立注册表，只影响该上下文之后新建的控件。工厂每次返回新的 BaseField<T>，依据 Mode 区分端口、检查器和黑板，框架负责读写和刷新。黑板的矢量仍在检查器编辑。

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
