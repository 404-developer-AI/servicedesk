using Dapper;

namespace Servicedesk.Infrastructure.Auth;

/// Single-flag reads of <see cref="UserService"/> for the newer per-user
/// feature flags (each is an access boundary read uncached per request by
/// <c>FeatureFlagFilter</c>). The "AND is_active" flags also fail closed for
/// a deactivated user.
public sealed partial class UserService
{
    public Task<bool> GetCalendarPlanningEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT calendar_planning_enabled FROM users WHERE id = @id AND is_active = TRUE", userId, ct);

    public Task<bool> GetCalendarSchedulesEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT calendar_schedules_enabled FROM users WHERE id = @id AND is_active = TRUE", userId, ct);

    public Task<bool> GetBackofficeFormsEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT backoffice_forms_enabled FROM users WHERE id = @id", userId, ct);

    public Task<bool> GetOrderManagementEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT order_management_enabled FROM users WHERE id = @id", userId, ct);

    public Task<bool> GetCampaignsEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT campaigns_enabled FROM users WHERE id = @id AND is_active = TRUE", userId, ct);

    public Task<bool> GetMarketingEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT marketing_enabled FROM users WHERE id = @id AND is_active = TRUE", userId, ct);

    public Task<bool> GetCustomerHoursEnabledAsync(Guid userId, CancellationToken ct = default)
        => ReadFlagAsync("SELECT customer_hours_enabled FROM users WHERE id = @id AND is_active = TRUE", userId, ct);

    /// One boolean column of one user; a missing row reads as off. The SQL is
    /// always a compile-time constant from this file (no caller input).
    private async Task<bool> ReadFlagAsync(string sql, Guid userId, CancellationToken ct)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var value = await connection.QuerySingleOrDefaultAsync<bool?>(
            new CommandDefinition(sql, new { id = userId }, cancellationToken: ct));
        return value ?? false;
    }
}
