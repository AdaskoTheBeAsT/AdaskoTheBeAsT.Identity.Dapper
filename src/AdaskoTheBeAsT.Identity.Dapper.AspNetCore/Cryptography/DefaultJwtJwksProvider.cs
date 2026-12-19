using System;
using System.Buffers;
using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using Microsoft.IdentityModel.Tokens;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Cryptography;

public sealed class DefaultJwtJwksProvider : IJwtJwksProvider
{
    private readonly IJwtValidationKeysProvider _validationKeysProvider;

    public DefaultJwtJwksProvider(IJwtValidationKeysProvider validationKeysProvider)
    {
        ArgumentNullException.ThrowIfNull(validationKeysProvider);
        _validationKeysProvider = validationKeysProvider;
    }

    public JsonWebKeySet GetJwks(JwksKeyFilter filter = JwksKeyFilter.All)
    {
        var jwks = new JsonWebKeySet();
        var entries = _validationKeysProvider.GetValidationKeyEntries();

        foreach (var entry in entries)
        {
            if (!MatchesFilter(entry, filter))
            {
                continue;
            }

            var publicJwk = TryCreatePublicJwk(entry);
            if (publicJwk != null)
            {
                jwks.Keys.Add(publicJwk);
            }
        }

        return jwks;
    }

    public string GetJwksJson(JwksKeyFilter filter = JwksKeyFilter.All)
    {
        var jwks = GetJwks(filter);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("keys");
            foreach (var key in jwks.Keys)
            {
                WritePublicJwk(writer, key);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static bool MatchesFilter(
        JwtValidationKeyEntry entry,
        JwksKeyFilter filter) =>
        filter switch
        {
            JwksKeyFilter.All => true,
            JwksKeyFilter.ClassicalOnly => !entry.IsPostQuantum,
            JwksKeyFilter.PostQuantumOnly => entry.IsPostQuantum,
            _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unsupported JWKS key filter."),
        };

    private static JsonWebKey? TryCreatePublicJwk(JwtValidationKeyEntry entry)
    {
        if (entry.Key is SymmetricSecurityKey)
        {
            return null;
        }

        if (entry.Key is MlDsaSecurityKey mlDsaKey)
        {
            return CreatePublicMlDsaJwk(mlDsaKey, entry);
        }

        if (entry.Key is ECDsaSecurityKey ecdsaKey)
        {
            var converted = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(ecdsaKey);
            return new JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.EllipticCurve,
                Use = JsonWebKeyUseNames.Sig,
                Kid = entry.Kid,
                Alg = entry.Algorithm,
                Crv = converted.Crv,
                X = converted.X,
                Y = converted.Y,
            };
        }

        if (entry.Key is RsaSecurityKey rsaKey)
        {
            var converted = JsonWebKeyConverter.ConvertFromRSASecurityKey(rsaKey);
            return new JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.RSA,
                Use = JsonWebKeyUseNames.Sig,
                Kid = entry.Kid,
                Alg = entry.Algorithm,
                N = converted.N,
                E = converted.E,
            };
        }

        if (entry.Key is X509SecurityKey x509Key)
        {
            return CreatePublicX509Jwk(x509Key, entry);
        }

        if (entry.Key is JsonWebKey rawJwk)
        {
            return SanitizePublicJwk(rawJwk, entry);
        }

        var generic = JsonWebKeyConverter.ConvertFromSecurityKey(entry.Key);
        return SanitizePublicJwk(generic, entry);
    }

    private static JsonWebKey CreatePublicMlDsaJwk(
        MlDsaSecurityKey mlDsaKey,
        JwtValidationKeyEntry entry)
    {
        var converted = JsonWebKeyConverter.ConvertFromMlDsaSecurityKey(mlDsaKey);
        var pub = converted.Pub;
        if (string.IsNullOrWhiteSpace(pub))
        {
#if !NET11_0_OR_GREATER
#pragma warning disable SYSLIB5006
#endif
            pub = Base64Url.EncodeToString(mlDsaKey.MLDsa.ExportMLDsaPublicKey());
#if !NET11_0_OR_GREATER
#pragma warning restore SYSLIB5006
#endif
        }

        return new JsonWebKey
        {
            Kty = JsonWebAlgorithmsKeyTypes.Akp,
            Use = JsonWebKeyUseNames.Sig,
            Kid = entry.Kid,
            Alg = entry.Algorithm,
            Pub = pub,
        };
    }

    private static JsonWebKey? CreatePublicX509Jwk(
        X509SecurityKey x509Key,
        JwtValidationKeyEntry entry)
    {
#if !NET11_0_OR_GREATER
#pragma warning disable SYSLIB5006
#endif
        using var certMlDsa = x509Key.Certificate.GetMLDsaPublicKey();
        if (certMlDsa != null)
        {
            var pub = Base64Url.EncodeToString(certMlDsa.ExportMLDsaPublicKey());
            return new JsonWebKey
            {
                Kty = JsonWebAlgorithmsKeyTypes.Akp,
                Use = JsonWebKeyUseNames.Sig,
                Kid = entry.Kid,
                Alg = entry.Algorithm,
                Pub = pub,
            };
        }
#if !NET11_0_OR_GREATER
#pragma warning restore SYSLIB5006
#endif

        var converted = JsonWebKeyConverter.ConvertFromX509SecurityKey(x509Key, representAsRsaKey: true);
        return SanitizePublicJwk(converted, entry);
    }

    private static JsonWebKey? SanitizePublicJwk(
        JsonWebKey source,
        JwtValidationKeyEntry entry)
    {
        if (string.IsNullOrWhiteSpace(source.Kty) ||
            string.Equals(source.Kty, JsonWebAlgorithmsKeyTypes.Octet, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var publicKey = new JsonWebKey
        {
            Kty = source.Kty,
            Use = JsonWebKeyUseNames.Sig,
            Kid = entry.Kid,
            Alg = entry.Algorithm,
            Pub = source.Pub,
            Crv = source.Crv,
            X = source.X,
            Y = source.Y,
            N = source.N,
            E = source.E,
            X5t = source.X5t,
        };

        foreach (var cert in source.X5c)
        {
            publicKey.X5c.Add(cert);
        }

        return publicKey;
    }

    private static void WritePublicJwk(
        Utf8JsonWriter writer,
        JsonWebKey key)
    {
        writer.WriteStartObject();
        WriteOptionalString(writer, "kty", key.Kty);
        WriteOptionalString(writer, "use", key.Use);
        WriteOptionalString(writer, "kid", key.Kid);
        WriteOptionalString(writer, "alg", key.Alg);
        WriteOptionalString(writer, "pub", key.Pub);
        WriteOptionalString(writer, "crv", key.Crv);
        WriteOptionalString(writer, "x", key.X);
        WriteOptionalString(writer, "y", key.Y);
        WriteOptionalString(writer, "n", key.N);
        WriteOptionalString(writer, "e", key.E);
        WriteOptionalString(writer, "x5t", key.X5t);

        if (key.X5c.Count > 0)
        {
            writer.WriteStartArray("x5c");
            foreach (var cert in key.X5c)
            {
                writer.WriteStringValue(cert);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static void WriteOptionalString(
        Utf8JsonWriter writer,
        string name,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            writer.WriteString(name, value);
        }
    }
}
