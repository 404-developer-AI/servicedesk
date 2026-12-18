namespace Servicedesk.Infrastructure.Auth;

public partial interface IUserService
{
    /// Per-user opt-in for Marketing (mail to a separate address list). The
    /// access boundary for the whole feature, admins included; fail-closed
    /// default for fakes.
    Task<bool> GetMarketingEnabledAsync(Guid userId, CancellationToken ct = default)
        => Task.FromResult(false);
}
