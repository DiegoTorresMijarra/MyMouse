using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace MyMouse.Api;

/// <summary>Los eventos (docs/spec-v8-plugins-aiverse.md §3.3): los mismos para <c>events.subscribe</c> y para los hooks.</summary>
public static class ApiEventNames
{
    public const string PhoneConnected = "phone.connected";
    public const string PhoneDisconnected = "phone.disconnected";
    public const string ModeChanged = "mode.changed";
    public const string ShapeRecognized = "shape.recognized";
    public const string GestureTriggered = "gesture.triggered";
    public const string PanelPressed = "panel.pressed";
    public const string ActionRan = "action.ran";
    public const string ThemeChanged = "theme.changed";
    public const string LangChanged = "lang.changed";
    public const string MyMouseStarted = "mymouse.started";
    public const string MyMouseStopping = "mymouse.stopping";

    /// <summary>Cada evento con el permiso que hace falta para recibirlo (null: ninguno).</summary>
    public static readonly IReadOnlyDictionary<string, string?> All = new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        [PhoneConnected] = null,
        [PhoneDisconnected] = null,
        [ModeChanged] = null,
        [ShapeRecognized] = ApiPermissions.Events,
        [GestureTriggered] = ApiPermissions.Events,
        [PanelPressed] = ApiPermissions.Events,
        [ActionRan] = ApiPermissions.Events,
        [ThemeChanged] = null,
        [LangChanged] = null,
        [MyMouseStarted] = null,
        [MyMouseStopping] = null,
    };
}

/// <summary>Un evento: <c>{event, time, data}</c>. <see cref="Time"/> en milisegundos desde 1970 (UTC).</summary>
public sealed record ApiEvent(string Name, long Time, JsonObject Data)
{
    public static ApiEvent Create(string name, JsonObject? data = null, TimeProvider? time = null) =>
        new(name, (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds(), data ?? []);

    /// <summary>El objeto que va en <c>params</c> de la notificación <c>event</c> y en la entrada de los hooks.</summary>
    public JsonObject ToJson() => new()
    {
        ["event"] = Name,
        ["time"] = Time,
        ["data"] = Data.DeepClone(),
    };
}

/// <summary>
/// Reparte los eventos a los suscriptores. Cada suscriptor tiene una cola de <see cref="ApiProtocol.EventQueueCapacity"/>: si se
/// llena porque no lee, se le cierra la suscripción y se le avisa con <c>events.lost</c>, como en herdr.
/// </summary>
public sealed class ApiEventHub
{
    private readonly ConcurrentDictionary<EventSubscription, byte> _subscriptions = new();

    /// <summary>Se publicó un evento (para los hooks y el log).</summary>
    public event Action<ApiEvent>? Published;

    public EventSubscription Subscribe(int capacity = ApiProtocol.EventQueueCapacity)
    {
        var s = new EventSubscription(this, capacity);
        _subscriptions[s] = 0;
        return s;
    }

    public void Publish(ApiEvent e)
    {
        foreach (var s in _subscriptions.Keys) s.Offer(e);
        Published?.Invoke(e);
    }

    internal void Remove(EventSubscription s) => _subscriptions.TryRemove(s, out _);
}

/// <summary>Una suscripción: los eventos elegidos, en orden. <see cref="Lost"/> si se cerró por no leer a tiempo.</summary>
public sealed class EventSubscription : IDisposable
{
    private readonly ApiEventHub _hub;
    private readonly Channel<ApiEvent> _queue;
    private readonly ConcurrentDictionary<string, byte> _names = new(StringComparer.Ordinal);

    internal EventSubscription(ApiEventHub hub, int capacity)
    {
        _hub = hub;
        _queue = Channel.CreateBounded<ApiEvent>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // con TryWrite, "lleno" se detecta en lugar de perder eventos en silencio
            SingleReader = true,
        });
    }

    public bool Lost { get; private set; }

    public IReadOnlyCollection<string> Names => [.. _names.Keys.Order(StringComparer.Ordinal)];

    public void Add(IEnumerable<string> names)
    {
        foreach (var n in names) _names[n] = 0;
    }

    public void Remove(IEnumerable<string> names)
    {
        foreach (var n in names) _names.TryRemove(n, out _);
    }

    public ChannelReader<ApiEvent> Reader => _queue.Reader;

    internal void Offer(ApiEvent e)
    {
        if (Lost || !_names.ContainsKey(e.Name)) return;
        if (_queue.Writer.TryWrite(e)) return;
        Lost = true;
        _queue.Writer.TryComplete();
        _hub.Remove(this);
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _hub.Remove(this);
    }
}
