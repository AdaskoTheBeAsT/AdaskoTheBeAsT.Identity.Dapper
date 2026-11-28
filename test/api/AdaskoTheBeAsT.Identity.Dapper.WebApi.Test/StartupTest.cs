using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Refresh;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.SqlServer.Stores;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.WebApi.Test;

public sealed class StartupTest
{
    [Fact]
    public void PackagedSettingsContainAValidDemoSigningKey()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
#pragma warning disable SCS0018, SEC0116 // Read a fixed packaged filename under the test application's directory, never request input.
        using var settings = JsonDocument.Parse(File.ReadAllText(path));
#pragma warning restore SCS0018, SEC0116
        var signingKey = settings.RootElement.GetProperty("TokenServiceOptions").GetProperty("SigningKey").GetString();

        // A failure here can expose only null or whitespace, never valid signing-key bytes.
        signingKey.Should().NotBeNullOrWhiteSpace();
        (Encoding.UTF8.GetByteCount(signingKey) >= 32).Should().BeTrue();
    }

    [Fact]
    public async Task DemoSigningKeyStartsApplicationWithoutAnOverrideAsync()
    {
        await using var factory = new StartupFactory(environment: "Development");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal) { ["grant_type"] = "unknown" });
        using var response = await client.PostAsync("/api/token", form, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    [InlineData("Preview")]
    public void DemoSigningKeyFailsStartupOutsideDevelopment(string environment)
    {
        using var factory = new StartupFactory(environment: environment);
        var exception = FluentActions.Invoking(() => factory.CreateClient()).Should().ThrowExactly<InvalidOperationException>().Which;
        exception.Message.Should().Contain("TokenServiceOptions:SigningKey");
        exception.Message.Should().Contain("demo signing key");
    }

    [Fact]
    public void MissingSigningKeyFailsStartup()
    {
        using var factory = new StartupFactory(string.Empty);
        var exception = FluentActions.Invoking(() => factory.CreateClient()).Should().ThrowExactly<InvalidOperationException>().Which;
        exception.Message.Should().Contain("TokenServiceOptions:SigningKey");
    }

    [Theory]
    [InlineData("short")]
    [InlineData("minimum-minus-one")]
    [InlineData("whitespace")]
    public void InvalidSigningKeyFailsStartup(string kind)
    {
        var signingKey = kind switch
        {
            "short" => "short",
            "minimum-minus-one" => new string('a', 31),
            "whitespace" => new string(' ', 32),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        using var factory = new StartupFactory(signingKey);
        var exception = FluentActions.Invoking(() => factory.CreateClient()).Should().ThrowExactly<InvalidOperationException>().Which;
        exception.Message.Should().Contain("TokenServiceOptions:SigningKey");
    }

    [Fact]
    public async Task PrivateRandomSigningKeyStartsApplicationAsync()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal) { ["grant_type"] = "unknown" });
        using var response = await client.PostAsync("/api/token", form, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    [InlineData("Preview")]
    public async Task PrivateRandomSigningKeyStartsApplicationOutsideDevelopmentAsync(string environment)
    {
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        await using var factory = new StartupFactory(signingKey, environment);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal) { ["grant_type"] = "unknown" });
        using var response = await client.PostAsync("/api/token", form, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JwtOptionsAndStorageFollowConfigurationAsync(bool useSqlServerStores)
    {
        var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["IdentityJwt:Issuer"] = "configured-issuer",
            ["IdentityJwt:Audiences:0"] = "configured-audience",
            ["IdentityJwt:TokenHashKey"] = hashKey,
            ["IdentityJwt:UseSqlServerStores"] = useSqlServerStores ? "true" : "false",
            ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=Unused;Integrated Security=True",
        };
        await using var factory = new StartupFactory(signingKey, settings: settings);
        await using var scope = factory.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<IdentityJwtOptions>>().Value;
        options.Issuer.Should().Be("configured-issuer");
        options.Audiences.Should().Equal("configured-audience");
        string.Equals(options.TokenHashKey, hashKey, StringComparison.Ordinal).Should().BeTrue();
        var store = scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>();
        store.Should().BeOfType(useSqlServerStores ? typeof(SqlServerRefreshTokenStore) : typeof(InMemoryRefreshTokenStore));
    }

    private sealed class StartupFactory : WebApplicationFactory<Program>
    {
        private readonly string? _signingKey;
        private readonly string _environment;
        private readonly IReadOnlyDictionary<string, string>? _settings;

        public StartupFactory(
            string? signingKey = null,
            string environment = "Testing",
            IReadOnlyDictionary<string, string>? settings = null)
        {
            _signingKey = signingKey;
            _environment = environment;
            _settings = settings;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            if (_signingKey != null)
            {
                builder.UseSetting("TokenServiceOptions:SigningKey", _signingKey);
            }

            if (_settings != null)
            {
                foreach (var (key, value) in _settings)
                {
                    builder.UseSetting(key, value);
                }
            }

            builder.UseEnvironment(_environment);
        }
    }
}
