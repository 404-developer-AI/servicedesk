using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Mail.Attachments;
using Servicedesk.Infrastructure.Search;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Storage;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Mail templates on real SQL: saving without overwriting a colleague, images
/// that are only marketing images, the checks, the ready mail and search.
[Collection(PostgresCollection.Name)]
public sealed class MarketingTemplateDbTests
{
    private readonly PostgresDatabase _db;

    public MarketingTemplateDbTests(PostgresDatabase db) => _db = db;

    private MarketingTemplateRepository Templates => new(_db.DataSource);
    private MarketingAudienceRepository Audience => new(_db.DataSource);

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..18];
    private Task<Guid> UserAsync() => new DbSeed(_db.DataSource).UserAsync();

    private static MarketingContent Content(Guid? category = null, params MarketingBlock[] blocks)
        => new("Subject", "Preview", category, MarketingDesigns.Clean(new MarketingDesign("#007a87", "#f4f5f7",
            blocks.Length > 0 ? blocks : [new MarketingBlock("t", "text", Html: "<p>Hello</p>")])).Design!);

    private MarketingComposer Composer(InMemorySettingsService? settings = null) => new(
        settings ?? new InMemorySettingsService().With(SettingKeys.Marketing.FooterText, "Example BV"),
        Templates, Audience, new MarketingOptOutRepository(_db.DataSource, new EphemeralDataProtectionProvider()), null!, null!, new Blobs());

    private async Task<Guid> CategoryAsync(string kind) => (await Audience.CreateCategoryAsync(Unique("cat"), "", kind, default)).Id;

    [PostgresFact]
    public async Task A_stale_version_never_overwrites_a_colleague()
    {
        var user = await UserAsync();
        var name = Unique("tpl");
        var (_, id) = await Templates.CreateAsync(name, Content(), user, default);
        Assert.Equal(MarketingWriteResult.NameTaken, (await Templates.CreateAsync(name.ToUpperInvariant(), Content(), user, default)).Result);

        Assert.Equal((MarketingWriteResult.Ok, 2), await Templates.UpdateAsync(id, 1, name, Content() with { Subject = "First" }, user, default));
        Assert.Equal(MarketingWriteResult.Conflict, (await Templates.UpdateAsync(id, 1, name, Content() with { Subject = "Second" }, user, default)).Result);

        var stored = (await Templates.GetAsync(id, default))!;
        Assert.Equal(("First", 2), (stored.Content.Subject, stored.Version));
        Assert.Equal("<p>Hello</p>", stored.Content.Design.Blocks[0].Html);

        Assert.Equal(MarketingWriteResult.NotFound, (await Templates.UpdateAsync(id, 2, name, Content(Guid.NewGuid()), user, default)).Result);
        Assert.True(await Templates.DeleteAsync(id, default));
        Assert.Equal(MarketingWriteResult.NotFound, (await Templates.UpdateAsync(id, 2, name, Content(), user, default)).Result);
    }

    [PostgresFact]
    public async Task Only_marketing_images_can_be_used_in_a_mail()
    {
        var mine = await Templates.AddImageAsync(new string('a', 64), 2048, "image/png", "a.png", default);
        var other = await new AttachmentRepository(_db.DataSource).CreateForComposeTemplateImageAsync(
            new NewComposeTemplateImage(new string('b', 64), 2048, "image/png", "b.png"), default);
        Assert.Equal([mine], (await Templates.GetImagesAsync([mine, other, Guid.NewGuid()], default)).Select(i => i.Id));

        var preview = await Composer().PreviewAsync(Content(null, new MarketingBlock("i", "image", ImageId: other, Alt: "x")), MarketingRecipient.Sample, default);
        Assert.DoesNotContain(other.ToString(), preview.Html);
        Assert.Contains(preview.Checks, c => c is { Severity: "error", BlockId: "i" });
    }

    [PostgresFact]
    public async Task The_library_shows_a_picture_once_and_never_other_attachments()
    {
        var hash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        await Templates.AddImageAsync(hash, 2048, "image/png", "first.png", default);
        await Templates.AddImageAsync(hash, 2048, "image/png", "again.png", default);
        var otherHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        await new AttachmentRepository(_db.DataSource).CreateForComposeTemplateImageAsync(
            new NewComposeTemplateImage(otherHash, 2048, "image/png", "b.png"), default);

        var all = await Templates.ListImagesAsync(1000, default);
        Assert.Single(all, i => i.ContentHash == hash);
        Assert.DoesNotContain(all, i => i.ContentHash == otherHash);
        Assert.Single(await Templates.ListImagesAsync(1, default));
    }

    [PostgresFact]
    public async Task Icons_show_in_the_preview_and_travel_inside_the_mail()
    {
        var content = Content(null, new MarketingBlock("s", "steps", Items: [new("calendar", "Plan", "We plan it"), new("calendar", "Again", "")]));
        var icon = MarketingIcons.Id("calendar", "#007a87");
        var preview = await Composer().PreviewAsync(content, MarketingRecipient.Sample, default);
        Assert.Contains($"/api/marketing/images/{icon}", preview.Html);

        var sender = new MarketingSender("news@example.com", "Example", "https://desk.example.com");
        var mail = Encoding.ASCII.GetString(await Composer().ComposeAsync(content, sender,
            MarketingRecipient.Sample with { Email = $"{Unique("m")}@example.com" }, "", null, default));
        Assert.Equal(1, mail.Split($"Content-ID: <{icon:N}@marketing>").Length - 1);
    }

    [PostgresFact]
    public async Task Checks_stop_an_unfinished_mail_and_only_advise_on_the_rest()
    {
        var image = await Templates.AddImageAsync(new string('c', 64), 300 * 1024, "image/png", "c.png", default);
        async Task<List<string>> Errors(MarketingContent c, InMemorySettingsService? s = null)
            => (await Composer(s).CheckAsync(c, default)).Where(x => x.Severity == "error").Select(x => x.Message).ToList();

        Assert.Empty(await Errors(Content()));
        Assert.Single(await Errors(Content() with { Subject = "" }));
        Assert.Single(await Errors(Content(null, new MarketingBlock("d", "divider"))));
        Assert.Equal(2, (await Errors(Content(null, new MarketingBlock("b", "button")))).Count);
        Assert.Single(await Errors(Content(null, new MarketingBlock("h", "heading", Text: "Hi {{nickname}}"))));
        var withImage = Content(null, new MarketingBlock("i", "image", ImageId: image));
        Assert.Empty(await Errors(withImage));
        Assert.Single(await Errors(withImage, new InMemorySettingsService().With(SettingKeys.Marketing.MaxImagesKb, 200)));
        Assert.Contains(await Composer().CheckAsync(withImage, default), c => c.Severity == "warning" && c.BlockId == "i");
    }

    [PostgresFact]
    public async Task Service_mail_is_composed_without_any_unsubscribe()
    {
        var sender = new MarketingSender("news@example.com", "Example", "https://desk.example.com");
        async Task<string> Compose(string kind) => Encoding.ASCII.GetString(await Composer().ComposeAsync(
            Content(await CategoryAsync(kind)), sender, MarketingRecipient.Sample with { Email = $"{Unique("m")}@example.com" }, "[Test] ", null, default));

        Assert.Contains("List-Unsubscribe: <https://desk.example.com/api/marketing-preferences/", await Compose("Marketing"));
        Assert.DoesNotContain("List-Unsubscribe", await Compose("Service"));
    }

    [PostgresFact]
    public async Task Search_finds_a_template_only_with_the_flag()
    {
        var name = Unique("tpl");
        var (_, id) = await Templates.CreateAsync(name, Content(), await UserAsync(), default);
        var source = new MarketingTemplateSearchSource(_db.DataSource);
        var query = new SearchRequest(name, null, 20, 0);
        IReadOnlySet<string> flag = new HashSet<string> { SearchFeature.Marketing };

        var hits = await source.SearchAsync(query, new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>(), flag), default);
        Assert.Equal(id.ToString(), hits.Hits[0].EntityId);
        foreach (var denied in new[]
        {
            new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>()),
            new SearchPrincipal(Guid.NewGuid(), "Admin", null),
            new SearchPrincipal(Guid.NewGuid(), "Customer", Array.Empty<Guid>(), flag),
        })
        {
            Assert.False(source.IsAvailableFor(denied));
            Assert.Empty((await source.SearchAsync(query, denied, default)).Hits);
        }
    }

    private sealed class Blobs : IBlobStore
    {
        public Task<BlobWriteResult> WriteAsync(Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string contentHash, CancellationToken cancellationToken = default) => Task.FromResult<Stream?>(new MemoryStream([1]));
        public Task<bool> ExistsAsync(string contentHash, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> DeleteAsync(string contentHash, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }
}
