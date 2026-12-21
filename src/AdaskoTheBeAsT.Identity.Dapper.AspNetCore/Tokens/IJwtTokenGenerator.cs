using System.Threading;
using System.Threading.Tasks;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public interface IJwtTokenGenerator
{
    Task<IssuedAccessToken> GenerateAccessTokenAsync(
        JwtTokenDescriptorContext context,
        CancellationToken cancellationToken = default);
}
