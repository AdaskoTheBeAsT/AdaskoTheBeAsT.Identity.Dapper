using System;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

internal sealed class HybridAccessTokenHandler : TokenHandler
{
    private readonly JsonWebTokenHandler _jwtHandler;
    private readonly OpaqueAccessTokenHandler _opaqueHandler;

    public HybridAccessTokenHandler(
        JsonWebTokenHandler jwtHandler,
        OpaqueAccessTokenHandler opaqueHandler)
    {
        ArgumentNullException.ThrowIfNull(jwtHandler);
        ArgumentNullException.ThrowIfNull(opaqueHandler);
        _jwtHandler = jwtHandler;
        _opaqueHandler = opaqueHandler;
    }

    public override Task<TokenValidationResult> ValidateTokenAsync(
        string token,
        TokenValidationParameters validationParameters)
    {
        ArgumentNullException.ThrowIfNull(validationParameters);

        if (OpaqueAccessTokenHandler.CanReadToken(token))
        {
            return _opaqueHandler.ValidateTokenAsync(token, validationParameters);
        }

        return _jwtHandler.ValidateTokenAsync(token, validationParameters);
    }
}
