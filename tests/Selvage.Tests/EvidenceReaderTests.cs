using System.Text.Json.Serialization;

namespace Selvage.Tests;

/// <summary>The reader that all documents of Selvage share: what is missing or null where a value has to be makes a document unreadable, and nothing that the tool writes does.</summary>
// issue 482
[TestClass]
public sealed class EvidenceReaderTests
{
    private sealed record Part(string Name, int Number, string? Note, int? Count);

    private sealed record Sample
    {
        public List<string> Many { get; init; } = [];
        public string[] Fixed { get; init; } = [];
        public HashSet<string> Distinct { get; init; } = [];
        public IReadOnlyList<Part> Parts { get; init; } = [];
        public Dictionary<string, string> Map { get; init; } = [];
        public SortedDictionary<string, Part> Sorted { get; init; } = [];
        public List<int> Numbers { get; init; } = [];
        public ResultStatus Status { get; init; }
    }

    private static string Refusal(string json) => Assert.ThrowsExactly<JsonException>(() => EvidenceJson.Read<Sample>(json), json).Message;

    /// <summary><c>OnDeserialized</c> is documented only for objects, and .NET calls it for these as well. This test holds it to that.</summary>
    [TestMethod]
    [DataRow("""{ "many": ["a", null] }""")]
    [DataRow("""{ "fixed": [null] }""")]
    [DataRow("""{ "distinct": [null] }""")]
    [DataRow("""{ "parts": [null] }""")]
    [DataRow("""{ "map": { "a": "b", "c": null } }""")]
    [DataRow("""{ "sorted": { "a": null } }""")]
    public void NullIsNoEntryOfAListOrAMap(string json) => Assert.AreEqual("A list or a map has null as an entry.", Refusal(json));

    [TestMethod]
    [DataRow("""{ "parts": [{ "name": "a" }] }""", "'number'")]
    [DataRow("""{ "parts": [{ "number": 1 }] }""", "'name'")]
    [DataRow("""{ "sorted": { "a": {} } }""", "'name', 'number'")]
    public void AMissingValueIsNamed(string json, string missing) => StringAssert.Contains(Refusal(json), missing);

    [TestMethod]
    [DataRow("0")]
    [DataRow("7")]
    [DataRow("\"0\"")]
    [DataRow("\"7\"")]
    [DataRow("\"Almost\"")]
    public void AnEnumIsReadByItsNameOnly(string value)
    {
        Assert.AreEqual(ResultStatus.Refuted, EvidenceJson.Read<Sample>("""{ "status": "Refuted" }""").Status);
        Refusal($$"""{ "status": {{value}} }""");
    }

    [TestMethod]
    public void WhatMayBeMissingIsNotAskedFor()
    {
        var read = EvidenceJson.Read<Sample>("""{ "many": [], "map": {}, "numbers": [0], "parts": [{ "name": "a", "number": 0 }] }""");
        Assert.AreEqual(new Part("a", 0, null, null), read.Parts.Single());

        // The approved contract is kept as it stands in the file.
        var approved = EvidenceJson.Read<RequiredSet>("""{ "schema": "selvage.required/3", "profile": "p", "rules": [{ "id": "A", "signature": "S", "contract": { "a": [null], "b": null } }] }""");
        Assert.AreEqual("""{ "a": [null], "b": null }""", approved.Rules.Single().Contract!.Value.GetRawText());
    }

    private static IEnumerable<object[]> Documents =>
    [
        [typeof(JobEvidence)], [typeof(ResultDocument)], [typeof(ExplainedRun)], [typeof(Catalog)], [typeof(RequiredSet)], [typeof(ToolchainLock)], [typeof(StoredProof)],
        [typeof(ProofIndex).GetNestedType("Document", BindingFlags.NonPublic)!],
        .. typeof(Cli.Live.LiveRequest).GetNestedTypes().Concat(typeof(Cli.Live.LiveEvent).GetNestedTypes()).Select(kind => new object[] { kind }),
    ];

    /// <summary>With every field, and with only those that cannot be null, each document is read and written again with the same bytes.</summary>
    [TestMethod]
    [DynamicData(nameof(Documents))]
    public void WhatTheToolWritesIsReadAndWrittenWithTheSameBytes(Type document)
    {
        foreach (var full in new[] { true, false })
        {
            var json = JsonSerializer.Serialize(Filled(document, full), document, EvidenceJson.Options);
            Assert.AreEqual(json, JsonSerializer.Serialize(JsonSerializer.Deserialize(json, document, EvidenceJson.Options), document, EvidenceJson.Options));
            Assert.IsTrue(full || !json.Contains(": null", StringComparison.Ordinal), json);
        }
    }

    /// <summary>A value of the type with something in every field, or only in those that need it.</summary>
    private static object Filled(Type type, bool full)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
        {
            return "a \"text\" with ü and <";
        }

        if (type == typeof(JsonElement))
        {
            return JsonElement.Parse("""{"a":null}""");
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1)!;
        }

        if (type.IsPrimitive)
        {
            return Convert.ChangeType(1, type, CultureInfo.InvariantCulture);
        }

        if (type.IsGenericType && type.GetGenericArguments() is var inside)
        {
            var isMap = inside.Length == 2;
            var made = Activator.CreateInstance(type.IsInterface ? isMap ? typeof(Dictionary<,>).MakeGenericType(inside) : typeof(List<>).MakeGenericType(inside) : type)!;
            _ = isMap ? ((System.Collections.IDictionary)made)[Filled(inside[0], full)] = Filled(inside[1], full) : ((System.Collections.IList)made).Add(Filled(inside[0], full));
            return made;
        }

        var nullability = new NullabilityInfoContext();
        var constructor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
        var value = constructor.Invoke([.. constructor.GetParameters().Select(p => full || nullability.Create(p).WriteState == NullabilityState.NotNull ? Filled(p.ParameterType, full) : null)]);
        foreach (var property in type.GetProperties().Where(p => p.SetMethod is not null && p.GetCustomAttribute<JsonIgnoreAttribute>() is null))
        {
            property.SetValue(value, full || nullability.Create(property).WriteState == NullabilityState.NotNull ? Filled(property.PropertyType, full) : null);
        }

        return value;
    }
}
