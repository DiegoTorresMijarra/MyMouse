using System.Collections.Concurrent;
using MyMouse.Api;

namespace MyMouse.HostCore.Hooks;

/// <summary>
/// Los hooks de la página «Eventos» (docs/spec-v8-plugins-aiverse.md §5): cada evento que se publica en la API lanza, en paralelo, los
/// comandos activados para él. Para que un hook que provoca su propio evento no entre en bucle, cada uno se lanza como mucho
/// <see cref="MaxRuns"/> veces cada <see cref="Window"/>; las demás se saltan y se anotan.
/// </summary>
public sealed class HookService
{
    public const int MaxRuns = 10;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private readonly HookRunner _runner;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _recent = new(StringComparer.Ordinal);
    private HookConfig _config = HookConfig.Empty;

    public HookService(ApiEventHub events, HookRunner runner, Action<string> log, TimeProvider? time = null)
    {
        _runner = runner;
        _log = log;
        _time = time ?? TimeProvider.System;
        events.Published += OnEvent;
    }

    public HookConfig Config => Volatile.Read(ref _config);

    public HookRunner Runner => _runner;

    public void SetConfig(HookConfig config) => Volatile.Write(ref _config, config);

    /// <summary>Lanza un hook a mano (el botón Probar de la página «Eventos»), con un evento de ejemplo.</summary>
    public Task<HookResult> Test(EventHook hook, ApiEvent sample) => _runner.Run(hook.Key, "hook: " + hook.Event, hook.Command, sample);

    private void OnEvent(ApiEvent e)
    {
        foreach (var hook in Config.For(e.Name))
        {
            if (!Allowed(hook.Key))
            {
                _log($"Hook {hook.Event}: se salta {hook.Command.Program}, se ha lanzado {MaxRuns} veces en {Window.TotalSeconds:0} s");
                continue;
            }
            if (e.Name == ApiEventNames.MyMouseStopping)
            {
                // MyMouse se cierra justo después: se lanza ya, en este hilo, para que dé tiempo. El proceso sigue solo.
                try
                {
                    _ = _runner.Run(hook.Key, "hook: " + hook.Event, hook.Command, e);
                }
                catch (Exception)
                {
                    // Ya anotado por HookRunner.
                }
                continue;
            }
            // Lanzar un proceso tarda: no se hace en el hilo que publica el evento (puede ser el de la interfaz).
            _ = Task.Run(async () =>
            {
                try
                {
                    await _runner.Run(hook.Key, "hook: " + hook.Event, hook.Command, e).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Ya anotado por HookRunner.
                }
            });
        }
    }

    private bool Allowed(string key)
    {
        var now = _time.GetUtcNow();
        var queue = _recent.GetOrAdd(key, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window) queue.Dequeue();
            if (queue.Count >= MaxRuns) return false;
            queue.Enqueue(now);
            return true;
        }
    }
}
