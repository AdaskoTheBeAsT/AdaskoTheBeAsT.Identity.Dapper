using System;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.Extensions.Options;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

internal sealed class AccessTokenGeneratorDispatcher : IJwtTokenGenerator
{
    private readonly IOptionsMonitor<IdentityJwtOptions> _optionsMonitor;
    private readonly JwtTokenGenerator _jwtGenerator;
    private readonly OpaqueAccessTokenGenerator _opaqueGenerator;

    public AccessTokenGeneratorDispatcher(
        IOptionsMonitor<IdentityJwtOptions> optionsMonitor,
        JwtTokenGenerator jwtGenerator,
        OpaqueAccessTokenGenerator opaqueGenerator)
    {
        ArgumentNullException.ThrowIfNull(optionsMonitor);
        ArgumentNullException.ThrowIfNull(jwtGenerator);
        ArgumentNullException.ThrowIfNull(opaqueGenerator);
        _optionsMonitor = optionsMonitor;
        _jwtGenerator = jwtGenerator;
        _opaqueGenerator = opaqueGenerator;
    }

    public Task<IssuedAccessToken> GenerateAccessTokenAsync(
        JwtTokenDescriptorContext context,
        CancellationToken cancellationToken = default) =>
        _optionsMonitor.CurrentValue.AccessTokenFormat == AccessTokenFormat.Opaque
            ? _opaqueGenerator.GenerateAccessTokenAsync(context, cancellationToken)
            : _jwtGenerator.GenerateAccessTokenAsync(context, cancellationToken);
}
