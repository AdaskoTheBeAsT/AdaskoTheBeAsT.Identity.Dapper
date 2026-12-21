using System;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public abstract class JwtSigningKey
{
    public string Kid { get; set; } = "default";

    public bool IsActiveSigningKey { get; set; } = true;

    public abstract string AlgorithmName { get; }

    public virtual bool IsPostQuantum => false;

    public abstract JwtMaterializedKey CreateSecurityKey(bool requirePrivateKey);

    public virtual void Validate(
        bool requirePrivateKey,
        bool isDevelopment,
        ICollection<string> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);

        if (string.IsNullOrWhiteSpace(Kid))
        {
            failures.Add("Every SigningKey must specify a non-empty Kid.");
            return;
        }

        try
        {
            using var materialized = CreateSecurityKey(requirePrivateKey);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or PlatformNotSupportedException or FormatException)
        {
            failures.Add(ex.Message);
        }
        catch (CryptographicException ex)
        {
            failures.Add($"Invalid cryptographic key '{Kid}': {ex.Message}");
        }
    }
}
