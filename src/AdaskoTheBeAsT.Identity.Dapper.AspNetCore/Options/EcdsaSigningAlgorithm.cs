using System;
using System.Diagnostics.CodeAnalysis;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public enum EcdsaSigningAlgorithm
{
    [SuppressMessage(
        "Info Code Smell",
        "S1133:Deprecated code should be removed",
        Justification = "Retained in 7.0.0 for retiring ES256 key verification and explicit opt-in transition signing ahead of NIST's January 1, 2028 cutoff.")]
    [Obsolete("ECDSA P-256 (ES256) was deprecated by NIST on December 30, 2026 and will be disallowed for signing after December 31, 2027. Migrate to ML-DSA-65/87 (FIPS 204) or use ES384 (P-384) / ES512 (P-521) as an interim step. Retain ES256 only for verification of retiring keys.")]
    ES256 = 0,
    ES384 = 1,
    ES512 = 2,
}
