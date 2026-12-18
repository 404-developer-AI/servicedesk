using Servicedesk.Infrastructure.Auth.Microsoft;

namespace Servicedesk.Infrastructure.Auth.Admin;

/// Admin-side CRUD + M365 provisioning on the <c>users</c> table. All
/// mutating calls take the current admin's id so the service can enforce
/// the self-lockout guards (you cannot demote / deactivate / delete your
/// own row) and the last-admin guard (there must always be at least one
/// active Admin). Read calls are caller-agnostic — list access is already
/// gated at the endpoint level by <c>RequireAdmin</c>.
public interface IUserAdminService
{
    Task<IReadOnlyList<UserAdminRow>> ListAllAsync(CancellationToken ct = default);

    Task<UserAdminRow?> GetByIdAsync(Guid userId, CancellationToken ct = default);

    /// Adds a local-password user. Role must be Agent or Admin (Customer
    /// accounts live in the customer-portal flow, not here). Password is
    /// validated against <c>Security.Password.MinimumLength</c> and hashed
    /// with the project's Argon2id hasher before insert. Email is
    /// lower-cased + trimmed before the collision check.
    Task<AddLocalUserResult> AddLocalUserAsync(
        string email,
        string password,
        string role,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// Adds a Microsoft user. Server re-reads the OID from Graph to
    /// verify it exists + get the authoritative email (never trusting the
    /// client-supplied email). Rejects if the email or OID is already in
    /// use, or if the OID points at a disabled account.
    Task<AddMicrosoftUserResult> AddMicrosoftUserAsync(
        string oid,
        string role,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// Converts a Local user's row to Microsoft in one transaction:
    /// sets auth_mode/external_provider/external_subject, clears
    /// password_hash, deletes the TOTP secret + recovery-code rows.
    /// Guards: acting admin cannot upgrade their own row (they'd lose
    /// access until the next sign-in); target must currently be Local;
    /// target OID must not already be linked on another row.
    Task<UpgradeToMicrosoftResult> UpgradeToMicrosoftAsync(
        Guid userId,
        string oid,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// Changes a user's role (Agent ↔ Admin). Customer is not a valid
    /// target here — customer accounts live in the customer portal flow
    /// (v0.1.x) and are managed separately. Guards: acting admin cannot
    /// change their own role; cannot demote the last active Admin.
    Task<UpdateRoleResult> UpdateRoleAsync(
        Guid userId,
        string role,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// Activates or deactivates. Deactivating revokes all open sessions
    /// so the target is logged out across every browser / tab. Guards:
    /// acting admin cannot deactivate their own row; cannot deactivate
    /// the last active Admin.
    Task<SetActiveResult> SetActiveAsync(
        Guid userId,
        bool active,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// Permanently deletes a row. FK cascades wipe sessions + TOTP.
    /// Guards: acting admin cannot delete their own row; cannot delete
    /// the last active Admin. Cannot delete users that have authored
    /// ticket content (see <see cref="DeleteResult.BlockedReferences"/>
    /// — those users must be deactivated instead).
    Task<DeleteResult> DeleteAsync(
        Guid userId,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// v0.0.35 — flips the two timesheet-feature flags on the users row.
    /// Customer accounts are rejected; the timesheet feature is agent /
    /// admin only. Self-edit is allowed (an admin can opt themselves in
    /// or out — the flags don't gate authentication, only feature
    /// visibility, so there's no lockout risk).
    Task<UpdateTimesheetFlagsResult> UpdateTimesheetFlagsAsync(
        Guid userId,
        bool enabled,
        bool manager,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// v0.0.40 — flips the two ISO 27001 workflow flags. Same shape as
    /// UpdateTimesheetFlagsAsync: Customer accounts are rejected,
    /// self-edit is allowed (the flags drive button-visibility only,
    /// not authentication).
    Task<UpdateIsoFlagsResult> UpdateIsoFlagsAsync(
        Guid userId,
        bool mgm,
        bool dpo,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// v0.0.40 polish — flips the Knowledge Base opt-in flag. Customer
    /// accounts are rejected; the KB is agent/admin territory. Self-edit
    /// is allowed (the flag gates feature visibility, not authentication).
    Task<UpdateKbFlagResult> UpdateKbFlagAsync(
        Guid userId,
        bool enabled,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// v0.1.3 (audit v0.1.1 #8) — admin-initiated password reset for a Local
    /// staff account. Validates against Security.Password.MinimumLength,
    /// hashes with Argon2id, clears the lockout counter and revokes every
    /// open session of the target so a stolen session dies with the old
    /// password. Microsoft-mode rows and Customer rows are rejected
    /// (customers reset through the portal flow).
    Task<ResetStaffPasswordResult> ResetPasswordAsync(
        Guid userId,
        string newPassword,
        Guid actingAdminId,
        CancellationToken ct = default);

    /// Consolidated partial-update across every per-user feature flag.
    /// Each field in <paramref name="update"/> is nullable: null = leave
    /// alone, non-null = write. One transaction with FOR UPDATE row lock,
    /// one audit event. Customer accounts are rejected because none of
    /// the seven flags apply to them. All-null payload returns NoChange
    /// without touching the database.
    Task<UpdateFeatureFlagsResult> UpdateFeatureFlagsAsync(
        Guid userId,
        FeatureFlagsUpdate update,
        Guid actingAdminId,
        CancellationToken ct = default);
}

/// Projection for the /settings/users table. Fields are whitelisted so a
/// future column on <c>users</c> doesn't leak into the admin UI without
/// an explicit add here.
public sealed record UserAdminRow(
    Guid Id,
    string Email,
    string Role,
    string AuthMode,
    string? ExternalSubject,
    bool IsActive,
    bool TwoFactorEnabled,
    DateTime CreatedUtc,
    DateTime? LastLoginUtc,
    bool TimesheetEnabled,
    bool TimesheetManager,
    bool IsIsoMgm = false,
    bool IsIsoDpo = false,
    bool KbEnabled = false,
    bool SearchEnabled = true,
    bool ActivityFeedEnabled = false,
    bool AssetsEnabled = false,
    bool AdsolutTimesheetEnabled = false,
    bool TimesheetBackofficeEnabled = false,
    bool BackofficeFormsEnabled = false,
    bool AdsolutOrdersEnabled = false,
    bool StatisticsRead = false,
    bool StatisticsWrite = false,
    bool ContractsEnabled = false,
    bool FeedbackEnabled = false,
    bool FeedbackOwnOnly = false,
    bool InsightsEnabled = false,
    bool OrderManagementEnabled = false,
    bool CalendarPlanningEnabled = false,
    bool CampaignsEnabled = false,
    string? CalendarId = null,
    string? CalendarName = null,
    bool CustomerHoursEnabled = false,
    bool CalendarSchedulesEnabled = false,
    bool MarketingEnabled = false)
{
    /// Per-user Dashboard tile preferences sourced from
    /// `user_dashboard_tiles`. Empty list = no tiles enabled
    /// (default on first upgrade). Tile ids are validated against
    /// <see cref="Servicedesk.Infrastructure.Dashboard.DashboardTileIds.All"/>
    /// before being written, so anything that ends up in this list
    /// is guaranteed to be a known tile.
    public IReadOnlyList<string> DashboardTiles { get; init; } =
        Array.Empty<string>();
}

// ---- Result types ------------------------------------------------------

public abstract record AddMicrosoftUserResult
{
    public sealed record Created(UserAdminRow Row) : AddMicrosoftUserResult;
    public sealed record InvalidRole : AddMicrosoftUserResult;
    public sealed record OidNotFound : AddMicrosoftUserResult;
    public sealed record OidAlreadyLinked : AddMicrosoftUserResult;
    public sealed record EmailAlreadyUsed : AddMicrosoftUserResult;
    public sealed record AzureAccountDisabled : AddMicrosoftUserResult;
    public sealed record MissingGraphConfig : AddMicrosoftUserResult;
}

public abstract record AddLocalUserResult
{
    public sealed record Created(UserAdminRow Row) : AddLocalUserResult;
    public sealed record InvalidEmail : AddLocalUserResult;
    public sealed record InvalidRole : AddLocalUserResult;
    public sealed record WeakPassword(int MinimumLength) : AddLocalUserResult;
    public sealed record EmailAlreadyUsed : AddLocalUserResult;
}

public abstract record UpgradeToMicrosoftResult
{
    public sealed record Upgraded(UserAdminRow Row) : UpgradeToMicrosoftResult;
    public sealed record UserNotFound : UpgradeToMicrosoftResult;
    public sealed record NotLocalUser : UpgradeToMicrosoftResult;
    public sealed record OidNotFound : UpgradeToMicrosoftResult;
    public sealed record OidAlreadyLinked : UpgradeToMicrosoftResult;
    public sealed record AzureAccountDisabled : UpgradeToMicrosoftResult;
    public sealed record SelfUpgradeForbidden : UpgradeToMicrosoftResult;
    public sealed record MissingGraphConfig : UpgradeToMicrosoftResult;
}

public abstract record UpdateRoleResult
{
    public sealed record Updated(UserAdminRow Row) : UpdateRoleResult;
    public sealed record UserNotFound : UpdateRoleResult;
    public sealed record InvalidRole : UpdateRoleResult;
    public sealed record SelfChangeForbidden : UpdateRoleResult;
    public sealed record LastAdminForbidden : UpdateRoleResult;
}

public abstract record SetActiveResult
{
    public sealed record Updated(UserAdminRow Row) : SetActiveResult;
    public sealed record UserNotFound : SetActiveResult;
    public sealed record SelfChangeForbidden : SetActiveResult;
    public sealed record LastAdminForbidden : SetActiveResult;
}

public abstract record DeleteResult
{
    public sealed record Deleted : DeleteResult;
    public sealed record UserNotFound : DeleteResult;
    public sealed record SelfDeleteForbidden : DeleteResult;
    public sealed record LastAdminForbidden : DeleteResult;
    public sealed record BlockedReferences(IReadOnlyList<string> Reasons) : DeleteResult;
}

public abstract record ResetStaffPasswordResult
{
    public sealed record Done(UserAdminRow Row) : ResetStaffPasswordResult;
    public sealed record UserNotFound : ResetStaffPasswordResult;
    public sealed record NotLocalUser : ResetStaffPasswordResult;
    public sealed record CustomerNotAllowed : ResetStaffPasswordResult;
    public sealed record WeakPassword(int MinimumLength) : ResetStaffPasswordResult;
}

public abstract record UpdateTimesheetFlagsResult
{
    public sealed record Updated(UserAdminRow Row) : UpdateTimesheetFlagsResult;
    public sealed record UserNotFound : UpdateTimesheetFlagsResult;
    public sealed record CustomerNotAllowed : UpdateTimesheetFlagsResult;
}

public abstract record UpdateIsoFlagsResult
{
    public sealed record Updated(UserAdminRow Row) : UpdateIsoFlagsResult;
    public sealed record UserNotFound : UpdateIsoFlagsResult;
    public sealed record CustomerNotAllowed : UpdateIsoFlagsResult;
}

public abstract record UpdateKbFlagResult
{
    public sealed record Updated(UserAdminRow Row) : UpdateKbFlagResult;
    public sealed record UserNotFound : UpdateKbFlagResult;
    public sealed record CustomerNotAllowed : UpdateKbFlagResult;
}

/// Partial update payload for <see cref="IUserAdminService.UpdateFeatureFlagsAsync"/>.
/// Every field is nullable so the caller can patch one flag without
/// touching the others. All-null = no-op (returns NoChange).
public sealed record FeatureFlagsUpdate(
    bool? TimesheetEnabled,
    bool? TimesheetManager,
    bool? IsIsoMgm,
    bool? IsIsoDpo,
    bool? KbEnabled,
    bool? SearchEnabled,
    bool? ActivityFeedEnabled,
    bool? AssetsEnabled,
    bool? AdsolutTimesheetEnabled = null,
    bool? TimesheetBackofficeEnabled = null,
    bool? BackofficeFormsEnabled = null,
    bool? AdsolutOrdersEnabled = null,
    bool? StatisticsRead = null,
    bool? StatisticsWrite = null,
    bool? ContractsEnabled = null,
    bool? FeedbackEnabled = null,
    bool? FeedbackOwnOnly = null,
    bool? InsightsEnabled = null,
    bool? OrderManagementEnabled = null,
    bool? CalendarPlanningEnabled = null,
    string? CalendarId = null,
    string? CalendarName = null,
    bool? CampaignsEnabled = null,
    bool? CustomerHoursEnabled = null,
    bool? CalendarSchedulesEnabled = null,
    bool? MarketingEnabled = null);

public abstract record UpdateFeatureFlagsResult
{
    public sealed record Updated(UserAdminRow Row) : UpdateFeatureFlagsResult;
    public sealed record UserNotFound : UpdateFeatureFlagsResult;
    public sealed record CustomerNotAllowed : UpdateFeatureFlagsResult;
    public sealed record NoChange : UpdateFeatureFlagsResult;
}
