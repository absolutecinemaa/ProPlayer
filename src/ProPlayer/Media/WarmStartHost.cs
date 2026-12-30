using System.IO.Pipes;
using System.Text;

namespace ProPlayer.Media;

/// <summary>
/// Lightweight named-pipe single-instance IPC for instant warm-start reopening.
/// When a second ProPlayer process launches, it forwards its target file path in &lt;10 ms
/// to the resident instance and exits before initializing WinUI.
/// </summary>
internal static class WarmStartHost
{
    private static readonly string PipeName =
        $"ProPlayer.WarmStart.{SanitizeUser(Environment.UserName)}.v1";

    private static CancellationTokenSource? _cts;
    private static Task? _serverTask;

    private static string SanitizeUser(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "default";
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_');
        return sb.ToString();
    }

    /// <summary>
    /// Attempts to forward <paramref name="filePath"/> (or empty string for empty launch)
    /// to an already-running resident ProPlayer instance. Returns true if forwarded.
    /// </summary>
    public static bool TryForwardToExistingInstance(string? filePath)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.None);
            client.Connect(timeout: 70);
            byte[] payload = Encoding.UTF8.GetBytes((filePath ?? "") + "\n");
            client.Write(payload, 0, payload.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Starts listening for incoming launch requests on a background thread.</summary>
    public static void StartServer(Action<string?> onWakeRequested)
    {
        StopServer();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _serverTask = Task.Run(() => ListenLoopAsync(onWakeRequested, cts.Token), cts.Token);
    }

    /// <summary>Stops the warm-start IPC listener.</summary>
    public static void StopServer()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            try { cts.Dispose(); } catch { }
        }
        _serverTask = null;
    }

    private static async Task ListenLoopAsync(Action<string?> onWakeRequested, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                string? target = string.IsNullOrWhiteSpace(line) ? null : line.Trim();

                try
                {
                    onWakeRequested(target);
                }
                catch
                {
                    // Never crash listener thread on UI dispatch errors.
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(120, ct).ConfigureAwait(false); }
                catch { break; }
            }
        }
    }
}
