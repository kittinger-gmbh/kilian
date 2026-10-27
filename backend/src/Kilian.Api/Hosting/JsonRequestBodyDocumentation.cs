namespace Kilian.Api.Hosting;

/// <summary>
/// Endpoint metadata that documents a required <c>application/json</c> request body in the OpenAPI document for
/// endpoints that read the body themselves (a typed body parameter would change route matching).
/// </summary>
public sealed record JsonRequestBodyDocumentation(Type BodyType);
