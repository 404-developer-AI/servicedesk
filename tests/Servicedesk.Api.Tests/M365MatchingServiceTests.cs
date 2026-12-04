using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Integrations.M365;
using Servicedesk.Infrastructure.Integrations.Sophos;
using Servicedesk.Infrastructure.Integrations.Veeam;
using Servicedesk.Infrastructure.Settings;
using Xunit;

namespace Servicedesk.Api.Tests;

/// The backup overlay of the Microsoft 365 matching view (and so of the
/// customer report): with Veeam on, a company without any VSPC backup shows
/// Unprotected — never "n/a"; with Veeam off the axis stays unavailable.
public sealed class M365MatchingServiceTests
{
    private static readonly Guid CompanyId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static M365MatchingService Build(bool veeamEnabled, Dictionary<string, VeeamBackupRow> backups)
    {
        var mailboxes = new List<M365MailboxRow>
        {
            new() { ObjectId = "a", DisplayName = "Jane Example", Mail = "jane@example.test" },
            new() { ObjectId = "b", DisplayName = "Info Desk", Mail = "info@example.test" },
        };
        var store = Fake<IM365TenantStore>.Create((m, _) => m.Name switch
        {
            nameof(IM365TenantStore.GetMailboxesAsync) => Task.FromResult<IReadOnlyList<M365MailboxRow>>(mailboxes),
            nameof(IM365TenantStore.GetLinkAsync) => Task.FromResult<M365TenantLinkRow?>(null),
            nameof(IM365TenantStore.GetCompanyLabelAsync) => Task.FromResult<M365CompanyLabel?>(null),
            nameof(IM365TenantStore.GetSyncStateAsync) => Task.FromResult<M365CompanySyncRow?>(null),
            _ => throw new NotSupportedException(m.Name),
        });
        var veeam = Fake<IVeeamStore>.Create((m, _) => m.Name == nameof(IVeeamStore.GetCompanyBackupsAsync)
            ? Task.FromResult(backups)
            : throw new NotSupportedException(m.Name));
        var sophos = Fake<ISophosStore>.Create((m, _) => throw new NotSupportedException(m.Name));
        var settings = new InMemorySettingsService()
            .With(SettingKeys.Veeam.Enabled, veeamEnabled)
            .With(SettingKeys.Sophos.Enabled, false);
        return new M365MatchingService(store, sophos, veeam, settings);
    }

    [Fact]
    public async Task Company_without_any_backup_is_unprotected_when_veeam_is_on()
    {
        var view = await Build(veeamEnabled: true, new())
            .GetCompanyViewAsync(CompanyId, default);

        Assert.True(view.VeeamAvailable);
        Assert.All(view.Mailboxes, m =>
        {
            Assert.False(m.ExchangeProtected);
            Assert.False(m.OneDriveProtected);
        });
    }

    [Fact]
    public async Task Matched_mailbox_keeps_its_backup_status()
    {
        var backup = new VeeamBackupRow { MatchKey = VeeamMatch.Key("Jane Example")!, ExchangeProtected = true, OneDriveProtected = true };
        var view = await Build(veeamEnabled: true, new() { [backup.MatchKey] = backup })
            .GetCompanyViewAsync(CompanyId, default);

        var jane = view.Mailboxes.Single(m => m.ObjectId == "a");
        var info = view.Mailboxes.Single(m => m.ObjectId == "b");
        Assert.True(jane.ExchangeProtected);
        Assert.False(info.ExchangeProtected);
    }

    [Fact]
    public async Task Veeam_off_keeps_the_backup_axis_unavailable()
    {
        var view = await Build(veeamEnabled: false, new())
            .GetCompanyViewAsync(CompanyId, default);

        Assert.False(view.VeeamAvailable);
        Assert.All(view.Mailboxes, m => Assert.Null(m.ExchangeProtected));
    }
}
