using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using VfxEditor.FileManager;

namespace VfxEditor.Automation {
    public sealed class AutomationService : IDisposable {
        private readonly BridgeServer server;
        private static readonly object LogLock = new();
        private static readonly Queue<JsonObject> Logs = new();
        private static long LogSequence;
        public string PipeName => server.PipeName;

        public AutomationService() {
            server = new BridgeServer(DispatchAsync, ex => Record("bridge_error", ex.Message));
        }

        public static void Record(string level, string message) {
            lock(LogLock) {
                Logs.Enqueue(new JsonObject {
                    ["sequence"] = ++LogSequence, ["timeUtc"] = DateTimeOffset.UtcNow.ToString("O"),
                    ["level"] = level, ["message"] = message.Length > 4096 ? message[..4096] : message
                });
                while(Logs.Count > 500) Logs.Dequeue();
            }
        }

        private static Task<JsonObject> DispatchAsync(string method, JsonObject arguments, CancellationToken cancellation) {
            // All editor reads and changes run on the framework thread. Expired queued requests cannot mutate state.
            if(method == "logs") return Task.FromResult(ReadLogs(arguments));
            return Dalamud.Framework.RunOnFrameworkThread(() => {
                cancellation.ThrowIfCancellationRequested();
                if(Plugin.Configuration?.AutomationEnabled != true) return Wire.Error("disabled", "AI bridge disabled / AI 接口已关闭");
                var busy = Plugin.State != WorkspaceState.None || Plugin.Saving;
                if(busy && method != "status") return Wire.Error("busy", "Workspace is loading or saving / 工作区正在加载或保存");
                return method switch {
                    "status" => Wire.Success(new {
                        version = typeof(Plugin).Assembly.GetName().Version?.ToString(),
                        processId = Environment.ProcessId,
                        workspace = Plugin.CurrentWorkspaceLocation,
                        workspaceState = Plugin.State.ToString(),
                        saving = Plugin.Saving,
                        uiLanguage = "zh-CN+en",
                        readOnly = false,
                        automationVersion = "0.1.2",
                        capabilities = new[] { "parameter", "set", "undo", "redo", "apply" },
                        formats = busy ? null : Plugin.Groups.Select(group => new { id = group.GetId(), name = group.GetName(), documents = group.GetDocuments().Count() }).ToArray()
                    }),
                    "documents" => Wire.Success(new { documents = Documents().Select(item => Summary(item.Id, item.Format, item.Document)).ToArray() }),
                    "inspect" => Inspect(arguments),
                    "parameter" or "set" or "undo" or "redo" or "apply" => Edit(method, arguments),
                    "diagnostics" => Wire.Success(new {
                        writeLocation = Plugin.Configuration.WriteLocation,
                        writeLocationError = Plugin.Configuration.WriteLocationError,
                        debugLogging = Plugin.Configuration.LogDebug,
                        documents = Documents().Select(item => Summary(item.Id, item.Format, item.Document)).ToArray(),
                        note = "verified is the editor's load-time round-trip status / verified 为编辑器加载时的二进制往返校验状态"
                    }),
                    _ => Wire.Error("unknown_method", "Unknown operation / 未知操作: " + method)
                };
            });
        }

        private static IEnumerable<(string Id, string Format, IAutomationDocument Document)> Documents() {
            foreach(var group in Plugin.Groups) {
                foreach(var document in group.GetDocuments()) {
                    if(document is IAutomationDocument automation) yield return ($"{group.GetId()}:{automation.AutomationId}", group.GetId(), automation);
                }
            }
        }

        private static JsonObject Summary(string id, string format, IAutomationDocument document) {
            var summary = document.AutomationSummary();
            summary["id"] = id;
            summary["format"] = format;
            var file = document.AutomationFile as FileManagerFile;
            summary["editable"] = document is IAutomationEditableDocument && file != null;
            summary["canUndo"] = file?.Command.CanUndo ?? false;
            summary["canRedo"] = file?.Command.CanRedo ?? false;
            return summary;
        }

        private static JsonObject Edit(string method, JsonObject arguments) {
            var id = arguments["documentId"]?.GetValue<string>() ?? throw new ArgumentException("documentId is required / 需要 documentId");
            var item = Documents().FirstOrDefault(item => item.Id == id);
            if(item.Document == null) return Wire.Error("not_found", "Document not found; refresh list / 文档不存在，请刷新列表");
            if(item.Document.AutomationFile == null) return Wire.Error("empty_document", "Document has no loaded file / 文档未加载文件");
            if(item.Document.AutomationFile is not FileManagerFile file || item.Document is not IAutomationEditableDocument editable)
                return Wire.Error("unsupported_document", "Document does not support parameter edits / 此文档不支持参数修改");
            JsonObject response;
            if(method is "parameter" or "set") {
                var path = arguments["path"]?.GetValue<string>() ?? throw new ArgumentException("path is required / 需要 path");
                var parameter = new EditorParameter(file, path);
                response = method == "parameter" ? Wire.Success(parameter.Describe()) : parameter.Set(file, arguments);
            }
            else if(method == "apply") response = Wire.Success(editable.AutomationApply());
            else response = Wire.Success(new { changed = method == "undo" ? file.Command.TryUndo() : file.Command.TryRedo() });
            if(response["ok"]?.GetValue<bool>() == true) {
                response["document"] = Summary(item.Id, item.Format, item.Document);
                if(method != "parameter") Record("ai_" + method, id + " " + (arguments["path"]?.GetValue<string>() ?? ""));
            }
            return response;
        }

        private static JsonObject Inspect(JsonObject arguments) {
            var id = arguments["documentId"]?.GetValue<string>() ?? throw new ArgumentException("documentId is required / 需要 documentId");
            var item = Documents().FirstOrDefault(item => item.Id == id);
            if(item.Document == null) return Wire.Error("not_found", "Document not found; refresh the list / 文档不存在，请刷新列表");
            var file = item.Document.AutomationFile;
            if(file == null) return Wire.Error("empty_document", "Document has no loaded file / 文档未加载文件");
            var path = arguments["path"]?.GetValue<string>() ?? "";
            var snapshot = new Snapshot(arguments["depth"]?.GetValue<int>() ?? 5, arguments["items"]?.GetValue<int>() ?? 100);
            var result = new JsonObject {
                ["document"] = Summary(item.Id, item.Format, item.Document),
                ["path"] = path,
                ["snapshot"] = snapshot.Read(Snapshot.Resolve(file, path)),
                ["note"] = "Field names are stable English identifiers; $truncated marks omitted data / 字段名保持英文；$truncated 表示截断，可通过 path 继续读取"
            };
            return Wire.Success(result);
        }

        private static JsonObject ReadLogs(JsonObject arguments) {
            var since = arguments["since"]?.GetValue<long>() ?? 0;
            var limit = arguments["limit"]?.GetValue<int>() ?? 100;
            if(limit is < 1 or > 500) throw new ArgumentException("limit 1..500 / 数量范围 1..500");
            lock(LogLock) {
                var entries = new JsonArray();
                var selected = Logs.Where(x => x["sequence"].GetValue<long>() > since).Take(limit).ToArray();
                foreach(var entry in selected) entries.Add(entry.DeepClone());
                var nextSince = selected.Length == 0 ? since : selected[^1]["sequence"].GetValue<long>();
                return Wire.Success(new JsonObject {
                    ["entries"] = entries, ["latestSequence"] = LogSequence, ["nextSince"] = nextSince,
                    ["hasMore"] = Logs.Any(x => x["sequence"].GetValue<long>() > nextSince),
                    ["oldestRetainedSequence"] = Logs.Count == 0 ? LogSequence : Logs.Peek()["sequence"].GetValue<long>(), ["retained"] = Logs.Count
                });
            }
        }

        public void Dispose() => server.Dispose();
    }
}
