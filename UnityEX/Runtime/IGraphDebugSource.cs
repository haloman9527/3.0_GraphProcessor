using System;

namespace Atom.GraphProcessor
{
    // 宿主只在实际执行帧提供观察入口，无需依赖调试程序集。
    public interface IGraphDebugSource : IGraphAssetOwner
    {
        Func<IGraphExecutionSource, int, IDisposable> ObserveFrame { get; set; }
        event Action Disabled;
    }
}
