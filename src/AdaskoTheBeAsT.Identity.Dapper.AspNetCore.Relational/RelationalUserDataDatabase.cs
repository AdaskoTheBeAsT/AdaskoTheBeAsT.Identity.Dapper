using System.Data;
using System.Data.Common;

namespace AdaskoTheBeAsT.Identity.Dapper.AspNetCore.Relational;

internal sealed class RelationalUserDataDatabase(
    Func<DbConnection> connect,
    RelationalUserDataConfig config,
    Func<DbConnection, CancellationToken, Task>? afterOpen = null,
    Func<DbConnection, bool, CancellationToken, Task<DbTransaction>>? beginTransaction = null)
{
    public RelationalUserDataConfig Config { get; } = config;

    public SqlDialect Dialect => Config.Dialect;

    public async Task<T> ReadAsync<T>(Func<RelationalSession, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            return await read(new RelationalSession(connection, transaction: null, Dialect, cancellationToken)).ConfigureAwait(false);
        }
    }

    public async Task<T> ReadTransactionAsync<T>(Func<RelationalSession, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = await BeginTransactionCoreAsync(connection, isWrite: false, cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var session = new RelationalSession(connection, transaction, Dialect, cancellationToken);
                var result = await read(session).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }
    }

    public async Task<int> ExecuteAsync(string sql, CancellationToken cancellationToken, params object?[] args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var session = new RelationalSession(connection, transaction: null, Dialect, cancellationToken);
            return await session.ExecuteAsync(sql, args).ConfigureAwait(false);
        }
    }

    public async Task<T> WriteOwnerAsync<T>(
        object ownerKey,
        Func<RelationalSession, bool, Task<T>> write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            var transaction = await BeginTransactionCoreAsync(connection, isWrite: true, cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var session = new RelationalSession(connection, transaction, Dialect, cancellationToken);
                var ownerExists = await LockOwnerAsync(session, ownerKey).ConfigureAwait(false);
                var result = await write(session, ownerExists).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
        }
    }

    private async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connect);
        var connection = connect.Invoke();
        try
        {
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }

            if (afterOpen is not null)
            {
                await afterOpen(connection, cancellationToken).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<DbTransaction> BeginTransactionCoreAsync(
        DbConnection connection,
        bool isWrite,
        CancellationToken cancellationToken)
    {
        if (beginTransaction is not null)
        {
            return await beginTransaction(connection, isWrite, cancellationToken).ConfigureAwait(false);
        }

        // Oracle supports ReadCommitted/Serializable (not RepeatableRead);
        // PostgreSQL and MySQL use RepeatableRead for consistent read snapshots and ReadCommitted for locked writes.
        var isolation = isWrite || Dialect.IsOracle
            ? IsolationLevel.ReadCommitted
            : IsolationLevel.RepeatableRead;
        return await connection.BeginTransactionAsync(isolation, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> LockOwnerAsync(RelationalSession session, object ownerKey)
    {
        if (Dialect.IsSqlite)
        {
            // SQLite already serializes writers via BEGIN IMMEDIATE; individual queries check aspnetusers.
            return true;
        }

        var rows = await session.QueryAsync(
            $"SELECT 1 FROM {Config.UsersTable} WHERE Id = @p0 FOR UPDATE",
            static _ => 1,
            ownerKey).ConfigureAwait(false);
        return rows.Count > 0;
    }
}
