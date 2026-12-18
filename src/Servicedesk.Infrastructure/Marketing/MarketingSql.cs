using Dapper;

namespace Servicedesk.Infrastructure.Marketing;

/// The audience rules, written once. Everything that counts, lists or (later)
/// mails marketing addresses builds on these predicates; the arguments are
/// SQL expressions from this assembly, never user input.
internal static class MarketingSql
{
    /// Tag rules bound as @anyTags / @allTags / @noneTags.
    /// With @resendOf only who did not react to that mailing.
    public static readonly string MatchesRules = MatchesTagRules("@anyTags::uuid[]", "@allTags::uuid[]", "@noneTags::uuid[]") + """

        AND (@resendOf::uuid IS NULL OR EXISTS (
            SELECT 1 FROM marketing_messages p
            WHERE p.mailing_id = @resendOf AND p.email = s.email AND p.state = 'Sent'
              AND p.bounced_utc IS NULL AND p.clicked_utc IS NULL AND p.replied_utc IS NULL
              AND NOT EXISTS (SELECT 1 FROM marketing_ticket_requests r WHERE r.message_id = p.id)))
        """;

    /// True when subscriber `s` matches the tag rules.
    public static string MatchesTagRules(string any, string all, string none) => $"""
        (cardinality({any}) = 0
             OR EXISTS (SELECT 1 FROM marketing_subscriber_tags st
                        WHERE st.subscriber_id = s.id AND st.tag_id = ANY({any})))
        AND NOT EXISTS (SELECT 1 FROM unnest({all}) AS need(tag_id)
                        WHERE NOT EXISTS (SELECT 1 FROM marketing_subscriber_tags st
                                          WHERE st.subscriber_id = s.id AND st.tag_id = need.tag_id))
        AND NOT EXISTS (SELECT 1 FROM marketing_subscriber_tags st
                        WHERE st.subscriber_id = s.id AND st.tag_id = ANY({none}))
        """;

    /// True when subscriber `s` may get a mail of category `c`: not blocked,
    /// and for a Marketing category not unsubscribed from it or from all.
    public const string ReachableForCategory = """
        NOT EXISTS (SELECT 1 FROM marketing_suppressions b WHERE b.email = s.email)
        AND (c.kind = 'Service'
             OR NOT EXISTS (SELECT 1 FROM marketing_opt_outs o
                            WHERE o.email = s.email AND (o.category_id IS NULL OR o.category_id = c.id)))
        """;

    public static DynamicParameters RuleParameters(MarketingTagRules rules)
    {
        var p = new DynamicParameters();
        p.Add("anyTags", rules.Any);
        p.Add("allTags", rules.All);
        p.Add("noneTags", rules.None);
        p.Add("resendOf", rules.ResendOf);
        return p;
    }

    /// A LIKE pattern that matches <paramref name="text"/> literally.
    public static string Contains(string text) =>
        "%" + text.Trim().ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
