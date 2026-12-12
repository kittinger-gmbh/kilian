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
}
