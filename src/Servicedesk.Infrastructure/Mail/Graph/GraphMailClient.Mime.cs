using System.Text;
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Models.ODataErrors;
using Microsoft.Kiota.Abstractions.Serialization;

namespace Servicedesk.Infrastructure.Mail.Graph;

/// Sends a ready-made MIME message. Only for mail that needs headers Graph
/// refuses on a JSON message (the unsubscribe headers of marketing mail);
/// everything on a ticket goes through <see cref="IGraphMailClient"/>.
public interface IGraphMimeSender
{
    Task<GraphSentMailResult> SendMimeAsync(string fromMailbox, byte[] mime, CancellationToken ct);

    /// The same in steps. A caller that must never send twice stores the
    /// draft's ids before it sends; after an unclear answer
    /// <see cref="FindDraftAsync"/> tells what became of the mail.
    Task<GraphMimeDraft> CreateDraftAsync(string fromMailbox, byte[] mime, CancellationToken ct);
    Task SendDraftAsync(string fromMailbox, string draftId, CancellationToken ct);
    Task<GraphDraftState> FindDraftAsync(string fromMailbox, string draftId, CancellationToken ct);
    /// Best effort.
    Task DeleteDraftAsync(string fromMailbox, string draftId);
}

public sealed record GraphMimeDraft(string Id, string InternetMessageId);

/// Sent = it left the drafts (immutable ids survive the move to Sent Items).
public enum GraphDraftState { Draft, Sent, Gone }

public sealed partial class GraphMailClient : IGraphMimeSender
{
    public async Task<GraphSentMailResult> SendMimeAsync(string fromMailbox, byte[] mime, CancellationToken ct)
    {
        var draft = await CreateDraftAsync(fromMailbox, mime, ct);
        try
        {
            await SendDraftAsync(fromMailbox, draft.Id, ct);
        }
        catch
        {
            await DeleteDraftAsync(fromMailbox, draft.Id);
            throw;
        }
        return new GraphSentMailResult(draft.InternetMessageId, DateTimeOffset.UtcNow);
    }

    public async Task<GraphMimeDraft> CreateDraftAsync(string fromMailbox, byte[] mime, CancellationToken ct)
    {
        var graph = await BuildClientAsync(ct);
        var draft = await CreateMimeDraftAsync(graph, fromMailbox, mime, ct);
        var draftId = draft?.Id ?? throw new InvalidOperationException($"Graph returned no id for the draft in mailbox {fromMailbox}.");
        if (!string.IsNullOrWhiteSpace(draft.InternetMessageId)) return new GraphMimeDraft(draftId, draft.InternetMessageId);
        await TryDeleteDraftAsync(graph, fromMailbox, draftId);
        throw new InvalidOperationException($"Graph did not assign an internetMessageId to draft {draftId}.");
    }

    public async Task SendDraftAsync(string fromMailbox, string draftId, CancellationToken ct)
        => await (await BuildClientAsync(ct)).Users[fromMailbox].Messages[draftId].Send.PostAsync(cancellationToken: ct);

    public async Task<GraphDraftState> FindDraftAsync(string fromMailbox, string draftId, CancellationToken ct)
    {
        try
        {
            var message = await (await BuildClientAsync(ct)).Users[fromMailbox].Messages[draftId]
                .GetAsync(cfg => cfg.QueryParameters.Select = ["id", "isDraft"], ct);
            return message?.IsDraft == false ? GraphDraftState.Sent : GraphDraftState.Draft;
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == 404)
        {
            return GraphDraftState.Gone;
        }
    }

    public async Task DeleteDraftAsync(string fromMailbox, string draftId)
        => await TryDeleteDraftAsync(await BuildClientAsync(CancellationToken.None), fromMailbox, draftId);

    /// Draft-then-send like every other mail, so the internet-message-id is
    /// known. A MIME draft is the same POST with the base64 of the message as
    /// a text/plain body, which the typed SDK call can't send.
    internal static Task<Message?> CreateMimeDraftAsync(GraphServiceClient graph, string mailbox, byte[] mime, CancellationToken ct)
    {
        var create = graph.Users[mailbox].Messages.ToPostRequestInformation(new Message());
        create.Headers.Remove("Content-Type");
        create.SetStreamContent(new MemoryStream(Encoding.ASCII.GetBytes(Convert.ToBase64String(mime))), "text/plain");
        return graph.RequestAdapter.SendAsync(create, Message.CreateFromDiscriminatorValue,
            new Dictionary<string, ParsableFactory<IParsable>> { ["XXX"] = ODataError.CreateFromDiscriminatorValue }, ct);
    }
}
