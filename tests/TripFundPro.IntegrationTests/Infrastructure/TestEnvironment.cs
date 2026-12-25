using System.IO.Pipes;
using System.Net.Sockets;

namespace TripFundPro.IntegrationTests.Infrastructure;

/// <summary>
/// Decides where the integration tests get SQL Server from:
/// <list type="number">
///   <item><c>TRIPFUND_TEST_SQL</c>: a connection string to a server where the login may create and drop databases.
///   Each run creates its own <c>TripFundIT_*</c> databases and drops them afterwards.</item>
///   <item>Otherwise Docker (Testcontainers starts SQL Server 2022 and removes it afterwards).</item>
/// </list>
/// With neither available the tests are reported as skipped, not failed.
/// </summary>
internal static class TestEnvironment
{
    public const string SqlVariable = "TRIPFUND_TEST_SQL";

    public static string? ExternalSqlServer =>
        Environment.GetEnvironmentVariable(SqlVariable) is { Length: > 0 } cs ? cs : null;

    private static readonly Lazy<string?> skipReason = new(() =>
        ExternalSqlServer is not null || DockerIsReachable()
            ? null
            : $"Needs SQL Server: start Docker, or set {SqlVariable} to a connection string whose login can create databases.");

    /// <summary>Null when the tests can run.</summary>
    public static string? SkipReason => skipReason.Value;

    /// <summary>Asks the engine for <c>/_ping</c>: a running Docker Desktop whose engine failed still exposes the pipe.</summary>
    private static bool DockerIsReachable()
    {
        if (Environment.GetEnvironmentVariable("DOCKER_HOST") is { Length: > 0 }) return true;
        try
        {
            Stream stream;
            if (OperatingSystem.IsWindows())
            {
                var pipe = new NamedPipeClientStream(".", "docker_engine", PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(1000);
                stream = pipe;
            }
            else
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint("/var/run/docker.sock"));
                stream = new NetworkStream(socket, ownsSocket: true);
            }

            using (stream)
            {
                stream.Write("GET /_ping HTTP/1.0\r\nHost: docker\r\n\r\n"u8);
                var buffer = new byte[256];
                var read = stream.ReadAsync(buffer).AsTask();
                if (!read.Wait(TimeSpan.FromSeconds(3))) return false;
                var head = System.Text.Encoding.ASCII.GetString(buffer, 0, read.Result);
                return head.StartsWith("HTTP/1.", StringComparison.Ordinal) && head.Contains(" 200 ", StringComparison.Ordinal);
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or UnauthorizedAccessException or AggregateException)
        {
            return false;
        }
    }
}

/// <summary>A test that needs SQL Server; skipped (with the reason) when none is available.</summary>
public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    {
        if (TestEnvironment.SkipReason is { } reason) Skip = reason;
    }
}
