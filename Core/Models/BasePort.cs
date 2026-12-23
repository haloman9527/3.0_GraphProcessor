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

using System;

namespace Atom.GraphProcessor
{
    public class BasePort
    {
        #region Define

        public enum Direction
        {
            Left,
            Right,
            Top,
            Bottom,
        }

        public enum Capacity
        {
            Single,
            Multi
        }

        #endregion

        public readonly string name;
        public readonly Direction direction;
        public readonly Capacity capacity;
        public readonly Type portType;

        public BasePort(string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type = null)
        {
            this.name = name;
            this.direction = direction;
            this.capacity = capacity;
            portType = type;
        }
    }

    public static class PortDirectionExtensions
    {
        public static bool IsInput(this BasePort.Direction direction)
        {
            return direction == BasePort.Direction.Left || direction == BasePort.Direction.Top;
        }

        public static bool IsOutput(this BasePort.Direction direction)
        {
            return direction == BasePort.Direction.Right || direction == BasePort.Direction.Bottom;
        }
    }
}
