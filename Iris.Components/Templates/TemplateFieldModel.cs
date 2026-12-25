using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Iris.Contracts.Assemblies.Models;

namespace Iris.Components.Templates;

/// <summary>
/// Editing model that bridges <see cref="PropertyData"/> (from TypeMapper) to the form builder UI.
/// Each field in the template editor is represented by one <see cref="TemplateFieldModel"/>.
/// </summary>
public partial class TemplateFieldModel
{
    // ── Expression detection regex ─────────────────────────────────────────────
    [GeneratedRegex(@"^\{\{(\w+\(.*?\))\}\}$")]
    private static partial Regex ExpressionPattern();

    // ── Properties ────────────────────────────────────────────────────────────

    public string Name { get; set; } = "";
    public string TypeName { get; set; } = "";
    public TypeKind Kind { get; set; }

    /// <summary>Static value; null when an expression is set.</summary>
    public object? Value { get; set; }

    /// <summary>Expression such as <c>NewGuid()</c>; null when a static value is set.</summary>
    public string? Expression { get; set; }

    public List<string>? EnumValues { get; set; }
    public List<string>? GenericArguments { get; set; }

    /// <summary>Child fields for nested complex objects.</summary>
    public List<TemplateFieldModel>? Children { get; set; }

    /// <summary>Array items, one unnamed field per element.</summary>
    public List<TemplateFieldModel>? Items { get; set; }

    /// <summary>The shape a new array item starts from; null when nothing says what the items are.</summary>
    public TemplateFieldModel? ItemShape { get; set; }

    // The JSON this value was loaded from, written back untouched while the value is unedited.
    private JsonNode? _source;
    private object? _sourceValue;

    /// <summary>True when <see cref="Expression"/> is set (non-null, non-empty).</summary>
    public bool HasExpression => !string.IsNullOrEmpty(Expression);

    public bool IsBoolean => TypeName == "bool";

    public bool IsNumeric => NumericTypes.Contains(TypeName);

    /// <summary>True when every array item is a single value, so the items can be shown as chips.</summary>
    public bool IsPrimitiveCollection =>
        ItemShape is { Kind: TypeKind.Primitive } && (Items?.All(i => i.Kind == TypeKind.Primitive) ?? true);

    /// <summary>The value as the JSON would show it, without the quotes around text.</summary>
    public string DisplayText =>
        HasExpression ? $"{{{{{Expression}}}}}"
        : Value is string text ? text
        : BuildJsonValue(this)?.ToJsonString() ?? "null";

    private static readonly HashSet<string> NumericTypes =
    [
        "number", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal"
    ];

    /// <summary>The type mapper reports .NET names (<c>Int32</c>); the editor works in C# ones (<c>int</c>).</summary>
    private static string NormalizeTypeName(string typeName) => typeName switch
    {
        "String" => "string",
        "Char" => "char",
        "Boolean" => "bool",
        "Byte" => "byte",
        "SByte" => "sbyte",
        "Int16" => "short",
        "UInt16" => "ushort",
        "Int32" => "int",
        "UInt32" => "uint",
        "Int64" => "long",
        "UInt64" => "ulong",
        "Single" => "float",
        "Double" => "double",
        "Decimal" => "decimal",
        "Byte[]" => "byte[]",
        _ => typeName
    };

    // ── Array items ───────────────────────────────────────────────────────────

    /// <summary>Adds an empty item with the shape of the array's other items.</summary>
    public void AddItem()
    {
        Items ??= [];
        Items.Add(ItemShape?.CloneShape() ?? new TemplateFieldModel { Kind = TypeKind.Complex, Children = [] });
    }

    /// <summary>Adds a value typed as text. False, adding nothing, when it isn't a value of the array's type.</summary>
    public bool TryAddItem(string text)
    {
        var item = ItemShape?.CloneShape() ?? new TemplateFieldModel();

        if (item.IsNumeric)
        {
            if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                return false;
            item.Value = number;
        }
        else if (item.IsBoolean)
        {
            if (!bool.TryParse(text, out var flag))
                return false;
            item.Value = flag;
        }
        else
        {
            item.Value = text;
        }

        Items ??= [];
        Items.Add(item);
        return true;
    }

    /// <summary>The same field with its values removed.</summary>
    private TemplateFieldModel CloneShape() => new()
    {
        Name = Name,
        TypeName = TypeName,
        Kind = Kind,
        Value = Kind == TypeKind.Enum ? EnumValues?.FirstOrDefault() : IsBoolean ? false : null,
        EnumValues = EnumValues is not null ? [.. EnumValues] : null,
        GenericArguments = GenericArguments is not null ? [.. GenericArguments] : null,
        Children = Children?.Select(c => c.CloneShape()).ToList(),
        ItemShape = ItemShape?.CloneShape()
    };

    // ── FromPropertyData ──────────────────────────────────────────────────────

    /// <summary>
    /// Creates a <see cref="TemplateFieldModel"/> from a <see cref="PropertyData"/> descriptor,
    /// recursively mapping children for complex types.
    /// </summary>
    public static TemplateFieldModel FromPropertyData(PropertyData prop)
    {
        var model = new TemplateFieldModel
        {
            Name = prop.Name,
            TypeName = NormalizeTypeName(prop.TypeName),
            Kind = prop.Kind,
            EnumValues = prop.EnumValues is { Count: > 0 } ? [.. prop.EnumValues] : null,
            GenericArguments = prop.GenericArguments is { Count: > 0 } ? [.. prop.GenericArguments] : null,
        };

        switch (prop.Kind)
        {
            case TypeKind.Primitive when model.IsBoolean && !prop.IsNullable:
                model.Value = false;
                break;

            case TypeKind.Enum:
                model.Value = prop.EnumValues?.FirstOrDefault();
                break;

            case TypeKind.Complex:
                model.Children = prop.Children?.Select(FromPropertyData).ToList();
                break;

            case TypeKind.Collection when prop.Children is [var element]:
                // The mapper describes the items with one placeholder child, which is not a real property.
                model.ItemShape = FromPropertyData(element);
                model.ItemShape.Name = "";
                if (element.Kind == TypeKind.Complex)
                    model.ItemShape.Children ??= [];
                break;

            case TypeKind.Dictionary:
                model.Children = [];
                break;
        }

        return model;
    }

    // ── ToJson ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Serializes a list of <see cref="TemplateFieldModel"/> to a JSON object string.
    /// Expressions are emitted as <c>"{{Expression}}"</c>.
    /// </summary>
    public static string ToJson(List<TemplateFieldModel> fields)
    {
        var obj = BuildJsonObject(fields);
        return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject BuildJsonObject(List<TemplateFieldModel> fields)
    {
        var obj = new JsonObject();

        foreach (var field in fields)
            obj[field.Name] = BuildJsonValue(field);

        return obj;
    }

    private static JsonNode? BuildJsonValue(TemplateFieldModel field)
    {
        if (field.HasExpression)
            return JsonValue.Create($"{{{{{field.Expression}}}}}");

        return field.Kind switch
        {
            TypeKind.Complex or TypeKind.Dictionary when field.Children is not null
                => BuildJsonObject(field.Children),

            TypeKind.Collection
                => BuildArray(field.Items ?? []),

            _ when field._source is not null && Equals(field.Value, field._sourceValue)
                => field._source.DeepClone(),

            _ => BuildPrimitiveJsonValue(field.Value)
        };
    }

    private static JsonArray BuildArray(List<TemplateFieldModel> items)
    {
        var arr = new JsonArray();
        foreach (var item in items)
            arr.Add(BuildJsonValue(item));
        return arr;
    }

    private static JsonNode? BuildPrimitiveJsonValue(object? value)
    {
        if (value is null)
            return null;

        return value switch
        {
            bool b      => JsonValue.Create(b),
            int i       => JsonValue.Create(i),
            long l      => JsonValue.Create(l),
            double d    => JsonValue.Create(d),
            float f     => JsonValue.Create(f),
            decimal m   => JsonValue.Create(m),
            string s    => JsonValue.Create(s),
            _           => JsonValue.Create(value.ToString())
        };
    }

    // ── FromJson ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Deserializes a JSON object string back to a list of <see cref="TemplateFieldModel"/>.
    /// Strings matching <c>{{FunctionName(...)}}</c> are detected and their <see cref="Expression"/> is set.
    /// Returns an empty list for JSON that is not an object; see <see cref="TryFromJson"/>.
    /// </summary>
    public static List<TemplateFieldModel> FromJson(string json) =>
        TryFromJson(json, out var fields) ? fields : [];

    /// <summary>
    /// False when a list of fields can't stand in for the JSON: it isn't valid, isn't an object,
    /// repeats a property name, or holds text .NET can't read.
    /// </summary>
    public static bool TryFromJson(string json, out List<TemplateFieldModel> fields)
    {
        fields = [];

        try
        {
            if (JsonNode.Parse(json, documentOptions: new() { AllowDuplicateProperties = false }) is not JsonObject root)
                return false;

            fields = ParseJsonObject(root);
            return true;
        }
        // The second is text holding half of a surrogate pair.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            fields = [];
            return false;
        }
    }

    private static List<TemplateFieldModel> ParseJsonObject(JsonObject obj)
    {
        var fields = new List<TemplateFieldModel>();

        foreach (var kvp in obj)
        {
            var field = ParseJsonNode(kvp.Key, kvp.Value);
            fields.Add(field);
        }

        return fields;
    }

    private static TemplateFieldModel ParseJsonNode(string name, JsonNode? node)
    {
        if (node is null)
        {
            return new TemplateFieldModel
            {
                Name = name,
                TypeName = "",
                Kind = TypeKind.Primitive,
                Value = null
            };
        }

        if (node is JsonObject nestedObj)
        {
            return new TemplateFieldModel
            {
                Name = name,
                TypeName = "",
                Kind = TypeKind.Complex,
                Children = ParseJsonObject(nestedObj)
            };
        }

        if (node is JsonArray arr)
        {
            return ParseArrayNode(name, arr);
        }

        if (node is JsonValue jsonValue)
        {
            return ParseValueNode(name, jsonValue);
        }

        return new TemplateFieldModel { Name = name, TypeName = "" };
    }

    private static TemplateFieldModel ParseArrayNode(string name, JsonArray arr)
    {
        var model = new TemplateFieldModel
        {
            Name = name,
            TypeName = "",
            Kind = TypeKind.Collection,
        };

        if (arr.Count == 0)
            return model;

        model.Items = arr.Select(item => ParseJsonNode("", item)).ToList();

        var known = arr.ToList().FindIndex(item => item is not null);
        model.ItemShape = model.Items[Math.Max(known, 0)].CloneShape();

        return model;
    }

    private static TemplateFieldModel ParseValueNode(string name, JsonValue jsonValue)
    {
        var model = new TemplateFieldModel
        {
            Name = name,
            TypeName = "",
            Kind = TypeKind.Primitive,
        };

        // Try string first so we can check for expression pattern
        if (jsonValue.TryGetValue<string>(out var str) && str is not null)
        {
            var match = ExpressionPattern().Match(str);
            if (match.Success)
            {
                model.Expression = match.Groups[1].Value;
            }
            else
            {
                model.Value = str;
            }

            return model;
        }

        if (jsonValue.TryGetValue<bool>(out var boolVal))
        {
            model.TypeName = "bool";
            model.Value = boolVal;
        }
        else
        {
            model.TypeName = "number";
            model.Value = jsonValue.TryGetValue<decimal>(out var decVal) ? decVal : jsonValue.GetValue<double>();
        }

        model._source = jsonValue;
        model._sourceValue = model.Value;

        return model;
    }
}
