using System;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Tokens;

public sealed class OpaqueSecurityToken : SecurityToken
{
    public OpaqueSecurityToken(
        string jwtId,
        string issuer,
        string sessionId,
        string subject,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jwtId);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        Id = jwtId;
        Issuer = issuer;
        SessionId = sessionId;
        Subject = subject;
        IssuedAtUtc = issuedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public override string Id { get; }

    public override string Issuer { get; }

    public string SessionId { get; }

    public string Subject { get; }

    public DateTimeOffset IssuedAtUtc { get; }

    public DateTimeOffset ExpiresAtUtc { get; }

    public override SecurityKey? SecurityKey => null;

    public override SecurityKey? SigningKey { get; set; }

    public override DateTime ValidFrom => IssuedAtUtc.UtcDateTime;

    public override DateTime ValidTo => ExpiresAtUtc.UtcDateTime;
}
