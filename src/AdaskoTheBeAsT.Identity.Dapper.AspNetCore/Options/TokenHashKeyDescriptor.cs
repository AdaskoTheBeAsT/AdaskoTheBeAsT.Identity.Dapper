namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public sealed class TokenHashKeyDescriptor
{
    public string KeyId { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    public TokenSecretHashAlgorithm Algorithm { get; set; } = TokenSecretHashAlgorithm.HmacSha256;
}
