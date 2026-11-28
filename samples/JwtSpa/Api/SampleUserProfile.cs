namespace JwtSpa.Api;

internal sealed record SampleUserProfile(string DisplayName, SampleUserProfile.ProfilePreferences Preferences)
{
    internal static bool IsValid(SampleUserProfile profile)
        => !string.IsNullOrWhiteSpace(profile.DisplayName)
            && profile.DisplayName.Length <= 120
            && profile.Preferences is { Locale: { Length: > 0 and <= 32 }, Notifications: not null }
            && !string.IsNullOrWhiteSpace(profile.Preferences.Locale);

    internal sealed record ProfilePreferences(string Locale, NotificationPreferences Notifications);

    internal sealed record NotificationPreferences(bool ProductUpdates);
}
