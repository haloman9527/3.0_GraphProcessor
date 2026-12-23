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

using System.Runtime.CompilerServices;

namespace Atom.GraphProcessor
{
    public static class GraphProcessorUtil
    {
        private static readonly Snowflake s_IDGenerator = new Snowflake(0, new Snowflake.UtcMSDateTimeProvider(2020, 1, 1));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T ModelAs<T>(this IGraphElementProcessor graphElement) where T : class
        {
            return graphElement.Model as T;
        }

        public static T Model<T>(this IGraphElementProcessor<T> graphElement) where T : class
        {
            return graphElement.Model as T;
        }

        public static long GenerateId()
        {
            return s_IDGenerator.GenerateId();
        }
    }
}