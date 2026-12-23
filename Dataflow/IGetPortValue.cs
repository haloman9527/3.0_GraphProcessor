#region 注 释
/***
 *
 *  Title:
 *  
 *  Description:
 *  
 *  Date:
 *  Version:
 *  Writer: 半只龙虾人
 *  Github: https://github.com/haloman9527
 *  Blog: https://www.haloman.net/
 *
 */
#endregion

namespace Atom.GraphProcessor
{
    public interface IGetPortValue
    {
        object GetValue(GraphEvaluationContext context, string portName);
    }

    public interface IGetPortValue<T>
    {
        T GetValue(GraphEvaluationContext context, string portName);
    }
}
