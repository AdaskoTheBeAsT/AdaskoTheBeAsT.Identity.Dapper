using System.Text;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AwesomeAssertions;
using Microsoft.Extensions.Hosting.Internal;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.WebApi.Test;

public sealed class DemoKeyValidationCoverageTests
{
    [Fact]
    public void ValidatorsRejectPublicDemoKeyForSigningAndTokenHashingOutsideDevelopment()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
#pragma warning disable SCS0018, SEC0116 // Read a fixed packaged filename under the test application's directory, never request input.
        using var settings = JsonDocument.Parse(File.ReadAllText(path));
#pragma warning restore SCS0018, SEC0116
        var demoKey = settings.RootElement
            .GetProperty("TokenServiceOptions")
            .GetProperty("SigningKey")
            .GetString()!;

        var hmacStringFailures = new List<string>();
        var hmacStringKey = new HmacSigningKey { Kid = "demo-str", SymmetricKey = demoKey };
        hmacStringKey.Validate(requirePrivateKey: true, isDevelopment: false, hmacStringFailures);
        hmacStringFailures.Should().Contain(f => f.Contains("demo signing key", StringComparison.OrdinalIgnoreCase));

        var hmacByteFailures = new List<string>();
        var hmacByteKey = new HmacSigningKey { Kid = "demo-bytes", SymmetricKeyBytes = Encoding.UTF8.GetBytes(demoKey) };
        hmacByteKey.Validate(requirePrivateKey: true, isDevelopment: false, hmacByteFailures);
        hmacByteFailures.Should().Contain(f => f.Contains("demo signing key", StringComparison.OrdinalIgnoreCase));

        var prodValidator = new IdentityJwtValidationOptionsValidator(new HostingEnvironment { EnvironmentName = "Production" });

        var demoActiveHashOptions = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashKey = demoKey,
        };
        demoActiveHashOptions.Audiences.Add("https://api.example.test");
        var activeHashResult = prodValidator.Validate(name: null, demoActiveHashOptions);
        activeHashResult.Failed.Should().BeTrue();
        activeHashResult.Failures.Should().Contain(f => f.Contains("TokenHashKey", StringComparison.Ordinal));

        var demoPrevHashOptions = new IdentityJwtValidationOptions
        {
            Issuer = "https://auth.example.test",
            AccessTokenValidationMode = AccessTokenValidationMode.OpaqueOnly,
            TokenHashKey = new string('p', 32),
        };
        demoPrevHashOptions.Audiences.Add("https://api.example.test");
        demoPrevHashOptions.AddPreviousTokenHashKey("legacy-demo", demoKey);
        var prevHashResult = prodValidator.Validate(name: null, demoPrevHashOptions);
        prevHashResult.Failed.Should().BeTrue();
        prevHashResult.Failures.Should().Contain(f => f.Contains("legacy-demo", StringComparison.Ordinal));
    }
}
