namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public enum TokenSecretHashAlgorithm
{
    HmacSha256 = 0,
    HmacSha384 = 1,
    HmacSha512 = 2,
    HmacSha3_256 = 3,
    HmacSha3_384 = 4,
    HmacSha3_512 = 5,
}
