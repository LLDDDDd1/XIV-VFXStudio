using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VfxEditor.Automation;

/// <summary>Bounded field-only inspection. Never invokes arbitrary property getters or traverses native/UI objects.</summary>
public sealed class Snapshot {
    private readonly HashSet<object> ancestors = new(ReferenceEqualityComparer.Instance);
    private readonly int maxDepth;
    private readonly int maxItems;
    private int budget = 10000;
    private static readonly HashSet<string> Skip = new(StringComparer.Ordinal) {
        "File", "Command", "Manager", "NodeGroupSet", "GradientInstance", "ModelInstance", "ExportUi", "OnChangeAction",
        "Parsed", "Icons", "Icon", "View", "Selected", "Parent", "Node", "NodeSelect", "NodeSelects"
    };

    public Snapshot(int maxDepth = 5, int maxItems = 100) {
        if(maxDepth is < 1 or > 10 || maxItems is < 1 or > 500) throw new ArgumentException("depth 1..10, items 1..500 / 深度 1..10，条目 1..500");
        this.maxDepth = maxDepth;
        this.maxItems = maxItems;
    }

    public JsonNode? Read(object? value, int depth = 0) {
        if(--budget < 0) return Marker("node_budget");
        if(value is null) return null;
        var type = value.GetType();
        if(value is Delegate || value is IntPtr || value is UIntPtr || type.IsPointer) return Marker("native_or_callback");
        if(type.IsEnum) return JsonValue.Create(value.ToString());
        if(value is string s) return s.Length <= 4096 ? JsonValue.Create(s) : new JsonObject { ["text"] = s[..4096], ["$truncated"] = "string" };
        if(value is float f && !float.IsFinite(f) || value is double d && !double.IsFinite(d)) return JsonValue.Create(value.ToString());
        if(type.IsPrimitive || value is decimal) return JsonSerializer.SerializeToNode(value, type);
        if(value is byte[] bytes) return new JsonObject { ["$type"] = "bytes", ["length"] = bytes.Length };
        if(depth >= maxDepth) return new JsonObject { ["$type"] = type.Name, ["$truncated"] = "depth" };
        if(!ancestors.Add(value)) return Marker("cycle");
        try {
            if(value is IList list) {
                var items = new JsonArray();
                for(var i = 0; i < Math.Min(list.Count, maxItems); i++) items.Add(Read(list[i], depth + 1));
                return new JsonObject { ["count"] = list.Count, ["items"] = items, ["truncated"] = list.Count > maxItems };
            }
            if(!(type.Namespace?.StartsWith("VfxEditor", StringComparison.OrdinalIgnoreCase) == true || type.Namespace == "System.Numerics"))
                return new JsonObject { ["$type"] = type.FullName, ["$omitted"] = true };
            var result = new JsonObject { ["$type"] = type.Name };
            if(value is ISnapshotMetadata metadata) result["$metadata"] = metadata.GetSnapshotMetadata();
            foreach(var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(x => x.Name)) {
                if(Skip.Contains(field.Name) || field.Name.EndsWith("View", StringComparison.Ordinal) || field.FieldType.IsPointer ||
                    typeof(Delegate).IsAssignableFrom(field.FieldType) || field.FieldType.Namespace?.Contains(".DirectX") == true ||
                    field.FieldType.Namespace?.Contains(".Ui") == true) continue;
                result[field.Name] = Read(field.GetValue(value), depth + 1);
            }
            // AVFX literal Value is an explicit simple getter backed by Parsed.Value.
            if(type.Namespace?.Contains("Avfx") == true) {
                var parsed = type.GetField("Parsed", BindingFlags.Public | BindingFlags.Instance)?.GetValue(value);
                if(parsed != null) {
                    var parsedType = parsed.GetType();
                    result["Value"] = Read(parsedType.GetField("Value")?.GetValue(parsed), depth + 1);
                    result["Name"] = Read(parsedType.GetField("Name")?.GetValue(parsed), depth + 1);
                }
            }
            return result;
        }
        finally { ancestors.Remove(value); }
    }

    private static JsonObject Marker(string reason) => new() { ["$truncated"] = reason };

    public static object? Resolve(object root, string path) {
        if(path.Length > 512) throw new ArgumentException("Path too long / 路径过长");
        object? current = root;
        if(string.IsNullOrEmpty(path)) return current;
        foreach(var segment in path.Split('.')) {
            if(current is null) throw new ArgumentException("Null at path / 参数路径中遇到空值");
            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];
            if(Skip.Contains(name) || name.EndsWith("View", StringComparison.Ordinal)) throw new ArgumentException("Field is excluded / 此字段不开放");
            if(current.GetType().Namespace?.StartsWith("VfxEditor", StringComparison.OrdinalIgnoreCase) != true) throw new ArgumentException("Unsupported object / 对象不开放");
            if(name is "Value" or "Name" && current.GetType().Namespace?.Contains("Avfx") == true) {
                var parsed = current.GetType().GetField("Parsed")?.GetValue(current);
                if(parsed != null) {
                    current = parsed.GetType().GetField(name)?.GetValue(parsed);
                    continue;
                }
            }
            var field = current.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance) ?? throw new ArgumentException("Unknown field: " + name);
            if(field.FieldType.IsPointer || field.FieldType.Namespace?.Contains(".DirectX") == true || field.FieldType.Namespace?.Contains(".Ui") == true)
                throw new ArgumentException("Native/UI field is excluded / 原生和界面字段不开放");
            current = field.GetValue(current);
            if(bracket >= 0) {
                if(!segment.EndsWith(']') || !int.TryParse(segment[(bracket + 1)..^1], out var index) || current is not IList list || index < 0 || index >= list.Count)
                    throw new ArgumentException("Invalid list index / 列表索引无效");
                current = list[index];
            }
        }
        return current;
    }
}
