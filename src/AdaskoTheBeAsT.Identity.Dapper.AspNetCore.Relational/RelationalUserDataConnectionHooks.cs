using System.Data.Common;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal sealed class RelationalUserDataConnectionHooks(
    Func<DbConnection, CancellationToken, Task>? afterOpen,
    Func<DbConnection, bool, CancellationToken, Task<DbTransaction>>? beginTransaction)
{
    public Func<DbConnection, CancellationToken, Task>? AfterOpen { get; } = afterOpen;

    public Func<DbConnection, bool, CancellationToken, Task<DbTransaction>>? BeginTransaction { get; } = beginTransaction;
}
