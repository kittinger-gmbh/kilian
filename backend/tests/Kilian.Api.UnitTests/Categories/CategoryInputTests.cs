using System.Text.Json;
using Kilian.Api.Categories;

namespace Kilian.Api.UnitTests.Categories;

// Assumed API (implemented by T072):
//   public sealed record CategoryInput(string? Name, Guid? ProceedsAccountId, Guid? ParentId)
//   static CategoryInput CategoryInput.From(JsonElement root)   -> lenient: wrong JSON types count as absent; parentId null or absent = top-level
//   string? TrimmedName; IReadOnlyDictionary<string, string[]> Validate()   -> field -> one code
//   public sealed record CategoryUpdateInput(string? Name, Guid? ProceedsAccountId, IReadOnlyList<string> NotChangeable)
//   static CategoryUpdateInput From(JsonElement root)            -> NotChangeable = parentId when present in the body (even null)
public sealed class CategoryInputTests
{
    private static readonly Guid AccountId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private static CategoryInput Create(string json)
    {
        using var document = JsonDocument.Parse(json);
        return CategoryInput.From(document.RootElement);
    }

    private static CategoryUpdateInput Update(string json)
    {
        using var document = JsonDocument.Parse(json);
        return CategoryUpdateInput.From(document.RootElement);
    }

    private static string Valid(string name = "\"Weihnachten\"", string extra = "") =>
        $"{{\"name\":{name},\"proceedsAccountId\":\"{AccountId}\"{extra}}}";

    [Fact]
    public void Validate_ValidTopLevelInput_HasNoErrors()
    {
        var input = Create(Valid());

        Assert.Empty(input.Validate());
        Assert.Null(input.ParentId);
        Assert.Equal(AccountId, input.ProceedsAccountId);
    }

    [Fact]
    public void Validate_WithAParentId_IsValid_AndKeepsTheParent()
    {
        var parent = Guid.NewGuid();

        var input = Create(Valid(extra: $",\"parentId\":\"{parent}\""));

        Assert.Empty(input.Validate());
        Assert.Equal(parent, input.ParentId);
    }

    [Fact]
    public void Validate_ParentIdNull_IsATopLevelCategory()
    {
        var input = Create(Valid(extra: ",\"parentId\":null"));

        Assert.Empty(input.Validate());
        Assert.Null(input.ParentId);
    }

    [Theory]
    [InlineData("{\"proceedsAccountId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"name\":null,\"proceedsAccountId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"name\":\"\",\"proceedsAccountId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"name\":\"   \",\"proceedsAccountId\":\"00000000-0000-0000-0000-000000000001\"}")]
    [InlineData("{\"name\":5,\"proceedsAccountId\":\"00000000-0000-0000-0000-000000000001\"}")]
    public void Validate_NameMissingBlankOrNotAString_IsRequired(string json)
    {
        Assert.Equal(["required"], Create(json).Validate()["name"]);
    }

    [Fact]
    public void Validate_Name_IsTrimmed()
    {
        var input = Create(Valid("\"  Weihnachten  \""));

        Assert.Equal("Weihnachten", input.TrimmedName);
        Assert.Empty(input.Validate());
    }

    [Fact]
    public void Validate_NameOfExactlyHundredCharacters_IsValid_AfterTrimming()
    {
        var name = new string('a', 100);

        Assert.Empty(Create(Valid($"\"  {name} \"")).Validate());
    }

    [Fact]
    public void Validate_NameOfHundredAndOneCharacters_IsTooLong()
    {
        var name = new string('a', 101);

        Assert.Equal(["tooLong"], Create(Valid($"\"{name}\"")).Validate()["name"]);
    }

    [Theory]
    [InlineData("a\\u0000b")]
    [InlineData("a\\u001Fb")]
    [InlineData("a\\u007Fb")]
    [InlineData("a\\nb")]
    [InlineData("a\\tb")]
    public void Validate_NameWithControlCharacters_IsInvalidCharacters(string escaped)
    {
        Assert.Equal(["invalidCharacters"], Create(Valid($"\"{escaped}\"")).Validate()["name"]);
    }

    [Fact]
    public void Validate_NameContainingTheDisplaySeparator_IsAllowed()
    {
        Assert.Empty(Create(Valid("\"Weihnachten | Kerzen\"")).Validate());
    }

    [Theory]
    [InlineData("{\"name\":\"A\"}")]
    [InlineData("{\"name\":\"A\",\"proceedsAccountId\":null}")]
    [InlineData("{\"name\":\"A\",\"proceedsAccountId\":\"not-a-guid\"}")]
    [InlineData("{\"name\":\"A\",\"proceedsAccountId\":5}")]
    public void Validate_ProceedsAccountIdMissingNullOrMalformed_IsRequired(string json)
    {
        Assert.Equal(["required"], Create(json).Validate()["proceedsAccountId"]);
    }

    [Fact]
    public void Validate_ReportsEveryFieldOnce()
    {
        var errors = Create("{}").Validate();

        Assert.Equal(["name", "proceedsAccountId"], errors.Keys.Order().ToArray());
        Assert.All(errors.Values, codes => Assert.Single(codes));
    }

    [Fact]
    public void Update_ValidBody_HasNoErrors_AndNoFixedFields()
    {
        var input = Update(Valid());

        Assert.Empty(input.Validate());
        Assert.Empty(input.NotChangeable);
        Assert.Equal("Weihnachten", input.TrimmedName);
        Assert.Equal(AccountId, input.ProceedsAccountId);
    }

    [Theory]
    [InlineData(",\"parentId\":\"00000000-0000-0000-0000-000000000002\"")]
    [InlineData(",\"parentId\":null")]
    public void Update_WithParentId_IsNotChangeable_EvenWithNull(string extra)
    {
        var errors = Update(Valid(extra: extra)).Validate();

        Assert.Equal(["notChangeable"], errors["parentId"]);
        Assert.DoesNotContain("name", errors.Keys);
    }

    [Fact]
    public void Update_NameRules_AsForCreate()
    {
        Assert.Equal(["required"], Update("{\"proceedsAccountId\":\"00000000-0000-0000-0000-000000000001\"}").Validate()["name"]);
        Assert.Equal(["tooLong"], Update(Valid($"\"{new string('a', 101)}\"")).Validate()["name"]);
        Assert.Equal(["invalidCharacters"], Update(Valid("\"a\\u0000b\"")).Validate()["name"]);
    }

    [Fact]
    public void Update_ProceedsAccountIdMissing_IsRequired()
    {
        Assert.Equal(["required"], Update("{\"name\":\"A\"}").Validate()["proceedsAccountId"]);
    }
}
