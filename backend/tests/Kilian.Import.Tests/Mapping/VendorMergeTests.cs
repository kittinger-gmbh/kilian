using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Mapping;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Mapping;

/// <summary>
/// Vendors with the same name are merged; differing factors become questions that are asked only by <see cref="VendorMerge.Resolve"/>,
/// after the blocking decision, and pre-given answers are refused by <see cref="VendorMerge.CheckAnswers"/> (research R6).
/// </summary>
public sealed class VendorMergeTests
{
    /// <summary>Records the questions and answers with a fixed choice (null = no answer).</summary>
    private sealed class FakeAsker(decimal? answer) : IVendorFactorAsker
    {
        public List<string> Questions { get; } = [];

        public decimal? Ask(string questionText, IReadOnlyList<decimal> choices)
        {
            Questions.Add(questionText);
            return answer;
        }
    }

    [Fact]
    public void NamesEqualAfterTrimmingIgnoringCaseMerge()
    {
        var result = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut"), Fixtures.Vendor(2, "  schaut ")],
            [],
            new Findings());

        var group = Assert.Single(result.Groups);
        Assert.Equal(new[] { 1, 2 }, group.OldIds);
        Assert.Equal(1, result.SurvivorByVendorOldId[2]);
    }

    [Fact]
    public void MergedVendorTakesTheNameOfTheLowestOldId()
    {
        var result = VendorMerge.Merge(
            [Fixtures.Vendor(5, "Schaut"), Fixtures.Vendor(2, "SCHAUT")],
            [],
            new Findings());

        Assert.Equal("SCHAUT", Assert.Single(result.Groups).Name);
    }

    [Fact]
    public void EqualFactorsAreMergedWithAWarningAndNoQuestion()
    {
        var findings = new Findings();

        var result = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 2.5m)],
            [],
            findings);

        Assert.Empty(result.Questions);
        Assert.False(result.Cancelled);
        Assert.Equal(2.5m, Assert.Single(result.Groups).Factor);
        var warning = Assert.Single(findings.Of(FindingSeverity.Warning));
        Assert.Equal("vendorMerged", warning.Code);
    }

    [Fact]
    public void DifferingFactorsAreRecordedAsAQuestionWithoutBeingAsked()
    {
        var findings = new Findings();

        var result = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            findings);

        var question = Assert.Single(result.Questions);
        Assert.Equal(1, question.SurvivorOldId);
        Assert.Equal(new[] { 2.5m, 3.0m }, question.Factors);
        Assert.Null(Assert.Single(result.Groups).Factor);
        Assert.Empty(findings.All);
    }

    [Fact]
    public void ResolveAsksTheOperatorWithTheExactQuestionText()
    {
        var articles = new[]
        {
            Fixtures.Article(10, vendor: 1), Fixtures.Article(11, vendor: 1), Fixtures.Article(12, vendor: 1),
            Fixtures.Article(13, vendor: 2),
        };
        var asker = new FakeAsker(3.0m);
        var findings = new Findings();
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            articles,
            findings);

        var result = VendorMerge.Resolve(merged, [], asker, findings);

        var expected = string.Join(
            "\n",
            "Lieferanten werden zusammengeführt: \"Schaut\" (alt 1, Faktor 2,5, 3 Artikel), \"schaut\" (alt 2, Faktor 3,0, 1 Artikel)",
            "Welchen Kalkulationsfaktor soll der zusammengeführte Lieferant bekommen?",
            "  1) 2,5",
            "  2) 3,0",
            "Auswahl:");
        Assert.Equal(expected, Assert.Single(asker.Questions));
        Assert.Equal(3.0m, Assert.Single(result.Groups).Factor);
        Assert.False(result.Cancelled);
    }

    [Fact]
    public void ChosenFactorIsRecordedAsAnswerAndWarningFollows()
    {
        var findings = new Findings();
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            findings);

        VendorMerge.Resolve(merged, [], new FakeAsker(2.5m), findings);

        Assert.Equal("vendorFactorDiffers", Assert.Single(findings.Of(FindingSeverity.Answer)).Code);
        Assert.Equal("vendorMerged", Assert.Single(findings.Of(FindingSeverity.Warning)).Code);
    }

    [Fact]
    public void PreGivenAnswerMatchingAFactorIsUsedWithoutAsking()
    {
        var asker = new FakeAsker(null);
        var findings = new Findings();
        var answers = new[] { new VendorFactorAnswer("SCHAUT", 3.0m) };
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            findings);

        Assert.Empty(VendorMerge.CheckAnswers(merged, answers, findings));
        var result = VendorMerge.Resolve(merged, answers, asker, findings);

        Assert.Empty(asker.Questions);
        Assert.Equal(3.0m, Assert.Single(result.Groups).Factor);
        Assert.Equal("vendorFactorDiffers", Assert.Single(findings.Of(FindingSeverity.Answer)).Code);
        Assert.Empty(findings.Of(FindingSeverity.Blocking));
    }

    [Fact]
    public void PreGivenAnswerNotAmongTheFactorsIsRefusedAsBlockingAndNotAsked()
    {
        var findings = new Findings();
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            findings);

        var errors = VendorMerge.CheckAnswers(merged, [new VendorFactorAnswer("Schaut", 4.0m)], findings);

        var message = Assert.Single(errors);
        Assert.Contains("Antwort", message, StringComparison.Ordinal);
        Assert.Contains("ist keiner der Faktoren", message, StringComparison.Ordinal);
        var refusal = Assert.Single(findings.Of(FindingSeverity.Blocking));
        Assert.Equal("vendorFactorDiffers", refusal.Code);
        Assert.Equal(new[] { 1, 2 }, refusal.OldIds);
        Assert.Equal("4,0", refusal.Value);
    }

    [Fact]
    public void AnswerForAVendorWithoutDifferingFactorsIsNotChecked()
    {
        var findings = new Findings();
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 2.5m)],
            [],
            findings);

        Assert.Empty(VendorMerge.CheckAnswers(merged, [new VendorFactorAnswer("Schaut", 4.0m)], findings));
        Assert.Empty(findings.Of(FindingSeverity.Blocking));
    }

    [Fact]
    public void DifferingFactorsWithoutAnswerAndWithoutTerminalCancel()
    {
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            new Findings());

        var result = VendorMerge.Resolve(merged, [], null, new Findings());

        Assert.True(result.Cancelled);
    }

    [Fact]
    public void OperatorGivingNoAnswerCancels()
    {
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            new Findings());

        var result = VendorMerge.Resolve(merged, [], new FakeAsker(null), new Findings());

        Assert.True(result.Cancelled);
    }

    [Fact]
    public void PreGivenAnswerMakesTheTerminalUnnecessary()
    {
        var merged = VendorMerge.Merge(
            [Fixtures.Vendor(1, "Schaut", 2.5m), Fixtures.Vendor(2, "schaut", 3.0m)],
            [],
            new Findings());

        var result = VendorMerge.Resolve(merged, [new VendorFactorAnswer("Schaut", 2.5m)], null, new Findings());

        Assert.False(result.Cancelled);
        Assert.Equal(2.5m, Assert.Single(result.Groups).Factor);
    }
}
