using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public sealed partial class GraphNodeRegistry
    {
        public GraphExchangeFormats Formats { get; } = new GraphExchangeFormats();
    }

    // 格式只接收独立的拓扑快照。文件选择、差异确认和提交由宿主负责。
    public sealed class GraphExchangeFormats
    {
        private bool frozen;
        internal void Freeze() => frozen = true;

        public sealed class Format
        {
            public string Id { get; }
            public string Title { get; }
            public string Extension { get; }
            public bool CanImport => Read != null;
            public bool CanExport => Write != null;
            internal readonly Func<GraphReport, string, IReadOnlyList<GraphEdit>> Read;
            internal readonly Func<GraphReport, string> Write;

            internal Format(string id, string title, string extension, Func<GraphReport, string> write,
                Func<GraphReport, string, IReadOnlyList<GraphEdit>> read)
            {
                Id = id;
                Title = title;
                Extension = extension;
                Read = read;
                Write = write;
            }
        }

        private readonly List<Format> formats = new List<Format>();
        public IReadOnlyList<Format> Entries => formats.AsReadOnly();

        public void Register(string id, string title, string extension, Func<GraphReport, string> export = null,
            Func<GraphReport, string, IReadOnlyList<GraphEdit>> import = null)
        {
            if (frozen) throw new InvalidOperationException("图配置已经冻结。");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title) || title.Contains("/") ||
                formats.Exists(f => f.Id == id || f.Title == title)) throw new ArgumentException("格式标识和标题必须有效且唯一。");
            if (string.IsNullOrEmpty(extension) || !extension.All(char.IsLetterOrDigit))
                throw new ArgumentException("文件扩展名只能包含字母和数字。", nameof(extension));
            if (export == null && import == null) throw new ArgumentException("至少提供导入或导出函数。");
            formats.Add(new Format(id, title, extension, export, import));
        }

        private static Format Resolve(BaseGraphProcessor graph, string id) =>
            graph?.NodeDefinitions?.Formats.formats.Find(f => f.Id == id)
            ?? throw new NotSupportedException($"当前图未注册格式 {id}。");

        private static GraphReport Snapshot(BaseGraphProcessor graph)
        {
            var report = GraphWorkflow.Inspect(graph);
            if (!report.IsValid) throw new InvalidOperationException(report.issues[0].message);
            return report;
        }

        public static string Export(BaseGraphProcessor graph, string id)
        {
            var write = Resolve(graph, id).Write ?? throw new NotSupportedException("该格式不支持导出。");
            return write(Snapshot(graph)) ?? throw new FormatException("导出结果为空。");
        }

        public static GraphEdit[] PlanImport(BaseGraphProcessor graph, string id, string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var read = Resolve(graph, id).Read ?? throw new NotSupportedException("该格式不支持导入。");
            var plan = read(Snapshot(graph), text) ?? throw new FormatException("导入未返回编辑列表。");
            return plan.Select(edit => edit?.Copy() ?? throw new FormatException("导入包含空操作。")).ToArray();
        }
    }
}
