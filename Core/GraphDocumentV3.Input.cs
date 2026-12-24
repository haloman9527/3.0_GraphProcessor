using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    public sealed partial class GraphDocumentV3
    {
        // 在反序列化补齐默认值之前检查原始字段。两种宿主仅提供 JSON 树的读取方式。
        public enum Token { Missing, Object, Array, String, Integer, Number, Boolean, Null }
        public static void CheckInput<T>(T root, Func<T,string,T> get, Func<T,Token> kindOf, Func<T,IEnumerable<T>> items)
        {
            T Require(T value, Token expected, string path)
            {
                var actual = kindOf(value);
                if (actual != expected && !(expected == Token.Number && actual == Token.Integer))
                    throw new FormatException($"{path} 缺失或类型错误，需要 {expected}。");
                return value;
            }
            T Field(T obj, string path, string name, Token type) => Require(get(obj, name), type, path + "." + name);
            void Optional(T obj, string path, string name, Token type)
            {
                var value = get(obj, name);
                if (kindOf(value) != Token.Missing) Require(value, type, path + "." + name);
            }
            void Each(T obj, string path, string name, Action<T,string> visit)
            {
                int index = 0;
                foreach (var value in items(Field(obj, path, name, Token.Array)))
                {
                    string at = $"{path}.{name}[{index++}]";
                    Require(value, Token.Object, at);
                    Field(value, at, "id", Token.String);
                    visit(value, at);
                }
            }
            void Point(T obj, string path, string name)
            {
                var point = Field(obj, path, name, Token.Object);
                Field(point, path + "." + name, "x", Token.Integer);
                Field(point, path + "." + name, "y", Token.Integer);
            }
            Require(root, Token.Object, "$");
            Field(root, "$", "version", Token.Integer);
            Field(root, "$", "kind", Token.String);
            Field(root, "$", "zoom", Token.Number);
            Optional(root, "$", "graphData", Token.String);
            Point(root, "$", "pan");
            Each(root, "$", "nodes", (node, path) =>
            {
                Field(node, path, "type", Token.String);
                Field(node, path, "x", Token.Integer);
                Field(node, path, "y", Token.Integer);
                Field(node, path, "parameters", Token.Object);
                Optional(node, path, "nodeVersion", Token.Integer);
                Optional(node, path, "title", Token.String);
                if (kindOf(get(node, "ports")) == Token.Missing) return;
                Each(node, path, "ports", (port, at) =>
                {
                    Field(port, at, "typeKey", Token.String);
                    Field(port, at, "direction", Token.Integer);
                    Field(port, at, "capacity", Token.Integer);
                    Field(port, at, "kind", Token.Integer);
                    Field(port, at, "origin", Token.Integer);
                    Optional(port, at, "hideLabel", Token.Boolean);
                    Optional(port, at, "displayName", Token.String);
                    Optional(port, at, "description", Token.String);
                });
            });
            int edgeIndex = 0;
            foreach (var edge in items(Field(root, "$", "connections", Token.Array)))
            {
                string path = $"$.connections[{edgeIndex++}]";
                Require(edge, Token.Object, path);
                Optional(edge, path, "id", Token.String);
                Field(edge, path, "from", Token.String);
                Field(edge, path, "fromPort", Token.String);
                Field(edge, path, "to", Token.String);
                Field(edge, path, "toPort", Token.String);
            }
            Each(root, "$", "variables", (v, path) =>
            {
                Field(v, path, "name", Token.String);
                Field(v, path, "kind", Token.String);
                Field(v, path, "scope", Token.String);
                Field(v, path, "readOnly", Token.Boolean);
                Field(v, path, "exposed", Token.Boolean);
                Optional(v, path, "category", Token.String);
                Optional(v, path, "description", Token.String);
                if (kindOf(get(v, "components")) == Token.Missing) return;
                if (kindOf(get(v, "value")) != Token.Missing) throw new FormatException(path + " 不能同时提供 value 和 components。");
                foreach (var c in items(Field(v, path, "components", Token.Array))) Require(c, Token.Number, path + ".components");
            });
            Each(root, "$", "groups", (group, path) =>
            {
                Point(group, path, "position");
                Point(group, path, "size");
                Optional(group, path, "name", Token.String);
                Field(group, path, "manualSize", Token.Boolean);
                foreach (var id in items(Field(group, path, "nodes", Token.Array))) Require(id, Token.String, path + ".nodes");
                var color = Field(group, path, "color", Token.Object);
                foreach (var key in new[] { "r", "g", "b", "a" }) Field(color, path + ".color", key, Token.Number);
            });
            Each(root, "$", "notes", (note, path) =>
            {
                Point(note, path, "position");
                Point(note, path, "size");
                Optional(note, path, "title", Token.String);
                Optional(note, path, "content", Token.String);
            });
        }
    }
}
