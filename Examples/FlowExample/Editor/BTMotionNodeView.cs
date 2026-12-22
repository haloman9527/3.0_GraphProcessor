#if UNITY_EDITOR
using Atom.GraphProcessor.Editors;

// 统一由图内检查器绘制注册参数，避免额外的 IMGUI 控件绕过编辑会话。
[CustomView(typeof(BTMotionNode))]
public class BTMotionNodeView : BaseNodeView { }
#endif
