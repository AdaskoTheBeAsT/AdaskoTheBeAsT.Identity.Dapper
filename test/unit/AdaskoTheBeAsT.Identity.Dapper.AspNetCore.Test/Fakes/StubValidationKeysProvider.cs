using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubValidationKeysProvider : IJwtValidationKeysProvider
{
    private readonly IReadOnlyList<JwtValidationKeyEntry> _entries;

    public StubValidationKeysProvider()
        : this([])
    {
    }

    public StubValidationKeysProvider(IReadOnlyList<JwtValidationKeyEntry> entries)
    {
        _entries = entries;
    }

    public IReadOnlyList<SecurityKey> GetValidationKeys() =>
        _entries.Select(e => e.Key).ToArray();

    public IReadOnlyList<string> GetValidAlgorithms() =>
        _entries.Select(e => e.Algorithm).Distinct(StringComparer.Ordinal).ToArray();

    public IReadOnlyList<JwtValidationKeyEntry> GetValidationKeyEntries() => _entries;

    public IEnumerable<SecurityKey> ResolveValidationKeys(
        string? kid,
        string? algorithm) =>
        _entries
            .Where(e =>
                (string.IsNullOrWhiteSpace(kid) || string.Equals(e.Kid, kid, StringComparison.Ordinal)) &&
                string.Equals(e.Algorithm, algorithm, StringComparison.Ordinal))
            .Select(e => e.Key)
            .ToArray();
}
