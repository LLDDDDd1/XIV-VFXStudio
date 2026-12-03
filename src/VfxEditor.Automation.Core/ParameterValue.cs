using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VfxEditor.Automation;

/// <summary>Strict conversion for editor values; no object construction or arbitrary type deserialization.</summary>
public static class ParameterValue {
    public static object? Convert(JsonNode? node, Type type) {
        var nullable = Nullable.GetUnderlyingType(type);
        if(node == null) {
            if(nullable != null) return null;
            throw new ArgumentException("Null is not supported / 此参数不支持 null");
        }
        type = nullable ?? type;
        try {
            if(type == typeof(string)) {
                var text = node.GetValue<string>();
                if(text.Length > 4096 || text.Contains('\0')) throw new ArgumentException("Invalid string / 字符串过长或包含零字符");
                return text;
            }
            if(type == typeof(bool)) return node.GetValue<bool>();
            if(type.IsEnum) {
                // Only defined names, including combinations of named flags, are accepted.
                var text = node.GetValue<string>();
                var names = Enum.GetNames(type);
                var parts = text.Split(',').Select(x => x.Trim()).ToArray();
                if(parts.Length == 0 || parts.Any(x => !names.Contains(x)) || (parts.Length > 1 && !type.IsDefined(typeof(FlagsAttribute), false)))
                    throw new ArgumentException("Use defined enum names / 请使用已定义的枚举名称");
                return Enum.Parse(type, text, false);
            }
            if(type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Quaternion)) {
                var count = type == typeof(Vector2) ? 2 : type == typeof(Vector3) ? 3 : 4;
                if(node is not JsonArray array || array.Count != count) throw new ArgumentException("Wrong vector size / 向量长度错误");
                var values = array.Select(x => (float)Convert(x, typeof(float))!).ToArray();
                if(type == typeof(Vector2)) return new Vector2(values[0], values[1]);
                if(type == typeof(Vector3)) return new Vector3(values[0], values[1], values[2]);
                if(type == typeof(Vector4)) return new Vector4(values[0], values[1], values[2], values[3]);
                return new Quaternion(values[0], values[1], values[2], values[3]);
            }
            if(!Supported(type)) throw new ArgumentException("Unsupported parameter type / 不支持的参数类型: " + type.Name);
            var result = JsonSerializer.Deserialize(node.ToJsonString(), type);
            if(result is float f && !float.IsFinite(f) || result is double d && !double.IsFinite(d))
                throw new ArgumentException("Value must be finite / 数值必须有限");
            return result;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException or OverflowException) {
            throw new ArgumentException("Invalid value for " + type.Name + " / 参数类型或数值范围错误", ex);
        }
    }

    public static bool Supported(Type type) {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum || type == typeof(string) || type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte) ||
            type == typeof(short) || type == typeof(ushort) || type == typeof(int) || type == typeof(uint) || type == typeof(long) ||
            type == typeof(ulong) || type == typeof(float) || type == typeof(double) || type == typeof(Vector2) ||
            type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Quaternion);
    }

    public static JsonNode? ToJson(object? value) => value switch {
        null => null,
        Enum e => JsonValue.Create(e.ToString()),
        Vector2 v => new JsonArray(v.X, v.Y),
        Vector3 v => new JsonArray(v.X, v.Y, v.Z),
        Vector4 v => new JsonArray(v.X, v.Y, v.Z, v.W),
        Quaternion v => new JsonArray(v.X, v.Y, v.Z, v.W),
        _ => JsonSerializer.SerializeToNode(value, value.GetType())
    };
}
