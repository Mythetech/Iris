using System.Text.Json;
using FluentAssertions;
using Iris.Assemblies;
using Iris.Components.Templates;

namespace Iris.Desktop.Test.Templates;

/// <summary>An imported type, taken from the type mapper through the editor's fields to the JSON it saves.</summary>
public class ImportedTypeJsonTests
{
    public enum Status { Active, Closed }

    public class Line
    {
        public int Quantity { get; set; }
        public string Sku { get; set; } = "";
    }

    public class Order
    {
        public bool Paid { get; set; }
        public short Small { get; set; }
        public uint Unsigned { get; set; }
        public byte Tiny { get; set; }
        public long Big { get; set; }
        public ulong Biggest { get; set; }
        public float Ratio { get; set; }
        public List<Line> Lines { get; set; } = [];
        public List<int> Numbers { get; set; } = [];
        public List<int?> Optional { get; set; } = [];
        public List<string> Tags { get; set; } = [];
        public List<Status> States { get; set; } = [];
        public List<List<int>> Grid { get; set; } = [];
        public Dictionary<string, int> Counts { get; set; } = [];
        public Line Main { get; set; } = new();
    }

    private static List<TemplateFieldModel> Import<T>() =>
        typeof(T).ToContract().Properties!.Select(TemplateFieldModel.FromPropertyData).ToList();

    private static TemplateFieldModel Field(List<TemplateFieldModel> fields, string name) => fields.Single(f => f.Name == name);

    [Fact(DisplayName = "JSON filled in from an imported type deserializes into that type")]
    public void Filled_in_json_matches_the_type()
    {
        var fields = Import<Order>();
        Field(fields, "Paid").Value = true;
        foreach (var name in new[] { "Small", "Unsigned", "Tiny", "Ratio" })
            Field(fields, name).Value = 7m;
        Field(fields, "Big").Value = (decimal)long.MaxValue;
        Field(fields, "Biggest").Value = (decimal)ulong.MaxValue;

        Field(fields, "Lines").AddItem();
        Field(fields, "Lines").Items![0].Children!.Single(c => c.Name == "Quantity").Value = 3m;
        Field(fields, "Numbers").TryAddItem("5").Should().BeTrue();
        Field(fields, "Optional").TryAddItem("6").Should().BeTrue();
        Field(fields, "Tags").TryAddItem("7").Should().BeTrue();
        Field(fields, "States").AddItem();
        Field(fields, "Grid").AddItem();
        Field(fields, "Grid").Items![0].TryAddItem("9").Should().BeTrue();
        Field(fields, "Main").Children!.Single(c => c.Name == "Quantity").Value = 1m;

        var options = new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var order = JsonSerializer.Deserialize<Order>(TemplateFieldModel.ToJson(fields), options)!;

        order.Paid.Should().BeTrue();
        order.Small.Should().Be(7);
        order.Unsigned.Should().Be(7);
        order.Tiny.Should().Be(7);
        order.Ratio.Should().Be(7);
        order.Big.Should().Be(long.MaxValue);
        order.Biggest.Should().Be(ulong.MaxValue);
        order.Lines.Should().ContainSingle().Which.Quantity.Should().Be(3);
        order.Numbers.Should().Equal(5);
        order.Optional.Should().Equal(6);
        order.Tags.Should().Equal("7");
        order.States.Should().Equal(Status.Active);
        order.Grid.Should().ContainSingle().Which.Should().Equal(9);
        order.Counts.Should().BeEmpty();
        order.Main.Quantity.Should().Be(1);
    }

    [Theory(DisplayName = "Every number type is edited as a number")]
    [InlineData("Small")]
    [InlineData("Unsigned")]
    [InlineData("Tiny")]
    [InlineData("Big")]
    [InlineData("Biggest")]
    [InlineData("Ratio")]
    public void Number_types_are_numeric(string name) => Field(Import<Order>(), name).IsNumeric.Should().BeTrue();

    [Theory(DisplayName = "Expressions are offered for the types the mapper reports")]
    [InlineData(typeof(string), "NewGuid")]
    [InlineData(typeof(int), "RandomInt")]
    public void Expressions_match_mapped_types(Type type, string function)
    {
        var mapped = TemplateFieldModel.FromPropertyData(new() { Name = "x", TypeName = TypeMapper.GetReadableTypeName(type) });

        TemplateFunctions.GetCompatibleFunctions(mapped.TypeName).Should().ContainKey(function);
    }

    public class Attachment
    {
        public byte[] Content { get; set; } = [];
        public List<byte> Codes { get; set; } = [];
    }

    [Fact(DisplayName = "A byte array is one base64 text field, as JSON serializers write it")]
    public void Byte_array_is_text()
    {
        var fields = Import<Attachment>();
        Field(fields, "Content").Value = "SGVsbG8=";
        Field(fields, "Codes").TryAddItem("7").Should().BeTrue();

        var attachment = JsonSerializer.Deserialize<Attachment>(TemplateFieldModel.ToJson(fields))!;

        attachment.Content.Should().Equal("Hello"u8.ToArray());
        attachment.Codes.Should().Equal(7);
    }

    [Fact(DisplayName = "A sample of a type with a byte array deserializes into that type")]
    public void Byte_array_sample_deserializes()
    {
        var sample = new SampleJsonGenerator().GenerateSample(typeof(Attachment).ToContract());

        JsonSerializer.Deserialize<Attachment>(sample)!.Content.Should().NotBeEmpty();
    }

    public class Flags
    {
        public bool Paid { get; set; } = true;
        public bool? Known { get; set; }
        public List<bool> Each { get; set; } = [];
    }

    [Fact(DisplayName = "A box left unchecked saves as false, or as null when the type allows it")]
    public void Unchecked_box_is_false()
    {
        var fields = Import<Flags>();
        Field(fields, "Each").AddItem();

        var flags = JsonSerializer.Deserialize<Flags>(TemplateFieldModel.ToJson(fields))!;

        flags.Paid.Should().BeFalse();
        flags.Known.Should().BeNull();
        flags.Each.Should().Equal(false);
    }
}
