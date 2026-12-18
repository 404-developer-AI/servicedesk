using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Api.Marketing;

/// Version B, ready to send. TemplateVersion null = it uses the template of version A.
internal sealed record MarketingTestPlan(MarketingContent Content, int? TemplateVersion);

/// Validation of the A/B test of a mailing.
internal static class MarketingMailingTests
{
    private const int MinRecipients = 10;
    /// Below this many people per version the difference is mostly chance.
    private const int FewPerVersion = 100;

    public static (string? Error, MarketingTestInput? Test) Input(MarketingTestInput? test)
    {
        if (test is null) return (null, null);
        if (test.Kind is not (MarketingTestKinds.Subject or MarketingTestKinds.Template)) return ("Choose what to test.", null);
        if (MarketingApi.Text(test.Subject, "The subject of version B", 200, false, out var subject) is { } error) return (error, null);
        if (test.Percent is < MarketingTestInput.MinPercent or > 100) return ("Test with 10 to 100% of the recipients.", null);
        if (test.WaitHours is < 1 or > MarketingTestInput.MaxWaitHours) return ("Wait 1 to 168 hours for the winner.", null);
        if (test.WinnerBy is not (MarketingTestWinners.Clicks or MarketingTestWinners.Opens)) return ("Choose what decides the winner.", null);
        return (null, test with { Subject = subject, TemplateId = test.Kind == MarketingTestKinds.Template ? test.TemplateId : null });
    }

    /// Version B of a draft, or what is missing.
    public static async Task<(string? Error, MarketingTestPlan? Plan)> VersionBAsync(MarketingMailing mailing, MarketingTemplate a,
        IMarketingTemplateRepository templates, CancellationToken ct)
    {
        if (mailing.TestKind == MarketingTestKinds.Subject)
        {
            if (mailing.TestSubject.Length == 0) return ("Write the subject of version B.", null);
            return mailing.TestSubject == a.Content.Subject
                ? ("Version B has the same subject as version A.", null)
                : (null, new MarketingTestPlan(a.Content with { Subject = mailing.TestSubject }, null));
        }
        if (mailing.TestTemplateId is not { } id || await templates.GetAsync(id, ct) is not { } b) return ("Choose the template of version B.", null);
        if (id == mailing.TemplateId) return ("Version B uses the same template as version A. Choose another one.", null);
        // The category decides who may get the mail, so it can't differ.
        return b.Content.CategoryId != a.Content.CategoryId
            ? ("The templates of version A and B need the same mail category.", null)
            : (null, new MarketingTestPlan(b.Content, b.Version));
    }

    /// Everything to say about the test, on top of the checks of version A.
    public static async Task<(IReadOnlyList<MarketingCheck> Checks, MarketingTestPlan? Plan)> PlanAsync(MarketingMailing mailing, MarketingTemplate a,
        MarketingTracking tracking, int reachable, IReadOnlyList<MarketingCheck> checksOfA, IMarketingTemplateRepository templates,
        IMarketingComposer composer, CancellationToken ct)
    {
        if (mailing.TestKind is null) return ([], null);
        var (error, plan) = await VersionBAsync(mailing, a, templates, ct);
        if (plan is null) return ([MarketingCheck.Error(error!)], null);

        var known = checksOfA.Select(c => c.Message).ToHashSet();
        var checks = (await composer.CheckAsync(plan.Content, ct)).Where(c => !known.Contains(c.Message))
            .Select(c => new MarketingCheck(c.Severity, "Version B: " + c.Message)).ToList();
        if (mailing.TestPercent < 100)
        {
            var byClicks = mailing.TestBy == MarketingTestWinners.Clicks;
            if (byClicks && !tracking.Clicks) checks.Add(MarketingCheck.Error("The clicks decide the winner, so measure the clicks."));
            else if (!byClicks && !tracking.Opens) checks.Add(MarketingCheck.Error("The opens decide the winner, so measure the opens."));
            else if (byClicks && (MarketingMailLinks.Of(a.Content.Design).Count == 0 || MarketingMailLinks.Of(plan.Content.Design).Count == 0))
                checks.Add(MarketingCheck.Error("One of the versions has no link or button, so clicks can't decide the winner."));
        }
        var perVersion = MarketingMailingRepository.TestSize(reachable, mailing.TestPercent) / 2;
        if (reachable is > 0 and < MinRecipients) checks.Add(MarketingCheck.Error($"An A/B test needs at least {MinRecipients} recipients."));
        else if (reachable > 0 && perVersion < FewPerVersion)
            checks.Add(MarketingCheck.Warning($"Each version is tested with {perVersion} people. With so few, the difference can be chance."));
        return (checks, plan);
    }
}
