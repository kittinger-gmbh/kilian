using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting;
using YamlDotNet.Serialization;

namespace Kilian.Api.IntegrationTests.Contract;

/// <summary>
/// The generated <c>openapi.json</c> (build output, consumed by the frontend type generation) must match the
/// hand-written contract <c>specs/001-app-foundation/contracts/openapi.yaml</c>: paths, operationIds, status codes
/// and schema fields.
/// </summary>
public sealed class OpenApiContractTests
{
    private static readonly string[] Methods = ["get", "post", "put", "patch", "delete"];

    private readonly JsonObject _contract = LoadContract();
    private readonly JsonObject _generated = LoadGenerated();

    [Fact]
    public void InfoVersion_IsTheReleaseVersion() =>
        Assert.Equal(ReleaseVersion.Current, (string?)_generated["info"]!["version"]);

    [Fact]
    public void Paths_MatchTheContract() =>
        Assert.Equal(Keys(_contract["paths"]), Keys(_generated["paths"]));

    [Fact]
    public void Operations_MatchTheContract()
    {
        foreach (var (path, contractItem) in _contract["paths"]!.AsObject())
        {
            var generatedItem = _generated["paths"]![path]?.AsObject();
            Assert.True(generatedItem is not null, $"Path {path} is missing from openapi.json.");
            Assert.Equal(OperationMethods(contractItem), OperationMethods(generatedItem));
            foreach (var method in OperationMethods(contractItem))
            {
                var expected = contractItem![method]!.AsObject();
                var actual = generatedItem[method]!.AsObject();
                var where = $"{method.ToUpperInvariant()} {path}";
                Assert.True(
                    (string?)expected["operationId"] == (string?)actual["operationId"],
                    $"{where}: operationId '{actual["operationId"]}' differs from contract '{expected["operationId"]}'.");
                Assert.Equal(Keys(expected["responses"]), Keys(actual["responses"]));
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
                var expected = contractItem![method]!.AsObject();
                var actual = _generated["paths"]![path]![method]!.AsObject();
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

        // AppConfig is served by a minimal-API lambda without a typed contract in the generated document.
        foreach (var (name, schema) in expected)
        {
            Assert.True(actual.ContainsKey(name), $"Schema {name} is missing from openapi.json.");
            var contract = schema!.AsObject();
            var generated = actual[name]!.AsObject();

            if (contract["enum"] is JsonArray contractEnum)
            {
                Assert.Equal(contractEnum.Select(v => (string?)v).Order(), ((JsonArray)generated["enum"]!).Select(v => (string?)v).Order());
                continue;
            }

            Assert.Equal(Keys(contract["properties"]), Keys(generated["properties"]));
            Assert.Equal(
                ((JsonArray?)contract["required"] ?? []).Select(v => (string?)v).Order(),
                ((JsonArray?)generated["required"] ?? []).Select(v => (string?)v).Order());
            foreach (var (property, contractProperty) in contract["properties"]!.AsObject())
            {
                var generatedProperty = generated["properties"]![property]!;
                Assert.True(
                    (string?)contractProperty!["$ref"] == (string?)generatedProperty["$ref"]
                        || contractProperty["$ref"] is null,
                    $"{name}.{property}: $ref differs from the contract.");
                if (contractProperty["format"] is { } format)
                {
                    Assert.Equal((string?)format, (string?)generatedProperty["format"]);
                }
            }
        }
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
        var yaml = File.ReadAllText(Path.Combine(RepoRoot(), "specs", "001-app-foundation", "contracts", "openapi.yaml"));
        var graph = new DeserializerBuilder().Build().Deserialize<object>(yaml);
        var json = new SerializerBuilder().JsonCompatible().Build().Serialize(graph);
        return JsonNode.Parse(json)!.AsObject();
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
