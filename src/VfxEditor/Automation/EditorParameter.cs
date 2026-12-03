using System;
using System.Linq;
using System.Reflection;
using System.Numerics;
using System.Text.Json.Nodes;
using VfxEditor.AvfxFormat;
using VfxEditor.FileManager;
using VfxEditor.Formats.AvfxFormat.Assign;
using VfxEditor.Parsing;
using VfxEditor.Parsing.HalfFloat;

namespace VfxEditor.Automation {
    public sealed class EditorParameter {
        private readonly object parsed;
        private readonly AvfxBase literal;
        private readonly Type valueType;
        private readonly FieldInfo valueField;
        private readonly MethodInfo update;
        public readonly string Path;

        public EditorParameter(object file, string path) {
            if(string.IsNullOrEmpty(path) || !path.EndsWith(".Value", StringComparison.Ordinal))
                throw new ArgumentException("Write path must end with .Value / 写入路径必须以 .Value 结尾");
            Path = path;
            var target = Snapshot.Resolve(file, path[..^6]) ?? throw new ArgumentException("Null parameter / 参数为空");
            literal = target as AvfxBase;
            parsed = literal == null ? target : target.GetType().GetField("Parsed")?.GetValue(target);
            var type = parsed?.GetType();
            var baseType = type;
            while(baseType != null && !(baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(ParsedSimpleBase<>))) baseType = baseType.BaseType;
            if(baseType == null) throw new ArgumentException("Only parsed editor parameters are writable / 仅支持已解析的编辑器参数");
            valueType = baseType.GetGenericArguments()[0];
            if(!ParameterValue.Supported(valueType)) throw new ArgumentException("Unsupported parameter type / 不支持此参数类型");
            valueField = baseType.GetField("Value");
            update = type.GetMethod("Update", new[] { valueType });
        }

        public JsonObject Describe() => new() {
            ["path"] = Path, ["type"] = valueType.Name, ["value"] = ParameterValue.ToJson(valueField.GetValue(parsed)),
            ["nullable"] = Nullable.GetUnderlyingType(valueType) != null,
            ["assigned"] = literal == null ? null : JsonValue.Create(literal.IsAssigned()),
            ["enumNames"] = valueType.IsEnum ? new JsonArray(Enum.GetNames(valueType).Select(x => (JsonNode)JsonValue.Create(x)).ToArray()) : null,
            ["valueEncoding"] = "JSON scalar; enums use names; vectors use arrays / JSON 标量；枚举用名称；向量用数组"
        };

        public JsonObject Set(FileManagerFile file, JsonObject arguments) {
            if(!arguments.ContainsKey("value")) throw new ArgumentException("value is required / 需要 value");
            var previous = valueField.GetValue(parsed);
            var next = ParameterValue.Convert(arguments["value"], valueType);
            ValidateStorage(next);
            if(arguments.ContainsKey("expected") && !Equals(previous, ParameterValue.Convert(arguments["expected"], valueType)))
                return Wire.Error("conflict", "Value changed; read again / 参数已变化，请重新读取");
            var changed = !Equals(previous, next) || literal?.IsAssigned() == false;
            var previouslyAssigned = literal?.IsAssigned() ?? true;
            if(changed) {
                try {
                    file.Command.ExecuteAutomation(() => {
                        if(literal?.IsAssigned() == false) file.Command.AddAndExecute(new AvfxAssignCommand(literal, true));
                        update.Invoke(parsed, new[] { next });
                    });
                }
                catch(Exception ex) {
                    valueField.SetValue(parsed, previous);
                    literal?.SetAssigned(previouslyAssigned);
                    throw new InvalidOperationException("Editor update failed / 编辑器更新失败", ex is TargetInvocationException invocation ? invocation.InnerException ?? ex : ex);
                }
            }
            return Wire.Success(new JsonObject { ["changed"] = changed, ["previous"] = ParameterValue.ToJson(previous), ["parameter"] = Describe() });
        }

        private void ValidateStorage(object value) {
            var components = value switch {
                float f => new[] { f }, Vector2 v => new[] { v.X, v.Y }, Vector3 v => new[] { v.X, v.Y, v.Z },
                Vector4 v => new[] { v.X, v.Y, v.Z, v.W }, _ => Array.Empty<float>()
            };
            if(parsed.GetType().Namespace == typeof(ParsedHalf).Namespace && components.Any(x => Math.Abs(x) > 65504))
                throw new ArgumentException("Half overflow / 半精度数值溢出");
            if(parsed is ParsedIntColor && components.Any(x => x < 0 || x > 1))
                throw new ArgumentException("Packed color must be 0..1 / 打包颜色分量范围为 0..1");
            // These editors store int/uint/enum values in 1, 2 or 4 bytes. Reject silent casts that lose data.
            if(value == null || !(value is int || value is uint || value is Enum)) return;
            for(var type = parsed.GetType(); type != null; type = type.BaseType) {
                var sizeField = type.GetField("Size", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if(sizeField?.FieldType != typeof(int)) continue;
                var size = (int)(sizeField.GetValue(parsed) ?? 4);
                var number = System.Convert.ToInt64(value);
                var unsigned = value is uint;
                if(size == 1 && (number < 0 || number > 255) || size == 2 && (number < (unsigned ? 0 : short.MinValue) || number > (unsigned ? ushort.MaxValue : short.MaxValue)))
                    throw new ArgumentException("Value exceeds stored width / 参数超出二进制存储范围");
                break;
            }
        }
    }
}
