using Microsoft.Extensions.DependencyInjection;
using Servicedesk.Infrastructure.Integrations.Adsolut;
using Servicedesk.Infrastructure.Preferences;
using Servicedesk.Infrastructure.Secrets;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Auth;

/// The /api/auth/me resolvers that read beyond the user row: whether the
/// Adsolut integration is connected and the effective UI theme.
public static partial class AuthEndpoints
{
    /// True only when the Adsolut integration is fully connected (client
    /// configured + valid refresh token + no refresh error). Reuses the
    /// single source of truth in <see cref="AdsolutStateResolver"/> so this
    /// can never drift from the admin status tile. The two stores are
    /// resolved off RequestServices — when either is absent (test
    /// fixtures, or a build without the Adsolut surface registered) we
    /// floor to false rather than failing the whole /auth/me call.
    private static async Task<bool> ResolveAdsolutConnectedAsync(
        HttpContext httpContext,
        ISettingsService settings,
        CancellationToken ct)
    {
        try
        {
            var secrets = httpContext.RequestServices.GetService<IProtectedSecretStore>();
            var connections = httpContext.RequestServices.GetService<IAdsolutConnectionStore>();
            if (secrets is null || connections is null) return false;

            var state = await AdsolutStateResolver.ComputeAsync(settings, secrets, connections, ct);
            return string.Equals(state, AdsolutStateResolver.Connected, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> ResolveEffectiveThemeAsync(
        Guid userId,
        IServiceProvider services,
        ISettingsService settings,
        CancellationToken ct)
    {
        try
        {
            // Tests can run without a preference store — in that case the
            // per-user override lookup is skipped and we fall straight
            // through to the admin default → factory floor.
            if (services.GetService<IUserPreferenceStore>() is { } prefs
                && UiThemes.Normalize(await prefs.GetAsync(userId, UiThemes.PreferenceKey, ct)) is { } user)
                return user;

            return UiThemes.NormalizeOrFactory(await settings.GetAsync<string>(SettingKeys.Ui.DefaultTheme, ct));
        }
        catch
        {
            return UiThemes.Factory;
        }
    }
}
