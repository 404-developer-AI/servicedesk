using Servicedesk.Infrastructure.Mail.Outbound;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Images pasted as HTML (the campaign message editor has no upload handler)
/// carry the absolute URL the browser serialises to the clipboard. The cid
/// rewrite used to swap only the path, so the wire body read
/// <c>https://desk.example.comcid:…</c>: fine on the timeline, broken for
/// every recipient and in Sent Items.
public sealed partial class OutboundMailServiceTests
{
    private const string Origin = "https://desk.example.com";

    [Fact]
    public async Task Absolute_url_of_a_staged_image_becomes_a_clean_cid()
    {
        var att = ReadyImage();
        var (svc, graph, _, _, tickets) = Build(attachments: new[] { att });
        var url = $"{Origin}/api/tickets/{TicketId}/attachments/{att.Id}?inline=true";

        var result = await svc.SendAsync(Request($"<img src=\"{url}\" alt=\"image.png\">"), default);

        Assert.Equal(OutboundMailStatus.Sent, result.Status);
        var sent = Assert.Single(graph.LastMessage!.Attachments!);
        Assert.True(sent.IsInline);
        Assert.Contains($"src=\"cid:{sent.ContentId}\"", graph.LastMessage.BodyHtml);
        Assert.DoesNotContain(Origin, graph.LastMessage.BodyHtml);
        Assert.DoesNotContain(Origin, tickets.LastEventInput!.BodyHtml!);
    }

    [Fact]
    public async Task Absolute_url_of_another_tickets_image_is_copied_and_inlined()
    {
        var foreign = ImageRow(OtherTicketId, "Ticket");
        var (svc, graph, _, repo, _) = Build(attachments: new[] { foreign }, queueAccessAllowed: true);
        var url = $"{Origin}/api/tickets/{OtherTicketId}/attachments/{foreign.Id}";

        await svc.SendAsync(Request($"<img src=\"{url}\">"), default);

        Assert.Single(repo.UploadedCreates);
        var sent = Assert.Single(graph.LastMessage!.Attachments!);
        Assert.Contains($"src=\"cid:{sent.ContentId}\"", graph.LastMessage.BodyHtml);
    }

    [Fact]
    public async Task Absolute_template_image_url_becomes_a_clean_cid()
    {
        var templateImage = ReadyTemplateImage();
        var (svc, graph, _, repo, _) = Build(attachments: new[] { templateImage });
        var url = $"{Origin}/api/compose-templates/images/{templateImage.Id}";

        await svc.SendAsync(Request($"<img src=\"{url}\">"), default);

        Assert.Single(repo.UploadedCreates);
        var sent = Assert.Single(graph.LastMessage!.Attachments!);
        Assert.Contains($"src=\"cid:{sent.ContentId}\"", graph.LastMessage.BodyHtml);
        Assert.DoesNotContain(Origin, graph.LastMessage.BodyHtml);
    }

    [Fact]
    public async Task Absolute_url_without_access_is_never_copied()
    {
        var foreign = ImageRow(OtherTicketId, "Ticket");
        var (svc, graph, _, repo, _) = Build(attachments: new[] { foreign }, queueAccessAllowed: false);

        await svc.SendAsync(Request($"<img src=\"{Origin}/api/tickets/{OtherTicketId}/attachments/{foreign.Id}\">"), default);

        Assert.Empty(repo.UploadedCreates);
        Assert.Null(graph.LastMessage!.Attachments);
    }

    [Theory]
    [InlineData("<a href=\"https://example.com/docs\">docs</a>")]
    [InlineData("<img src=\"https://cdn.example.com/logo.png\">")]
    public void Origin_strip_leaves_other_urls_alone(string html)
        => Assert.Equal(html, OutboundBodyUrls.StripImageUrlOrigins(html));
}
