using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Graph;
using Microsoft.Kiota.Abstractions.Authentication;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Marketing;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Marketing without a database: CSV reading, addresses, the MIME mail with
/// its unsubscribe headers, and the anonymous unsubscribe endpoints.
public sealed class MarketingTests : IClassFixture<SharedHostFixture>
{
    private readonly SharedHostFixture _hosts;

    public MarketingTests(SharedHostFixture hosts)
    {
        _hosts = hosts;
        hosts.Reset();
    }

    private static MarketingCsvFile Parse(string text, int maxRows = 100) => MarketingCsv.Parse(Encoding.UTF8.GetBytes(text), maxRows);

    // ---- CSV ----------------------------------------------------------------

    [Theory]
    [InlineData("Email,Name\na@example.com,Ann\n", ',')]
    [InlineData("Email;Name\r\na@example.com;Ann\r\n", ';')]
    [InlineData("Email\tName\na@example.com\tAnn", '\t')]
    [InlineData("\"Name, full\";Email\nAnn;a@example.com", ';')]
    public void Detects_the_delimiter_from_the_header(string text, char expected)
    {
        var file = Parse(text);
        Assert.Null(file.Error);
        Assert.Equal(expected, file.Delimiter);
        Assert.Equal(2, file.Headers.Count);
        Assert.Contains("a@example.com", Assert.Single(file.Rows).Cells);
    }

    [Fact]
    public void Reads_quotes_embedded_line_breaks_and_keeps_line_numbers()
    {
        var file = Parse("Email,Note\r\na@example.com,\"two\r\nlines, \"\"quoted\"\"\"\r\n\r\nb@example.com,x\r\n");
        Assert.Null(file.Error);
        Assert.Equal("two\r\nlines, \"quoted\"", file.Rows[0].Cells[1]);
        Assert.Equal(new[] { 2, 5 }, file.Rows.Select(r => r.Line));
    }

    [Fact]
    public void Falls_back_to_Latin1_and_strips_a_byte_order_mark()
    {
        var latin = MarketingCsv.Parse(Encoding.Latin1.GetBytes("Email;Naam\na@example.com;René"), 10);
        Assert.Equal("René", latin.Rows[0].Cells[1]);
        var bom = MarketingCsv.Parse([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("Email\na@example.com")], 10);
        Assert.Equal("Email", bom.Headers[0]);
    }

    [Fact]
    public void Refuses_files_it_cannot_read()
    {
        Assert.Contains("Excel", MarketingCsv.Parse([(byte)'P', (byte)'K', 3, 4, 0], 10).Error);
        Assert.Contains("empty", Parse("  \n").Error);
        Assert.Contains("only one row", Parse("Email").Error);
        Assert.Contains("never closed", Parse("Email\n\"a@example.com").Error);
        Assert.Contains("more than 1 rows", Parse("Email\na@example.com\nb@example.com", 1).Error);
    }

    [Fact]
    public void Guesses_the_columns_of_common_exports()
    {
        Assert.Equal(new MarketingImportMapping(0, 1, 2, null, 3),
            MarketingImportMapping.Guess(["Email Address", "First Name", "Last Name", "TAGS"]));
        Assert.Equal(new MarketingImportMapping(2, 0, 1, 3, null),
            MarketingImportMapping.Guess(["Voornaam", "Achternaam", "E-mailadres", "Bedrijf"]));
    }

    [Fact]
    public void Prepare_reports_invalid_and_duplicate_rows_and_keeps_the_first()
    {
        var file = Parse("Email,First,Tags\nAnn@Example.com,Ann,\"\"\"a\"\",\"\"b\"\"\"\nann@example.com,Other,\nnot-an-address,X,\n,Y,");
        var prepared = MarketingImportService.Prepare(file, new MarketingImportMapping(0, 1, null, null, 2));
        var entry = Assert.Single(prepared.Entries);
        Assert.Equal("ann@example.com", entry.Email);
        Assert.Equal("Ann", entry.FirstName);
        Assert.Equal(new[] { "a", "b" }, entry.Tags);
        Assert.Equal(1, prepared.Duplicates);
        Assert.Equal(2, prepared.Invalid);
        Assert.Equal(new[] { 3, 4, 5 }, prepared.Issues.Select(i => i.Line));
    }

    [Theory]
    [InlineData(" Ann@Example.COM ", "ann@example.com")]
    [InlineData("Ann <ann@example.com>", null)]
    [InlineData("ann@localhost", null)]
    [InlineData("a@example.com\r\nBcc: b@example.com", null)]
    [InlineData("a@example.com,b@example.com", null)]
    [InlineData("", null)]
    public void Normalizes_or_refuses_an_address(string input, string? expected)
        => Assert.Equal(expected, MarketingEmail.Normalize(input));

    // ---- MIME ---------------------------------------------------------------

    private static MarketingMail Mail(string subject = "News for René", string fromName = "Example BV") => new(
        "news@example.com", fromName, "ann@example.com", subject, "<p>Hallo é</p>", "Hallo é",
        "https://desk.example.com/api/marketing-preferences/abc/one-click");

    [Fact]
    public void Mime_carries_the_one_click_unsubscribe_headers()
    {
        var text = Encoding.ASCII.GetString(MarketingMime.Build(Mail()));
        var headers = text[..text.IndexOf("\r\n\r\n", StringComparison.Ordinal)].Split("\r\n");
        Assert.Contains("List-Unsubscribe: <https://desk.example.com/api/marketing-preferences/abc/one-click>", headers);
        Assert.Contains("List-Unsubscribe-Post: List-Unsubscribe=One-Click", headers);
        Assert.Contains("To: ann@example.com", headers);
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("<p>Hallo é</p>")), text);
    }

    [Fact]
    public void A_long_subject_is_folded_without_breaking_characters()
    {
        var subject = string.Concat(Enumerable.Repeat("één 🎉 ", 30)).Trim();
        var text = Encoding.ASCII.GetString(MarketingMime.Build(Mail(subject)));
        var start = text.IndexOf("Subject: ", StringComparison.Ordinal) + 9;
        var raw = text[start..text.IndexOf("\r\nList-Unsubscribe:", StringComparison.Ordinal)];
        var words = raw.Split("\r\n ");
        Assert.All(words, w => Assert.True(w.Length <= 75));
        var decoded = string.Concat(words.Select(w => Encoding.UTF8.GetString(Convert.FromBase64String(w["=?utf-8?B?".Length..^2]))));
        Assert.Equal(subject, decoded);
    }

    [Fact]
    public void A_line_break_can_never_add_a_header()
    {
        Assert.Throws<ArgumentException>(() => MarketingMime.Build(Mail(subject: "Hi\r\nBcc: x@example.com")));
        Assert.Throws<ArgumentException>(() => MarketingMime.Build(Mail(fromName: "X\nBcc: x@example.com")));
        Assert.Throws<ArgumentException>(() => MarketingMime.Build(Mail() with { OneClickUnsubscribeUrl = "http://desk.example.com/x" }));
    }

    [Fact]
    public async Task The_mime_draft_is_posted_to_Graph_as_base64_text()
    {
        var capture = new CapturingHandler();
        using var http = new HttpClient(capture);
        var graph = new GraphServiceClient(http, new AnonymousAuthenticationProvider());
        var mime = MarketingMime.Build(Mail());

        var draft = await GraphMailClient.CreateMimeDraftAsync(graph, "news@example.com", mime, default);

        Assert.Equal("draft-1", draft?.Id);
        Assert.Equal("<m1@example.com>", draft?.InternetMessageId);
        Assert.Equal(HttpMethod.Post, capture.Method);
        Assert.EndsWith("/messages", capture.Path);
        Assert.Equal("text/plain", capture.ContentType);
        Assert.Equal(mime, Convert.FromBase64String(capture.Body!));
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }
        public string? ContentType { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            ContentType = request.Content!.Headers.ContentType?.MediaType;
            Body = await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{\"id\":\"draft-1\",\"internetMessageId\":\"<m1@example.com>\"}", Encoding.UTF8, "application/json"),
            };
        }
    }

    // ---- public endpoints ---------------------------------------------------

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("POST", "/one-click")]
    public async Task A_malformed_token_is_a_404_without_session_or_csrf(string method, string suffix)
    {
        var client = _hosts.UnreachableDb.CreateClient();
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/marketing-preferences/not-a-real-token" + suffix);
        if (suffix.Length > 0)
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["List-Unsubscribe"] = "One-Click" });
        else if (method == "POST")
            request.Content = JsonContent.Create(new { unsubscribeAll = true });

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request)).StatusCode);
    }
}
