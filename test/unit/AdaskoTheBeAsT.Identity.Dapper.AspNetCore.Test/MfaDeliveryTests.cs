using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Mfa;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test;

public sealed class MfaDeliveryTests
{
    [Fact]
    public async Task FallbackSenderWarnsWithoutLoggingDestinationsOrSecretsAsync()
    {
        var logger = new CapturingLogger();
        var sender = new LoggingMfaCodeSender<TestUser>(logger);
        var user = new TestUser();
        var ct = TestContext.Current.CancellationToken;
        const string email = "sample@example.test";
        const string phone = "+15550100123";
        const string code = "423987";
        const string setupToken = "synthetic-setup-token";

        await sender.SendEmailCodeAsync(user, email, code, ct);
        await sender.SendSmsCodeAsync(user, phone, code, ct);
        await sender.SendSetupLinkAsync(user, email, new Uri($"https://example.test/setup?token={setupToken}"), ct);

        logger.Entries.Select(entry => entry.Level).Should().Equal(LogLevel.Warning, LogLevel.Warning, LogLevel.Warning);
        logger.Entries.Select(entry => entry.Message).Should().Equal(
            "No custom IMfaCodeSender is registered; MFA Email message was not delivered externally.",
            "No custom IMfaCodeSender is registered; MFA Sms message was not delivered externally.",
            "No custom IMfaCodeSender is registered; MFA SetupLink message was not delivered externally.");
        logger.Fields.Select(field => field.Key).Distinct(StringComparer.Ordinal).Should().BeEquivalentTo("Channel", "{OriginalFormat}");
    }

    private sealed class CapturingLogger : ILogger<LoggingMfaCodeSender<TestUser>>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public List<KeyValuePair<string, object?>> Fields { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Entries.Add((logLevel, formatter(state, exception)));
            Fields.AddRange((IReadOnlyList<KeyValuePair<string, object?>>)state!);
        }
    }
}
