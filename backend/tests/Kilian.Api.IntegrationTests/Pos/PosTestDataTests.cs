using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>The retry of <see cref="PosTestData"/>'s reads against a real deadlock: only a deadlock victim is run again.</summary>
public sealed class PosTestDataTests : IDisposable
{
    private readonly KilianFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ARead_ChosenAsTheDeadlockVictim_IsRunAgain()
    {
        // The sequence counts the runs of the read: unlike a row, it is not rolled back with the victim's transaction.
        await PosTestData.ExecuteAsync(
            _factory,
            "CREATE SEQUENCE ProbeRuns AS int START WITH 1; CREATE TABLE Probe (Id int PRIMARY KEY, Value int NOT NULL); " +
            "INSERT INTO Probe VALUES (1, 10), (2, 20)");
        await using var writer = new SqlConnection(_factory.ConnectionString);
        await writer.OpenAsync();
        await RunAsync(writer, "SET DEADLOCK_PRIORITY HIGH; BEGIN TRANSACTION; UPDATE Probe SET Value = 21 WHERE Id = 2");

        // The read locks row 1 and then waits for row 2, which the writer holds.
        var read = PosTestData.ScalarAsync<string>(
            _factory,
            "SET DEADLOCK_PRIORITY LOW; SET XACT_ABORT ON; DECLARE @run int = NEXT VALUE FOR ProbeRuns, @first int, @second int; " +
            "BEGIN TRANSACTION; SELECT @first = Value FROM Probe WITH (UPDLOCK, ROWLOCK) WHERE Id = 1; " +
            "SELECT @second = Value FROM Probe WITH (UPDLOCK, ROWLOCK) WHERE Id = 2; COMMIT; " +
            "SELECT CONCAT(@run, ':', @first, ':', @second)");
        await WaitUntilBlockedByAsync(writer);

        // Closes the cycle: SQL Server ends it by rolling back the read (lower priority), and the writer goes on.
        await RunAsync(writer, "UPDATE Probe SET Value = 11 WHERE Id = 1; COMMIT");

        Assert.Equal("2:11:21", await read);
    }

    [Fact]
    public async Task ARead_FailingWithAnotherError_IsNotRunAgain()
    {
        await PosTestData.ExecuteAsync(_factory, "CREATE SEQUENCE ProbeRuns AS int START WITH 1");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ScalarAsync<int>(
            _factory, "DECLARE @run int = NEXT VALUE FOR ProbeRuns; THROW 50000, 'not a deadlock', 1"));

        Assert.Equal(50000, exception.Number);
        Assert.Equal(2, await PosTestData.ScalarAsync<int>(_factory, "SELECT NEXT VALUE FOR ProbeRuns"));
    }

    private static async Task RunAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Polls until another session of this database waits for a lock of <paramref name="blocker"/>.</summary>
    private static async Task WaitUntilBlockedByAsync(SqlConnection blocker)
    {
        await using var command = blocker.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while ((int)(await command.ExecuteScalarAsync(timeout.Token))! == 0)
        {
            await Task.Delay(20, timeout.Token);
        }
    }
}
