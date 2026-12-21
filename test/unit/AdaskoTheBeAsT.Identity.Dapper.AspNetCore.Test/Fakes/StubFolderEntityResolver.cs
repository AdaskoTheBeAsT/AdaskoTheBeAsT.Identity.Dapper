using System;
using System.Threading;
using System.Threading.Tasks;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Test.Fakes;

internal sealed class StubFolderEntityResolver(string entityKind, Func<Guid, string, bool> canRead)
    : IFolderEntityResolver<Guid>
{
    public string EntityKind { get; } = entityKind;

    public ValueTask<bool> CanReadAsync(Guid ownerId, string entityKey, CancellationToken cancellationToken) =>
        ValueTask.FromResult(canRead?.Invoke(ownerId, entityKey) ?? false);
}
