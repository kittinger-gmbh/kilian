using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Kilian.Api.Hosting;

/// <summary>OpenAPI document (contract) generated at build time into <c>openapi.json</c>.</summary>
/// <remarks>The transformers live in the partial files under <c>Hosting/OpenApi/</c>, grouped by concern.</remarks>
public static partial class OpenApiExtensions
{
    private const string SchemeName = "entra";

    public static IServiceCollection AddKilianOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            // The entity is called Vendor; the contract's Vendor schema is the response record.
            options.CreateSchemaReferenceId = CreateSchemaReferenceId;
            options.AddDocumentTransformer(ApplyDocumentInfo);
            options.AddDocumentTransformer(ApplyRolePermissionSchemas);
            options.AddDocumentTransformer(ApplyCoreSchemas);
            options.AddDocumentTransformer(ApplyDomainSchemas);
            options.AddOperationTransformer(ApplyOperationSchemas);
        });
        return services;
    }

    private static Task ApplyDomainSchemas(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ShapeStockSchemas(document);
        ShapeLabelSchemas(document);
        ShapePosSchemas(document);
        ShapeCustomerSchemas(document);
        ShapePrinterSchemas(document);
        ShapeCardTerminalSchemas(document);
        ShapeCardPaymentSchemas(document);
        ShapeFiscalSchemas(document);
        return Task.CompletedTask;
    }
}
