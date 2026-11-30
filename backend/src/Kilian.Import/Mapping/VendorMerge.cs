using Kilian.Import.Checks;
using Kilian.Import.Cli;
using Kilian.Import.Legacy;
using Kilian.Import.Report;

namespace Kilian.Import.Mapping;

/// <summary>One merged vendor.</summary>
/// <param name="SurvivorOldId">The lowest old vendor id of the group; the group's key.</param>
/// <param name="Name">The name of the survivor, cleaned.</param>
/// <param name="Factor">The factor of the merged vendor; null when no member has one, or while a question is still open (see <see cref="VendorMergeResult.Questions"/>); the preview of a blocked run keeps it null.</param>
/// <param name="OldIds">All old vendor ids of the group, ascending.</param>
public sealed record VendorGroup(int SurvivorOldId, string Name, decimal? Factor, IReadOnlyList<int> OldIds);

/// <summary>
/// A vendor merge whose members have differing factors: the operator decides the factor (research R6). Recorded by
/// <see cref="VendorMerge.Merge"/> without asking; asked by <see cref="VendorMerge.Resolve"/> after the blocking decision.
/// </summary>
/// <param name="SurvivorOldId">The old id of the survivor, the group's key.</param>
/// <param name="Name">The name of the merged vendor (cleaned, the survivor's).</param>
/// <param name="Entries">The members, ascending by old id, as shown in the question.</param>
/// <param name="Factors">The distinct factors, ascending; the choices of the question.</param>
public sealed record VendorQuestion(
    int SurvivorOldId,
    string Name,
    IReadOnlyList<VendorQuestionEntry> Entries,
    IReadOnlyList<decimal> Factors);

/// <summary>The result of the vendor merge (research R6).</summary>
/// <param name="Groups">One group per merged vendor, singletons included, in order of their lowest old id.</param>
/// <param name="SurvivorByVendorOldId">Old vendor id to the survivor's old id.</param>
/// <param name="Questions">The merges with differing factors, ascending by survivor. After <see cref="VendorMerge.Resolve"/> they carry the answers.</param>
/// <param name="Cancelled">True when a question could not be answered (no terminal, no pre-given answer, no answer given). The run ends with exit code 5.</param>
public sealed record VendorMergeResult(
    IReadOnlyList<VendorGroup> Groups,
    IReadOnlyDictionary<int, int> SurvivorByVendorOldId,
    IReadOnlyList<VendorQuestion> Questions,
    bool Cancelled);

/// <summary>
/// Merges vendors with the same name (trimmed, ignoring case; research R6). Equal factors are merged with a <c>vendorMerged</c> warning.
/// Differing factors become a <see cref="VendorQuestion"/>: <see cref="Merge"/> asks nothing, so the checks can run to the end. The
/// run first refuses pre-given <c>--vendor-factor</c> answers that match none of the factors (<see cref="CheckAnswers"/>), and only
/// after the blocking decision asks (<see cref="Resolve"/>): a pre-given answer matching a factor, else the operator, one question per
/// group, ascending by survivor. Null factors are ignored when the distinct factors are counted. The merged vendor takes the name of the
/// lowest old id.
/// </summary>
public static class VendorMerge
{
    /// <summary>
    /// Merges the vendors without asking. Records the open questions and the <c>vendorMerged</c> warnings of the merges with a known factor.
    /// </summary>
    /// <param name="vendors">All old vendors.</param>
    /// <param name="articles">All old articles, for the article counts shown in the question.</param>
    /// <param name="findings">Receives the <c>vendorMerged</c> warnings of the merges with equal factors.</param>
    /// <returns>The groups, the survivor map and the open questions.</returns>
    public static VendorMergeResult Merge(
        IReadOnlyList<LegacyVendor> vendors,
        IReadOnlyList<LegacyArticle> articles,
        Findings findings)
    {
        var articleCounts = articles.Where(article => article.VendorOldId is not null)
            .GroupBy(article => article.VendorOldId!.Value)
            .ToDictionary(group => group.Key, group => group.Count());

        var result = new List<VendorGroup>();
        var survivorByVendor = new Dictionary<int, int>();
        var questions = new List<VendorQuestion>();

        foreach (var members in GroupByName(vendors))
        {
            var survivor = members[0];
            var name = CleanName(survivor.Name);
            var factors = members.Where(member => member.Factor is not null)
                .Select(member => member.Factor!.Value)
                .Distinct()
                .OrderBy(factor => factor)
                .ToList();
            var entries = members.Select(member => Entry(member, articleCounts)).ToList();

            decimal? factor = factors.Count == 1 ? factors[0] : null;

            if (factors.Count > 1)
            {
                questions.Add(new VendorQuestion(survivor.OldId, name, entries, factors));
            }
            else if (members.Count > 1)
            {
                WarnMerged(findings, entries, name, factor);
            }

            foreach (var member in members)
            {
                survivorByVendor[member.OldId] = survivor.OldId;
            }

            result.Add(new VendorGroup(survivor.OldId, name, factor, members.Select(member => member.OldId).ToList()));
        }

        return new VendorMergeResult(result, survivorByVendor, questions, Cancelled: false);
    }

    /// <summary>
    /// Refuses the pre-given <c>--vendor-factor</c> answers that match none of the factors of an open question. Each refusal is a
    /// blocking <c>vendorFactorDiffers</c> finding. Answers for vendors without an open question are not checked.
    /// </summary>
    /// <param name="result">The result of <see cref="Merge"/>.</param>
    /// <param name="answers">The pre-given answers.</param>
    /// <param name="findings">Receives one blocking finding per refused answer.</param>
    /// <returns>The German messages of the refused answers; empty when all answers are usable.</returns>
    public static IReadOnlyList<string> CheckAnswers(
        VendorMergeResult result,
        IReadOnlyList<VendorFactorAnswer> answers,
        Findings findings)
    {
        var messages = new List<string>();
        foreach (var question in result.Questions)
        {
            var answer = FindAnswer(answers, question.Name);
            if (answer is null || question.Factors.Contains(answer.Factor))
            {
                continue;
            }

            var factors = string.Join(", ", question.Factors.Select(factor => VendorFactorQuestion.FormatFactor(factor)));
            var message = $"Antwort \"--vendor-factor {answer.Name}={VendorFactorQuestion.FormatFactor(answer.Factor)}\" ist keiner der "
                + $"Faktoren von \"{question.Name}\" ({factors}).";
            findings.Add(new Finding(
                FindingSeverity.Blocking,
                "vendorFactorDiffers",
                question.Entries.Select(entry => entry.OldId).ToList(),
                question.Name,
                VendorFactorQuestion.FormatFactor(answer.Factor),
                message));
            messages.Add(message);
        }

        return messages;
    }

    /// <summary>
    /// Applies the pre-given answers without asking, for the preview of a blocked run (research R6). A pre-given answer matching one of the
    /// factors is recorded like in <see cref="Resolve"/>. Every other question stays open: it is recorded as an answer without a factor,
    /// and its merged vendor keeps no factor, so no buying price is derived from a selling price for it. Nothing is asked.
    /// </summary>
    /// <param name="result">The result of <see cref="Merge"/>.</param>
    /// <param name="answers">The pre-given answers (already checked by <see cref="CheckAnswers"/>).</param>
    /// <param name="findings">Receives the answers, warnings and the open questions.</param>
    /// <returns>The result with the factors of the answered merges; the open merges have no factor.</returns>
    public static VendorMergeResult ApplyAnswers(
        VendorMergeResult result,
        IReadOnlyList<VendorFactorAnswer> answers,
        Findings findings)
    {
        var chosen = new Dictionary<int, decimal>();
        foreach (var question in result.Questions)
        {
            var answer = FindAnswer(answers, question.Name);
            if (answer is not null && question.Factors.Contains(answer.Factor))
            {
                chosen[question.SurvivorOldId] = answer.Factor;
                Record(findings, question, answer.Factor, "vorgegeben (--vendor-factor)");
                continue;
            }

            findings.Add(new Finding(
                FindingSeverity.Answer,
                "vendorFactorDiffers",
                question.Entries.Select(entry => entry.OldId).ToList(),
                question.Name,
                null,
                $"Offen: der Faktor für den zusammengeführten Lieferanten \"{question.Name}\" wird nach Behebung der Blockierungen erfragt. "
                + "Bis dahin werden seine Einkaufspreise nicht aus dem Verkaufspreis abgeleitet."));
        }

        return WithFactors(result, chosen);
    }

    /// <summary>
    /// Decides the open questions, in order: a pre-given answer matching one of the factors is used, else the operator is asked. Only
    /// called after the blocking decision, so a blocked run never asks. Records each decision as a <c>vendorFactorDiffers</c> answer
    /// and the <c>vendorMerged</c> warning of the merge.
    /// </summary>
    /// <param name="result">The result of <see cref="Merge"/>.</param>
    /// <param name="answers">The pre-given answers (already checked by <see cref="CheckAnswers"/>).</param>
    /// <param name="asker">Asks the operator; null means there is no terminal.</param>
    /// <param name="findings">Receives the answers and warnings.</param>
    /// <returns>The result with the chosen factors; <see cref="VendorMergeResult.Cancelled"/> when a question was not answered.</returns>
    public static VendorMergeResult Resolve(
        VendorMergeResult result,
        IReadOnlyList<VendorFactorAnswer> answers,
        IVendorFactorAsker? asker,
        Findings findings)
    {
        var chosen = new Dictionary<int, decimal>();
        foreach (var question in result.Questions)
        {
            var answer = FindAnswer(answers, question.Name);
            decimal factor;
            string how;
            if (answer is not null && question.Factors.Contains(answer.Factor))
            {
                factor = answer.Factor;
                how = "vorgegeben (--vendor-factor)";
            }
            else
            {
                if (asker is null)
                {
                    return new VendorMergeResult(result.Groups, result.SurvivorByVendorOldId, result.Questions, Cancelled: true);
                }

                var text = VendorFactorQuestion.Text(question.Entries, question.Factors);
                var picked = asker.Ask(text, question.Factors);
                if (picked is null)
                {
                    return new VendorMergeResult(result.Groups, result.SurvivorByVendorOldId, result.Questions, Cancelled: true);
                }

                factor = picked.Value;
                how = "gewählt";
            }

            chosen[question.SurvivorOldId] = factor;
            Record(findings, question, factor, how);
        }

        return WithFactors(result, chosen);
    }

    private static void Record(Findings findings, VendorQuestion question, decimal factor, string how)
    {
        findings.Add(new Finding(
            FindingSeverity.Answer,
            "vendorFactorDiffers",
            question.Entries.Select(entry => entry.OldId).ToList(),
            question.Name,
            VendorFactorQuestion.FormatFactor(factor),
            $"Faktor {VendorFactorQuestion.FormatFactor(factor)} {how} für den zusammengeführten Lieferanten \"{question.Name}\"."));
        WarnMerged(findings, question.Entries, question.Name, factor);
    }

    private static VendorMergeResult WithFactors(VendorMergeResult result, IReadOnlyDictionary<int, decimal> chosen)
    {
        var groups = result.Groups
            .Select(group => chosen.TryGetValue(group.SurvivorOldId, out var factor) ? group with { Factor = factor } : group)
            .ToList();
        return new VendorMergeResult(groups, result.SurvivorByVendorOldId, result.Questions, Cancelled: false);
    }

    private static VendorQuestionEntry Entry(LegacyVendor member, IReadOnlyDictionary<int, int> articleCounts) =>
        new(member.OldId, CleanName(member.Name), member.Factor, articleCounts.GetValueOrDefault(member.OldId));

    private static VendorFactorAnswer? FindAnswer(IReadOnlyList<VendorFactorAnswer> answers, string name) =>
        answers.FirstOrDefault(given => string.Equals(given.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));

    private static void WarnMerged(Findings findings, IReadOnlyList<VendorQuestionEntry> entries, string name, decimal? factor)
    {
        var listed = string.Join(", ", entries.Select(entry => $"alt {entry.OldId} \"{entry.Name}\""));
        findings.Add(new Finding(
            FindingSeverity.Warning,
            "vendorMerged",
            entries.Select(entry => entry.OldId).ToList(),
            name,
            VendorFactorQuestion.FormatFactor(factor),
            $"Lieferanten zusammengeführt: {listed} → \"{name}\", Faktor {VendorFactorQuestion.FormatFactor(factor)}."));
    }

    /// <summary>Groups the vendors by cleaned name, ignoring case; vendors without a name stay alone. Members are ascending by old id.</summary>
    private static List<List<LegacyVendor>> GroupByName(IReadOnlyList<LegacyVendor> vendors)
    {
        var order = new List<List<LegacyVendor>>();
        var byName = new Dictionary<string, List<LegacyVendor>>(StringComparer.OrdinalIgnoreCase);

        foreach (var vendor in vendors.OrderBy(vendor => vendor.OldId))
        {
            var name = CleanName(vendor.Name);
            if (name.Length == 0)
            {
                order.Add([vendor]);
                continue;
            }

            if (!byName.TryGetValue(name, out var group))
            {
                group = [];
                byName[name] = group;
                order.Add(group);
            }

            group.Add(vendor);
        }

        return order;
    }

    private static string CleanName(string? name) => TextCleaner.Clean(name).Text ?? string.Empty;
}
