using FluentAssertions;
using Npgsql;
using QuroErp.Tests.Common;

namespace QuroERP.Database.Tests;

/// <summary>The test schema lock (test infrastructure): held while the action runs, nested calls do not wait, always freed.</summary>
public class SchemaLockTests
{
    // The session holding the advisory lock of SchemaLock.Key: a bigint key is classid (high half) and objid (low half)
    private static readonly string Holder = $"""
        SELECT pid FROM pg_locks
        WHERE locktype = 'advisory' AND granted AND objsubid = 1
          AND classid::bigint = {SchemaLock.Key} >> 32 AND objid::bigint = {SchemaLock.Key} & 4294967295
        """;

    [DatabaseFact]
    public void Run_HoldsTheLock_NestedCallsDoNotWait_AndFreesIt()
    {
        var holder = 0;

        var result = SchemaLock.Run(TestDatabase.ConnectionString!, () =>
        {
            SchemaLock.IsHeld.Should().BeTrue();
            holder = HolderPid();
            return SchemaLock.Run(TestDatabase.ConnectionString!, () => 42);
        });

        result.Should().Be(42);
        holder.Should().BePositive();
        SchemaLock.IsHeld.Should().BeFalse();
        HeldBy(holder).Should().BeFalse();
    }

    [DatabaseFact]
    public void Run_WhenTheActionThrows_PassesTheErrorOn_AndFreesTheLock()
    {
        var holder = 0;

        var act = () => SchemaLock.Run(TestDatabase.ConnectionString!, () =>
        {
            holder = HolderPid();
            throw new InvalidOperationException("boom");
        });

        act.Should().Throw<InvalidOperationException>().WithMessage("boom");
        SchemaLock.IsHeld.Should().BeFalse();
        HeldBy(holder).Should().BeFalse();
    }

    private static int HolderPid()
    {
        using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(Holder, connection);
        return (int)command.ExecuteScalar()!;
    }

    private static bool HeldBy(int pid)
    {
        using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand($"SELECT EXISTS (SELECT 1 FROM ({Holder}) h WHERE h.pid = @pid)", connection);
        command.Parameters.AddWithValue("pid", pid);
        return command.ExecuteScalar() is true;
    }
}
