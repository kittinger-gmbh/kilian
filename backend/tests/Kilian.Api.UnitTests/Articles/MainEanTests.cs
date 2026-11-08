using Kilian.Api.Articles;

namespace Kilian.Api.UnitTests.Articles;

// Assumed API (implemented by T012), data-model.md "Main EAN rule":
//   public static class MainEan
//   {
//       MainEanResult Resolve(string? current, IReadOnlyList<StoredEan> kept, IReadOnlyList<string> added, string? requested)
//   }
//   public sealed record StoredEan(string Ean, long AddedOrder);
//   public sealed record MainEanResult(string? MainEan, string? Error);   // Error = "notInList" or null
// current: the stored main EAN before the save (null when none); kept: the stored EANs that stay, with their AddedOrder;
// added: the new EANs in request order, the generated custom EAN last; requested: the request's mainEan, if any.
public sealed class MainEanTests
{
    private const string Ean1 = "4006381333931";
    private const string Ean2 = "96385074";
    private const string Ean3 = "0036000291452";
    private const string Custom = "2100000000005";

    [Fact]
    public void RequestedMain_InTheNewList_Wins()
    {
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [new StoredEan(Ean1, 1)],
            added: [Ean2],
            requested: Ean2);

        Assert.Equal(Ean2, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void RequestedMain_OfAKeptEan_Wins_OverTheCurrentMain()
    {
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [new StoredEan(Ean1, 1), new StoredEan(Ean2, 2)],
            added: [],
            requested: Ean2);

        Assert.Equal(Ean2, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void RequestedMain_NotInTheNewList_IsNotInList()
    {
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [new StoredEan(Ean1, 1)],
            added: [],
            requested: Ean2);

        Assert.Null(result.MainEan);
        Assert.Equal("notInList", result.Error);
    }

    [Fact]
    public void NoRequest_CurrentMainIsKept()
    {
        var result = MainEan.Resolve(
            current: Ean2,
            kept: [new StoredEan(Ean1, 1), new StoredEan(Ean2, 5)],
            added: [],
            requested: null);

        Assert.Equal(Ean2, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void CurrentMainRemoved_EarliestAddedKeptEanBecomesMain()
    {
        // Ean3 was added first (AddedOrder 1), Ean2 later (AddedOrder 7): the lowest AddedOrder wins, not the list position.
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [new StoredEan(Ean2, 7), new StoredEan(Ean3, 1)],
            added: [],
            requested: null);

        Assert.Equal(Ean3, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void NoCurrentMain_FirstNewEanInRequestOrderBecomesMain()
    {
        var result = MainEan.Resolve(
            current: null,
            kept: [],
            added: [Ean2, Ean1],
            requested: null);

        Assert.Equal(Ean2, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void CustomEan_IsMainOnlyAfterAllListedEans()
    {
        // The caller passes the generated custom EAN last; it must not win over a listed EAN.
        var result = MainEan.Resolve(
            current: null,
            kept: [],
            added: [Ean1, Custom],
            requested: null);

        Assert.Equal(Ean1, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void OnlyCustomEan_BecomesMain()
    {
        var result = MainEan.Resolve(
            current: null,
            kept: [],
            added: [Custom],
            requested: null);

        Assert.Equal(Custom, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void EmptyList_HasNoMain()
    {
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [],
            added: [],
            requested: null);

        Assert.Null(result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void AddingAFurtherEan_KeepsTheMain()
    {
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [new StoredEan(Ean1, 1)],
            added: [Ean2],
            requested: null);

        Assert.Equal(Ean1, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void RemovingTheMain_PicksTheEarliestRemaining()
    {
        var result = MainEan.Resolve(
            current: Ean1,
            kept: [new StoredEan(Ean3, 4), new StoredEan(Ean2, 2)],
            added: [],
            requested: null);

        Assert.Equal(Ean2, result.MainEan);
        Assert.Null(result.Error);
    }

    [Fact]
    public void ExactlyOneMain_WhenAnyEanRemains()
    {
        // Whatever is kept or added, a non-empty list yields exactly one main that is part of the new list.
        var result = MainEan.Resolve(
            current: null,
            kept: [new StoredEan(Ean3, 3)],
            added: [Ean1, Custom],
            requested: Custom);

        Assert.Equal(Custom, result.MainEan);
        Assert.Null(result.Error);
    }
}
