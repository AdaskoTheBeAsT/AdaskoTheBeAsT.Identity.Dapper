using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

public interface IJwtJwksProvider
{
    JsonWebKeySet GetJwks(JwksKeyFilter filter = JwksKeyFilter.All);

    string GetJwksJson(JwksKeyFilter filter = JwksKeyFilter.All);
}
