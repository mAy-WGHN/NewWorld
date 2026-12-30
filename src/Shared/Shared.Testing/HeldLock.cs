using Npgsql;

namespace Shared.Testing;

/// <summary>
/// Holds a PostgreSQL advisory lock from outside, so requests that need it queue up. Releasing it lets them run one after the other in the
/// order they arrived: a race becomes a fixed sequence.
/// </summary>
public sealed class HeldLock : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;
    private bool _released;

    private HeldLock(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public static async Task<HeldLock> AcquireAsync(string connectionString, long key)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("select pg_advisory_xact_lock(@key)", connection, transaction);
        command.Parameters.AddWithValue("key", key);
        await command.ExecuteNonQueryAsync();
        return new HeldLock(connection, transaction);
    }

    /// <summary>Waits until this many transactions of the database queue for an advisory lock.</summary>
    public async Task WaitForQueueAsync(int waiting)
    {
        for (var attempt = 0; attempt < 600; attempt++)
        {
            await using var command = new NpgsqlCommand(
                "select count(*) from pg_locks where locktype = 'advisory' and not granted and database = (select oid from pg_database where datname = current_database())",
                _connection, _transaction);
            if ((long)(await command.ExecuteScalarAsync())! >= waiting)
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"No {waiting} transactions queued for the lock.");
    }

    public async Task ReleaseAsync()
    {
        _released = true;
        await _transaction.CommitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (!_released)
        {
            await ReleaseAsync();
        }

        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
