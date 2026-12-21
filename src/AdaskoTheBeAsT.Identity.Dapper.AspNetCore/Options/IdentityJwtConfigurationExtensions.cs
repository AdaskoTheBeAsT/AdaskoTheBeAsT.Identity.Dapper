using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Options;

public static class IdentityJwtConfigurationExtensions
{
    public static void BindFromConfiguration(
        this IdentityJwtValidationOptions options,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);

        var filtered = new ExcludingKeyConfiguration(configuration, nameof(IdentityJwtValidationOptions.SigningKeys));
        filtered.Bind(options);
        options.AddSigningKeysFromConfiguration(
            configuration.GetSection(nameof(IdentityJwtValidationOptions.SigningKeys)));
    }

    public static void AddSigningKeysFromConfiguration(
        this IdentityJwtValidationOptions options,
        IConfigurationSection signingKeysSection)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(signingKeysSection);

        var entries = signingKeysSection.Get<List<JwtSigningKeyConfigurationEntry>>();
        if (entries == null || entries.Count == 0)
        {
            return;
        }

        foreach (var entry in entries)
        {
            options.SigningKeys.Add(entry.ToSigningKey());
        }
    }

    private sealed class ExcludingKeyConfiguration : IConfiguration
    {
        private readonly IConfiguration _inner;
        private readonly string _excludedKey;

        public ExcludingKeyConfiguration(
            IConfiguration inner,
            string excludedKey)
        {
            _inner = inner;
            _excludedKey = excludedKey;
        }

        public string? this[string key]
        {
            get
            {
                return IsExcluded(key) ? null : _inner[key];
            }

            set
            {
                if (!IsExcluded(key))
                {
                    _inner[key] = value;
                }
            }
        }

        public IEnumerable<IConfigurationSection> GetChildren() =>
            _inner.GetChildren().Where(child => !IsExcluded(child.Key));

        public IChangeToken GetReloadToken() => _inner.GetReloadToken();

        public IConfigurationSection GetSection(string key) =>
            IsExcluded(key)
                ? new EmptyConfigurationSection(key)
                : _inner.GetSection(key);

        private bool IsExcluded(string key) =>
            string.Equals(key, _excludedKey, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class EmptyConfigurationSection : IConfigurationSection
    {
        public EmptyConfigurationSection(string key)
        {
            Key = key;
            Path = key;
        }

        public string Key { get; }

        public string Path { get; }

        public string? Value
        {
            get => null;
            set => throw new NotSupportedException();
        }

        public string? this[string key]
        {
            get => null;
            set => throw new NotSupportedException();
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => NullChangeToken.Singleton;

        public IConfigurationSection GetSection(string key) => new EmptyConfigurationSection(key);
    }

    private sealed class NullChangeToken : IChangeToken
    {
        public static readonly NullChangeToken Singleton = new();

        public bool HasChanged => false;

        public bool ActiveChangeCallbacks => false;

        public IDisposable RegisterChangeCallback(
            Action<object?> callback,
            object? state) =>
            EmptyDisposable.Singleton;
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public static readonly EmptyDisposable Singleton = new();

        public void Dispose()
        {
            // No-op disposable for empty configuration change token.
        }
    }
}
