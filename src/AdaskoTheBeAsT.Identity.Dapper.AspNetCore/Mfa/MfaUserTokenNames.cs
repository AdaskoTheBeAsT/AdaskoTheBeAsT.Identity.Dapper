namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;

internal static class MfaUserTokenNames
{
    internal const string IdentityStoreLoginProvider = "[AspNetUserStore]";
    internal const string AuthenticatorKeyTokenName = "AuthenticatorKey";
    internal const string RecoveryCodesTokenName = "RecoveryCodes";
    internal const string MfaLoginProvider = "[IdentityJwtMfa]";
    internal const string PendingAuthenticatorKeyTokenName = "PendingAuthenticatorKey";
    internal const string EnabledMethodsTokenName = "EnabledMethods";
    internal const string ProtectedPrefix = "dpv1:";
    internal const string DataProtectionPurpose = "AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa.AuthenticatorKey.v1";
}
