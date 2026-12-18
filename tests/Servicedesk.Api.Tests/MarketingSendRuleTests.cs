using Microsoft.Graph.Models.ODataErrors;
using Servicedesk.Infrastructure.Marketing;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Pace, error handling and the reading of delivery reports.
public sealed class MarketingSendRuleTests
{
    [Fact]
    public void A_light_mail_follows_the_rate_and_a_heavy_mail_the_upload_limit()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), MarketingPacer.DelayAfter(20_000, 20));
        // Never faster than Microsoft's 30 per minute, whatever is stored.
        Assert.True(MarketingPacer.DelayAfter(20_000, 500) > TimeSpan.FromSeconds(2));

        const long mime = 2_100_000; // 1500 KB of images
        var perFiveMinutes = 300 / MarketingPacer.DelayAfter(mime, 28).TotalSeconds * mime * 4 / 3;
        Assert.InRange(perFiveMinutes, 1, 150_000_000);
    }

    private static ODataError Graph(int status, string code = "x", string? retryAfter = null)
    {
        var error = new ODataError { ResponseStatusCode = status, Error = new MainError { Code = code } };
        if (retryAfter is not null) error.ResponseHeaders = new Dictionary<string, IEnumerable<string>> { ["Retry-After"] = [retryAfter] };
        return error;
    }

    [Fact]
    public void Errors_are_told_apart()
    {
        var throttled = MarketingSendErrors.Classify(Graph(429, retryAfter: "120"));
        Assert.Equal((MarketingSendErrorKind.Throttled, TimeSpan.FromSeconds(120)), (throttled.Kind, throttled.RetryAfter!.Value));
        Assert.Null(MarketingSendErrors.Classify(Graph(429)).RetryAfter);
        Assert.Equal(MarketingSendErrorKind.Throttled, MarketingSendErrors.Classify(Graph(503, retryAfter: "5")).Kind);
        Assert.Equal(MarketingSendErrorKind.Temporary, MarketingSendErrors.Classify(Graph(503)).Kind);
        Assert.Equal(MarketingSendErrorKind.Temporary, MarketingSendErrors.Classify(new HttpRequestException()).Kind);
        Assert.Equal(MarketingSendErrorKind.SenderRefused, MarketingSendErrors.Classify(Graph(403)).Kind);
        Assert.Equal(MarketingSendErrorKind.SenderRefused, MarketingSendErrors.Classify(Graph(400, "ErrorExceededMessageLimit")).Kind);
        Assert.Equal(MarketingSendErrorKind.MailRefused, MarketingSendErrors.Classify(Graph(400, "ErrorInvalidRecipients")).Kind);
    }

    [Fact]
    public void Only_a_clear_refusal_proves_that_a_mail_did_not_go_out()
    {
        Assert.True(MarketingSendErrors.ProvesNotSent(Graph(429)));
        Assert.True(MarketingSendErrors.ProvesNotSent(Graph(400)));
        Assert.False(MarketingSendErrors.ProvesNotSent(Graph(404)));
        Assert.False(MarketingSendErrors.ProvesNotSent(Graph(504)));
        Assert.False(MarketingSendErrors.ProvesNotSent(new TaskCanceledException()));
    }

    private static string Report(string status, string action = "failed") => $"""
        From: postmaster@example.com
        Subject: Undeliverable: News

        --b
        Content-Type: message/delivery-status

        Reporting-MTA: dns;mail.example.com

        Final-Recipient: rfc822;Ann@Example.com
        Action: {action}
        Status: {status}

        --b
        Content-Type: message/rfc822

        Message-ID:
         <abc@mail.example.com>
        """.Replace("\r\n", "\n");

    [Theory]
    [InlineData("5.1.1", "Address")]
    [InlineData("5.1.10", "Address")]
    [InlineData("5.2.2", "Refused")]
    [InlineData("5.7.1", "Refused")]
    [InlineData("5.1.8", "Sender")]
    [InlineData("5.1.90", "Sender")]
    [InlineData("5.7.705", "Sender")]
    public void A_report_is_read_and_our_own_problems_are_never_the_address(string status, string kind)
    {
        var report = MarketingInboundRules.ReadReport(Report(status))!;
        Assert.Equal((kind, status, "ann@example.com", true), (report.Kind, report.Status, report.Recipient, report.Failed));
        Assert.Contains("abc@mail.example.com", report.MessageIds);
    }

    [Fact]
    public void A_delay_is_not_a_failure_and_plain_text_is_not_a_report()
    {
        Assert.False(MarketingInboundRules.ReadReport(Report("4.4.7", "delayed"))!.Failed);
        Assert.Null(MarketingInboundRules.ReadReport("Subject: hello\n\nI got error 5.1.1 for ann@example.com."));
    }

    [Theory]
    [InlineData("Automatisch antwoord: News", true)]
    [InlineData("Afwezig tot maandag", true)]
    [InlineData("RE: News", false)]
    [InlineData("RE: vraag over automatisch antwoord", false)]
    public void Automatic_subjects_are_recognised(string subject, bool expected)
        => Assert.Equal(expected, MarketingInboundRules.LooksAutomatic(subject, "automatic reply, automatisch antwoord, afwezig"));
}
