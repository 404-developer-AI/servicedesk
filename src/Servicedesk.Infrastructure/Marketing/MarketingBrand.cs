using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Marketing;

/// The company look every new mail starts with (Settings → Mail → Marketing).
public sealed record MarketingBrand(Guid? LogoImageId, bool LogoOnDark, string LogoAlt,
    string AccentColor, string DarkColor, string TextColor, string BackgroundColor)
{
    public static async Task<MarketingBrand> ReadAsync(ISettingsService settings, CancellationToken ct)
    {
        async Task<string> Color(string key, string fallback)
            => MarketingDesigns.Color((await settings.GetOrAsync<string?>(key, null, ct))?.Trim()) ?? fallback;
        return new MarketingBrand(
            Guid.TryParse(await settings.GetOrAsync<string?>(SettingKeys.Marketing.BrandLogoImageId, null, ct), out var logo) ? logo : null,
            await settings.GetOrAsync<bool>(SettingKeys.Marketing.BrandLogoOnDark, false, ct),
            (await settings.GetOrAsync<string?>(SettingKeys.Marketing.SenderName, null, ct))?.Trim() is { Length: > 0 } name ? name : "Logo",
            await Color(SettingKeys.Marketing.BrandAccentColor, MarketingColors.DefaultAccent),
            await Color(SettingKeys.Marketing.BrandDarkColor, MarketingColors.DefaultDark),
            await Color(SettingKeys.Marketing.BrandTextColor, MarketingColors.DefaultText),
            await Color(SettingKeys.Marketing.BrandBackgroundColor, MarketingColors.DefaultBackground));
    }
}
