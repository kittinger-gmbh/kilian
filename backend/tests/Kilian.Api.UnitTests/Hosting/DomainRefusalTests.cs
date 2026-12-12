using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Kilian.Api.UnitTests.Hosting;

public sealed class DomainRefusalTests
{
    [Fact]
    public void PreconditionFailed_IsTheBare412Problem()
    {
        var result = Assert.IsType<ProblemHttpResult>(DomainRefusal.PreconditionFailed().ToResult());

        Assert.Equal(StatusCodes.Status412PreconditionFailed, result.StatusCode);
        Assert.Empty(result.ProblemDetails.Extensions);
    }

    [Fact]
    public void Conflict_CarriesTheCodeFirstAndThenTheMembers()
    {
        var members = new Dictionary<string, object?> { ["lineIds"] = new[] { 1 } };

        var result = Assert.IsType<ProblemHttpResult>(DomainRefusal.Conflict("zeroQuantity", members).ToResult());

        Assert.Equal(StatusCodes.Status409Conflict, result.StatusCode);
        Assert.Equal(["code", "lineIds"], result.ProblemDetails.Extensions.Keys);
        Assert.Equal("zeroQuantity", result.ProblemDetails.Extensions["code"]);
    }

    [Fact]
    public void PreconditionRequired_IsTheBare428Problem()
    {
        var result = Assert.IsType<ProblemHttpResult>(DomainRefusal.PreconditionRequired().ToResult());

        Assert.Equal(StatusCodes.Status428PreconditionRequired, result.StatusCode);
        Assert.Empty(result.ProblemDetails.Extensions);
    }

    [Fact]
    public void UnsupportedMediaType_Is415()
    {
        var result = Assert.IsAssignableFrom<IStatusCodeHttpResult>(DomainRefusal.UnsupportedMediaType().ToResult());

        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, result.StatusCode);
    }

    [Fact]
    public void InvalidBody_IsA400ValidationProblemWithTheEmptyKey()
    {
        var result = Assert.IsType<ProblemHttpResult>(DomainRefusal.InvalidBody().ToResult());

        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(result.ProblemDetails);
        Assert.Equal(["invalidBody"], problem.Errors[string.Empty]);
    }

    [Fact]
    public void Problem_CarriesStatusDetailAndCode()
    {
        var result = Assert.IsType<ProblemHttpResult>(DomainRefusal.Problem(StatusCodes.Status503ServiceUnavailable, "Nicht erreichbar.", "down").ToResult());

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
        Assert.Equal("Nicht erreichbar.", result.ProblemDetails.Detail);
        Assert.Equal(["code"], result.ProblemDetails.Extensions.Keys);
        Assert.Equal("down", result.ProblemDetails.Extensions["code"]);
    }

    [Fact]
    public void Conflict_WithDetail_CarriesTheDetail()
    {
        var result = Assert.IsType<ProblemHttpResult>(DomainRefusal.Conflict("busy", detail: "Besetzt.").ToResult());

        Assert.Equal(StatusCodes.Status409Conflict, result.StatusCode);
        Assert.Equal("Besetzt.", result.ProblemDetails.Detail);
        Assert.Equal("busy", result.ProblemDetails.Extensions["code"]);
    }
}
