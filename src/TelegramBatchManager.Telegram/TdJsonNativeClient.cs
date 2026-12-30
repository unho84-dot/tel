using System.Runtime.InteropServices;

namespace TelegramBatchManager.Telegram;

/// <summary>
/// Thin TDLib JSON-interface transport. It does not authenticate or send anything by itself;
/// callers must issue explicit TDLib requests and handle authorization updates.
/// </summary>
public sealed class TdJsonNativeClient : IDisposable
{
    private IntPtr _client;
    private readonly ReaderWriterLockSlim _lifetime = new(LockRecursionPolicy.NoRecursion);

    public static string RuntimePath => Path.Combine(AppContext.BaseDirectory, "tdjson.dll");
    public static bool IsRuntimeAvailable => File.Exists(RuntimePath);

    public TdJsonNativeClient()
    {
        _client = td_json_client_create();
        if (_client == IntPtr.Zero) throw new InvalidOperationException("TDLib JSON client creation failed.");
    }

    public void Send(string jsonRequest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonRequest);
        _lifetime.EnterReadLock();
        try
        {
            var client = _client;
            ObjectDisposedException.ThrowIf(client == IntPtr.Zero, this);
            td_json_client_send(client, jsonRequest);
        }
        finally { _lifetime.ExitReadLock(); }
    }

    public async Task<string?> ReceiveAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            _lifetime.EnterReadLock();
            try
            {
                var client = _client;
                ObjectDisposedException.ThrowIf(client == IntPtr.Zero, this);
                cancellationToken.ThrowIfCancellationRequested();
                var result = td_json_client_receive(client, Math.Max(0, timeout.TotalSeconds));
                return result == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(result);
            }
            finally { _lifetime.ExitReadLock(); }
        }, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _lifetime.EnterWriteLock();
        try
        {
            var client = Interlocked.Exchange(ref _client, IntPtr.Zero);
            if (client != IntPtr.Zero) td_json_client_destroy(client);
        }
        finally { _lifetime.ExitWriteLock(); }
    }

    [DllImport("tdjson.dll", EntryPoint = "td_json_client_create", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr td_json_client_create();

    [DllImport("tdjson.dll", EntryPoint = "td_json_client_send", CallingConvention = CallingConvention.Cdecl)]
    private static extern void td_json_client_send(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string request);

    [DllImport("tdjson.dll", EntryPoint = "td_json_client_receive", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr td_json_client_receive(IntPtr client, double timeout);

    [DllImport("tdjson.dll", EntryPoint = "td_json_client_destroy", CallingConvention = CallingConvention.Cdecl)]
    private static extern void td_json_client_destroy(IntPtr client);
}
