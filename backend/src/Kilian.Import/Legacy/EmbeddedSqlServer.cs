using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;

namespace Kilian.Import.Legacy;

/// <summary>The embedded SQL Server did not start in time or exited. The message is German and holds no secret.</summary>
public sealed class EmbeddedSqlServerException(string message) : Exception(message);

/// <summary>
/// The SQL Server of the tool image, started as a child process for the restore of the legacy backup (research R1). The sa
/// password is random, kept in memory and never logged. Used by the command line only; tests bring their own staging server.
/// </summary>
public sealed class EmbeddedSqlServer : IAsyncDisposable
{
    private const string ExecutablePath = "/opt/mssql/bin/sqlservr";
    private const int ExcerptLines = 8;
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(120);

    private readonly Process _process;
    private readonly string _password;
    private readonly Queue<string> _tail = new();
    private bool _disposed;

    private EmbeddedSqlServer(Process process, string password)
    {
        _process = process;
        _password = password;
        ConnectionString = new SqlConnectionStringBuilder
        {
            DataSource = "localhost,1433",
            UserID = "sa",
            Password = password,
            TrustServerCertificate = true,
            InitialCatalog = "master",
            ConnectTimeout = 5,
        }.ConnectionString;
    }

    /// <summary>The connection string of the embedded server. It holds the password: never print or report it.</summary>
    public string ConnectionString { get; }

    /// <summary>Starts the server and waits until it accepts connections.</summary>
    /// <param name="cancellationToken">Cancels the wait; the process is stopped then.</param>
    /// <returns>The running server; dispose it to shut it down.</returns>
    /// <exception cref="EmbeddedSqlServerException">The server did not become ready within 120 seconds or exited early.</exception>
    public static async Task<EmbeddedSqlServer> StartAsync(CancellationToken cancellationToken = default)
    {
        var password = GeneratePassword();
        var info = new ProcessStartInfo(ExecutablePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.Environment["ACCEPT_EULA"] = "Y";
        info.Environment["MSSQL_SA_PASSWORD"] = password;

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new EmbeddedSqlServerException("Der eingebettete SQL Server ist nicht gestartet.");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new EmbeddedSqlServerException("Der eingebettete SQL Server ist nicht gestartet: " + exception.Message);
        }

        var server = new EmbeddedSqlServer(process, password);
        process.OutputDataReceived += (_, args) => server.Remember(args.Data);
        process.ErrorDataReceived += (_, args) => server.Remember(args.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await server.WaitUntilReadyAsync(cancellationToken);
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }

        return server;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_process.HasExited)
            {
                await ShutDownAsync();
            }
        }
        finally
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync();
            }

            _process.Dispose();
        }
    }

    private async Task ShutDownAsync()
    {
        try
        {
            await using var connection = new SqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand("SHUTDOWN WITH NOWAIT", connection);
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException)
        {
            // The connection drops while the server shuts down.
        }

        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await _process.WaitForExitAsync(wait.Token);
        }
        catch (OperationCanceledException)
        {
            // Killed by the caller's finally block.
        }
    }

    private async Task WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < StartTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_process.HasExited)
            {
                break;
            }

            if (await CanConnectAsync(cancellationToken))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        throw new EmbeddedSqlServerException("Der eingebettete SQL Server ist nicht gestartet." + Excerpt());
    }

    private async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new SqlConnection(ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return true;
        }
        catch (SqlException)
        {
            return false;
        }
    }

    private void Remember(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        lock (_tail)
        {
            _tail.Enqueue(line.Replace(_password, "***", StringComparison.Ordinal));
            while (_tail.Count > ExcerptLines)
            {
                _tail.Dequeue();
            }
        }
    }

    private string Excerpt()
    {
        lock (_tail)
        {
            return _tail.Count == 0 ? string.Empty : " Letzte Ausgabe: " + string.Join(" | ", _tail);
        }
    }

    /// <summary>24 random characters with upper case, lower case, digit and symbol, which SQL Server's password policy accepts.</summary>
    private static string GeneratePassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "-_.!#%*+";
        const string all = upper + lower + digits + symbols;

        var characters = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)],
            lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)],
            symbols[RandomNumberGenerator.GetInt32(symbols.Length)],
        };
        while (characters.Count < 24)
        {
            characters.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        }

        RandomNumberGenerator.Shuffle(CollectionsMarshalSpan(characters));
        return new string([.. characters]);
    }

    private static Span<char> CollectionsMarshalSpan(List<char> list) =>
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);
}
