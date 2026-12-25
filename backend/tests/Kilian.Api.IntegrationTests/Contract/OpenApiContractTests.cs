using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Serialization;

namespace Kilian.Api.IntegrationTests.Contract;

/// <summary>
/// The generated <c>openapi.json</c> (build output, consumed by the frontend type generation) must match the
/// hand-written contracts of <b>all</b> features (<c>specs/*/contracts/openapi.yaml</c>, merged in folder order; a later
/// feature wins for a schema defined twice): paths, operationIds, status codes and schema fields (research R12).
/// A feature whose <c>contracts/</c> folder holds the file <see cref="PendingMarker"/> is planned but not implemented yet
/// and is left out until its implementing tasks remove the marker.
/// </summary>
public sealed class OpenApiContractTests
{
    /// <summary>Marks a feature contract as planned only (for example specs/011 before its endpoints exist).</summary>
    private const string PendingMarker = "IMPLEMENTATION_PENDING";

    private static readonly string[] Methods = ["get", "post", "put", "patch", "delete"];

    private readonly JsonObject _contract = LoadContract();
    private readonly JsonObject _generated = LoadGenerated();

    [Fact]
    public void Paths_MatchTheContract() =>
        AssertSameKeys("paths", Keys(_contract["paths"]), Keys(_generated["paths"]));

    [Fact]
    public void Operations_MatchTheContract()
    {
        foreach (var (path, contractItem) in _contract["paths"]!.AsObject())
        {
            var generatedItem = _generated["paths"]![path]?.AsObject();
            Assert.True(generatedItem is not null, $"Path {path} is missing from openapi.json.");
            AssertSameKeys($"{path} operations", OperationMethods(contractItem), OperationMethods(generatedItem));
            foreach (var method in OperationMethods(contractItem))
            {
                var expected = contractItem![method]!.AsObject();
                var actual = generatedItem[method]!.AsObject();
                var where = $"{method.ToUpperInvariant()} {path}";
                Assert.True(
                    (string?)expected["operationId"] == (string?)actual["operationId"],
                    $"{where}: operationId '{actual["operationId"]}' differs from contract '{expected["operationId"]}'.");
                AssertSameKeys($"{where} responses", Keys(expected["responses"]), Keys(actual["responses"]));
                Assert.True(
                    IsAnonymous(expected) == IsAnonymous(actual),
                    $"{where}: anonymous access differs from the contract.");
            }
        }
    }

    [Fact]
    public void RequestBodiesAndResponseSchemas_MatchTheContract()
    {
        foreach (var (path, contractItem) in _contract["paths"]!.AsObject())
        {
            foreach (var method in OperationMethods(contractItem))
            {
                var actual = _generated["paths"]![path]?[method]?.AsObject();
                Assert.True(actual is not null, $"{method.ToUpperInvariant()} {path} is missing from openapi.json.");
                var expected = contractItem![method]!.AsObject();
                var where = $"{method.ToUpperInvariant()} {path}";

                Assert.Equal(SchemaRef(expected["requestBody"]), SchemaRef(actual["requestBody"]));
                foreach (var (status, response) in expected["responses"]!.AsObject())
                {
                    var contractSchema = SchemaRef(Resolve(_contract, response));
                    if (contractSchema is not null)
                    {
                        Assert.True(
                            contractSchema == SchemaRef(actual["responses"]![status]),
                            $"{where} {status}: response schema differs from the contract ('{contractSchema}').");
                    }
                }
            }
        }
    }

    [Fact]
    public void Schemas_MatchTheContract()
    {
        var expected = _contract["components"]!["schemas"]!.AsObject();
        var actual = _generated["components"]!["schemas"]!.AsObject();

        var missingSchemas = Keys(expected).Where(name => !actual.ContainsKey(name)).ToArray();
        Assert.True(
            missingSchemas.Length == 0,
            $"Schemas in the contract but not in openapi.json ({missingSchemas.Length}): {string.Join(", ", missingSchemas)}");

        // AppConfig is served by a minimal-API lambda without a typed contract in the generated document.
        var failures = new List<string>();
        foreach (var (name, schema) in expected)
        {
            try
            {
                AssertSchema(name, schema!.AsObject(), actual[name]!.AsObject());
            }
            catch (Xunit.Sdk.XunitException ex)
            {
                failures.Add(ex.Message);
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} schema(s) differ from the contract:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    private void AssertSchema(string name, JsonObject contract, JsonObject generated)
    {
        if (contract["enum"] is JsonArray contractEnum)
        {
            Assert.Equal(contractEnum.Select(v => (string?)v).Order(), ((JsonArray)generated["enum"]!).Select(v => (string?)v).Order());
            return;
        }

        var expectedShape = Flatten(_contract, contract, name);
        var actualShape = Flatten(_generated, generated, name);

        AssertSameKeys($"schema {name} properties", [.. expectedShape.Properties.Keys.Order(StringComparer.Ordinal)], [.. actualShape.Properties.Keys.Order(StringComparer.Ordinal)]);
        AssertSameKeys(
            $"schema {name} required",
            [.. expectedShape.Required.Order(StringComparer.Ordinal)],
            [.. actualShape.Required.Order(StringComparer.Ordinal)]);
        foreach (var (property, contractProperty) in expectedShape.Properties)
        {
            var generatedProperty = actualShape.Properties[property];
            Assert.True(
                (string?)contractProperty?["$ref"] == (string?)generatedProperty?["$ref"]
                    || contractProperty?["$ref"] is null,
                $"{name}.{property}: $ref differs from the contract.");
            if (contractProperty?["format"] is { } format)
            {
                Assert.Equal((string?)format, (string?)generatedProperty?["format"]);
            }
        }
    }

    /// <summary>
    /// The union of properties and required names of a schema, following <c>allOf</c> members
    /// (inline objects, or <c>$ref</c>s resolved against the same document).
    /// </summary>
    private static (Dictionary<string, JsonNode?> Properties, HashSet<string> Required) Flatten(JsonObject root, JsonObject schema, string where)
    {
        var properties = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal);
        Collect(schema, where, 0);
        return (properties, required);

        void Collect(JsonObject node, string path, int depth)
        {
            Assert.True(depth < 16, $"{path}: allOf/$ref nesting too deep (cycle?).");
            if (node["$ref"] is { } reference)
            {
                var resolved = Resolve(root, node);
                Assert.True(resolved is JsonObject, $"{path}: $ref '{(string?)reference}' cannot be resolved.");
                Collect(resolved!.AsObject(), $"{path} -> {(string?)reference}", depth + 1);
                return;
            }

            foreach (var (property, value) in node["properties"] as JsonObject ?? [])
            {
                properties[property] = value;
            }

            foreach (var name in node["required"] as JsonArray ?? [])
            {
                required.Add((string)name!);
            }

            var members = node["allOf"] as JsonArray ?? [];
            for (var i = 0; i < members.Count; i++)
            {
                Collect(members[i]!.AsObject(), $"{path}.allOf[{i}]", depth + 1);
            }
        }
    }

    /// <summary>Fails with the exact difference: what the contract has and the app lacks, and the other way round.</summary>
    private static void AssertSameKeys(string what, string[] contract, string[] generated)
    {
        var missing = contract.Except(generated).ToArray();
        var extra = generated.Except(contract).ToArray();
        Assert.True(
            missing.Length == 0 && extra.Length == 0,
            $"{what} differ from the contract.{Environment.NewLine}"
            + $"  In the contract but not in openapi.json ({missing.Length}): {string.Join(", ", missing)}{Environment.NewLine}"
            + $"  In openapi.json but not in the contract ({extra.Length}): {string.Join(", ", extra)}");
    }

    private static string[] Keys(JsonNode? node) => node is JsonObject obj ? [.. obj.Select(p => p.Key).Order(StringComparer.Ordinal)] : [];

    private static string[] OperationMethods(JsonNode? pathItem) =>
        [.. Methods.Where(m => pathItem?[m] is not null)];

    // No explicit security, or an explicit empty list, means the operation is anonymous for the contract
    // only when it overrides the global requirement with [].
    private static bool IsAnonymous(JsonObject operation) => operation["security"] is JsonArray { Count: 0 };

    private static JsonNode? Resolve(JsonObject root, JsonNode? node)
    {
        if (node?["$ref"] is { } reference)
        {
            var target = (JsonNode)root;
            foreach (var segment in ((string)reference!).TrimStart('#', '/').Split('/'))
            {
                target = target[segment]!;
            }

            return target;
        }

        return node;
    }

    private static string? SchemaRef(JsonNode? bodyOrResponse) =>
        (string?)bodyOrResponse?["content"]?.AsObject().FirstOrDefault().Value?["schema"]?["$ref"];

    private static JsonObject LoadContract()
    {
        var specs = Path.Combine(RepoRoot(), "specs");
        var files = Directory.GetDirectories(specs)
            .Order(StringComparer.Ordinal)
            .Select(dir => Path.Combine(dir, "contracts", "openapi.yaml"))
            .Where(File.Exists)
            .Where(file => !File.Exists(Path.Combine(Path.GetDirectoryName(file)!, PendingMarker)))
            .ToArray();
        Assert.True(files.Length > 0, $"No specs/*/contracts/openapi.yaml found under {specs}.");

        var merged = new JsonObject { ["paths"] = new JsonObject(), ["components"] = new JsonObject() };
        foreach (var file in files)
        {
            var yaml = File.ReadAllText(file);
            var graph = new DeserializerBuilder().Build().Deserialize<object>(yaml);
            var json = new SerializerBuilder().JsonCompatible().Build().Serialize(graph);
            var document = JsonNode.Parse(json)!.AsObject();

            Merge((JsonObject)merged["paths"]!, document["paths"] as JsonObject);
            foreach (var (section, content) in document["components"]?.AsObject() ?? [])
            {
                var target = merged["components"]!.AsObject();
                target[section] ??= new JsonObject();
                Merge((JsonObject)target[section]!, content as JsonObject);
            }
        }

        return merged;
    }

    // Later features win; a path shared by two features would be replaced as a whole.
    private static void Merge(JsonObject target, JsonObject? source)
    {
        foreach (var (key, value) in source ?? [])
        {
            target[key] = value?.DeepClone();
        }
    }

    private static JsonObject LoadGenerated() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "backend", "src", "Kilian.Api", "openapi.json")), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true })!.AsObject();

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (global.json) not found.");
    }
}
