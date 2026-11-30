using System.IO.Pipes;
using PICTUREit.Core.Diagnostics;
using System.Text;

namespace PICTUREit.Platform.Windows.Native;

/// <summary>
/// One window per user session: a second start passes its file path to the running instance via a named pipe and exits.
/// Mutex and pipe live in the session-local namespace and contain session id and user SID – on a terminal server every user
/// gets their own instance. A separate "PICTUREit_Running" mutex (local and global) lets the setup detect running copies
/// (Inno Setup AppMutex) in any session.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string SetupMutexName = "PICTUREit_Running";

    private readonly Mutex? _instanceMutex;
    private readonly List<Mutex> _setupMutexes = [];
    private readonly string _pipeName;
    private CancellationTokenSource? _listen;

    public bool IsFirst { get; }

    private SingleInstance(string key)
    {
        _pipeName = "PICTUREit-" + key;
        _instanceMutex = new Mutex(initiallyOwned: true, @"Local\PICTUREit-" + key, out var created);
        IsFirst = created;
        if (!created)
        {
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return;
        }

        foreach (var name in new[] { SetupMutexName, @"Global\" + SetupMutexName })
        {
            try
            {
                _setupMutexes.Add(new Mutex(false, name));
            }
            catch (Exception caught)
            {
                // Global objects may be denied (policy); the local one is enough for the current session.
                PICTUREit.Core.Diagnostics.Log.Debug("SingleInstance:42", caught);
            }
        }
    }

    public static SingleInstance Create()
    {
        var key = $"{SessionInfo.SessionId}-{SessionInfo.UserKey}".Replace('\\', '_');
        return new SingleInstance(key);
    }

    /// <summary>Sends the arguments to the first instance. Returns false if it could not be reached.</summary>
    public bool Forward(IReadOnlyList<string> args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            // The first instance may still be starting (pipe not yet open) – Connect waits for it.
            client.Connect(10000);
            var payload = Encoding.UTF8.GetBytes(string.Join('\n', args.Count == 0 ? ["--activate"] : args));
            client.Write(payload);
            client.Flush();
            return true;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SingleInstance:69", caught);
            return false;
        }
    }

    /// <summary>Receives the arguments of later starts (callback on a background thread).</summary>
    public void Listen(Action<string[]> received)
    {
        _listen = new CancellationTokenSource();
        var token = _listen.Token;
        // Several listeners: an Explorer multi-selection starts one process per file at the same time.
        for (var n = 0; n < 4; n++)
        {
            StartListener(received, token);
        }
    }

    private void StartListener(Action<string[]> received, CancellationToken token)
    {
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var memory = new MemoryStream();
                    await server.CopyToAsync(memory, token).ConfigureAwait(false);
                    var text = Encoding.UTF8.GetString(memory.ToArray());
                    received(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception caught)
                {
                    PICTUREit.Core.Diagnostics.Log.Debug("SingleInstance:107", caught);
                    await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }, token).Forget("SingleInstance background job");
    }

    public void Dispose()
    {
        _listen?.Cancel();
        foreach (var m in _setupMutexes)
        {
            m.Dispose();
        }

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            _instanceMutex.Dispose();
        }
    }
}
