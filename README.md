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

## 编辑会话与属性撤销

每份活动文档持有一个 GraphEditSession，多视图共享实例，在文档所属线程串行调用。处理器可独立运行。Unity 从 GraphView.Context.Session 获取会话。WPF 可将按钮绑定到 Undo、Redo，订阅 HistoryChanged 更新 CanExecute、IsDirty 和历史描述，订阅 Changed 或处理器事件刷新属性。关闭视图时解除订阅。不要将控件捕获到历史命令里。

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

- SetValue 只接受从当前节点出发的字段或属性链，例如 x => x.Config.Damage。禁止修改基础 ID 和位置，移动用 GraphEdit.Move。注册名与模型字段不一致时，使用 Execute 的 set 操作或 BeginParameterEdit(nodeProcessor, name)，以调用对应处理器的校验和通知。
- BeginValueEdit 和 BeginParameterEdit 允许在连续交互期间调用 Update，检查返回的 CommandResult，结束时 Commit。Cancel 或未提交即释放会恢复原值。BeginGroup(name) 可以合并多个已执行的命令，命令失败时自动回滚该组。不支持嵌套或同时开启多个编辑范围。
- EditCollection(node, x => x.Items, list => list.RemoveAt(0)) 在独立副本上改集合，以前后快照支持撤销。默认策略适合普通数据类、List 和 Dictionary，成本与目标值大小有关。外部资源、只读集合、共享对象身份或特殊构造规则请传入 IValueSnapshot<T>。Unity 对象保留引用。Odin 检查器兼容路径依赖 Unity 可序列化字段及 GUI 变更事件，不包含仅由 Odin 序列化的数据。
- 直接给字段赋值不会自动进入历史。若在会话外替换数据，调用 InvalidateHistory 清除旧历史并标记修改。ClearHistory 保留保存状态。默认最多 100 个历史项，0 表示不限制，recordHistory 设为 false 可关闭记录。历史不会写入图资产。
- Preview 在独立副本上返回 Graph 和 Diff。Execute 默认允许草稿，提交业务批次时传入 g => ((IGraphProfile)g).Validate(false)。CLI replay 已复用会话。GraphViewContext.CommandService 现在通过 ICommandService 转发，FrameEnd 仅用于兼容旧调用。

## 布局与安全编辑

- 工具栏「布局」整理全图，多选后右键可只整理选区。按连线分层，环内节点同列，同层按数字 ID 排列。以选区最小坐标为起点，采用 300 × 180 固定间距。宽节点和选区外节点可能重叠。
- 右键普通连线，选择「在线上插入」和一组输入、输出端口。新节点位于两端中点，原分支次序保留。自定义连线的拆分规则由业务层处理。
- 右键「替换节点」保留 ID、位置、分组和现有连接，仅迁移同名同类型的注册参数。未注册字段需要业务迁移。目标端口名称、方向、容量或类型不匹配时会阻止应用。
- 多选后从检查器修改共同参数。以上修改先在副本上预览，按 Esc 取消，应用后一次撤销。预览期间节点、注册参数、位置或连线变化会阻止旧预览提交。
- 工具栏「差异」比较关联资产和当前画布。GraphDiff.Between 接收两份 GraphWorkflow.Inspect 快照。范围包括节点 ID 和类型、注册参数、坐标、连线与顺序，排除分组、便签、背景和其他自定义数据。差异用于审阅，不能作为命令数组回放。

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
