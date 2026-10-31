using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

/// <summary>Endpoint metadata: the operation reads these query parameters from the query string, which the generator does not see (documented in the OpenAPI contract).</summary>
public sealed record QueryDocumentation(IReadOnlyList<QueryParameter> Parameters);

/// <summary>One documented query parameter; optional.</summary>
public sealed record QueryParameter(string Name, JsonSchemaType Type, string Description);
