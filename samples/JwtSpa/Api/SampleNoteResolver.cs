using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;

namespace JwtSpa.Api;

internal sealed class SampleNoteResolver : IFolderEntityResolver<Guid>
{
    public string EntityKind => "note";

    public ValueTask<bool> CanReadAsync(Guid ownerId, string entityKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            string.Equals(entityKey, "welcome", StringComparison.Ordinal)
            || string.Equals(entityKey, PrivateKey(ownerId), StringComparison.Ordinal));
    }

    internal static SampleNote[] List(Guid ownerId)
        => [new(new("note", "welcome"), "Welcome"), new(new("note", PrivateKey(ownerId)), "My private note")];

    private static string PrivateKey(Guid ownerId) => $"private-{ownerId:D}";

    internal sealed record SampleNote(EntityReference Entity, string Title);
}
