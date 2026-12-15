using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

// «Hola», el plugin de ejemplo de MyMouse (docs/spec-v8-plugins-aiverse.md §7). Es el servicio del plugin: MyMouse lo arranca con
// --port y --token, y él se conecta a la API por WebSocket (JSON-RPC 2.0, api/README.md). Pone una tarjeta en la caja de
// herramientas con un contador y la mantiene al día con lo que le llega: la acción «contar», los botones de la tarjeta, los de su
// página (ui/index.html, que habla con él por window.mymouse) y los mensajes de «mymouse send hola …». No usa ningún SDK: cualquier
// lenguaje con WebSocket y JSON puede hacer lo mismo.

var port = Arg("--port") ?? Environment.GetEnvironmentVariable("MYMOUSE_PORT");
var token = Arg("--token") ?? Environment.GetEnvironmentVariable("MYMOUSE_TOKEN");
if (port is null || token is null)
{
    Console.Error.WriteLine("Hola es un plugin de MyMouse: lo arranca MyMouse con --port y --token.");
    return 2;
}
var spanish = (Environment.GetEnvironmentVariable("MYMOUSE_LANG") ?? "es").StartsWith("es", StringComparison.Ordinal);

using var socket = new ClientWebSocket();
await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), CancellationToken.None);

var nextId = 0;
var count = 0;
var pending = new ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>>();

// Lo que llega de MyMouse se lee en un bucle aparte: las respuestas despiertan a quien las espera y las notificaciones se atienden.
var reader = Task.Run(async () =>
{
    while (await ReceiveAsync() is { } message)
    {
        if (message["id"] is JsonValue idValue && idValue.TryGetValue<int>(out var id) && pending.TryRemove(id, out var waiter))
        {
            if (message["error"] is { } error) waiter.SetException(new InvalidOperationException(error.ToJsonString()));
            else waiter.SetResult(message["result"]);
            continue;
        }
        var method = (string?)message["method"];
        var action = method == "plugin.action" ? (string?)message["params"]?["id"] : null;
        // Lo que manda la página con mymouse.send(topic, data) llega como page.event {page, topic, data}.
        var pageTopic = method == "page.event" ? (string?)message["params"]?["topic"] : null;
        switch (method)
        {
            case "plugin.action" when action is "contar" or "plus":
            case "page.event" when pageTopic is "plus":
                count++;
                await CountChangedAsync();
                break;
            case "plugin.action" when action is "reset":
            case "page.event" when pageTopic is "reset":
                count = 0;
                await CountChangedAsync();
                break;
            case "page.event" when pageTopic is "ready":
                // La página acaba de cargar: se le manda la cuenta.
                await PostCountAsync();
                break;
            case "plugin.open":
                // Solo llega si el plugin no tuviera página panel: con ella, la bandeja abre la página.
                await SendCallAsync("notify.show", new JsonObject
                {
                    ["title"] = "Hola",
                    ["text"] = spanish ? $"Llevas {count}." : $"You are at {count}.",
                });
                break;
            case "plugin.message":
                var from = (string?)message["params"]?["from"];
                var topic = (string?)message["params"]?["topic"];
                await SendCallAsync("notify.show", new JsonObject { ["title"] = "Hola", ["text"] = $"{from}: {topic}" });
                break;
            case "lang.changed":
                spanish = ((string?)message["params"]?["lang"] ?? "es").StartsWith("es", StringComparison.Ordinal);
                await ShowCardAsync();
                break;
            case "plugin.stop":
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                return;
        }
    }
});

await CallAsync("initialize", new JsonObject
{
    ["api"] = 1,
    ["client"] = new JsonObject { ["name"] = "hola", ["version"] = "1.0.0" },
    ["permissions"] = new JsonArray("notify", "toolbox", "pages"),
    ["token"] = token,
});
await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "initialized" });
await ShowCardAsync();
await reader;
return 0;

// La cuenta cambió: la tarjeta y las páginas abiertas.
async Task CountChangedAsync()
{
    await ShowCardAsync();
    await PostCountAsync();
}

// A las páginas abiertas del plugin, que lo reciben con mymouse.on("count", …). Si no hay ninguna, no pasa nada.
Task PostCountAsync() => SendCallAsync("page.post", new JsonObject { ["topic"] = "count", ["data"] = count });

// Desde el bucle de lectura no se espera la respuesta (la leería el propio bucle): se manda y ya. Si fallara, MyMouse lo anota en el
// registro del plugin (Plugins… → Ver registro).
Task ShowCardAsync() => SendCallAsync("toolbox.setCard", new JsonObject
{
    ["text"] = spanish ? $"¡Hola! Llevas {count}." : $"Hello! You are at {count}.",
    ["buttons"] = new JsonArray(
        new JsonObject { ["id"] = "plus", ["text"] = "+1" },
        new JsonObject { ["id"] = "reset", ["text"] = spanish ? "A cero" : "Reset" }),
});

// Una llamada que espera su respuesta. Solo fuera del bucle de lectura.
async Task<JsonNode?> CallAsync(string method, JsonObject parameters)
{
    var id = Interlocked.Increment(ref nextId);
    var waiter = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
    pending[id] = waiter;
    await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
    return await waiter.Task;
}

// Una llamada sin esperar la respuesta: cuando llegue, nadie la está esperando y el bucle la ignora.
Task SendCallAsync(string method, JsonObject parameters) =>
    SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref nextId), ["method"] = method, ["params"] = parameters });

async Task SendAsync(JsonObject message)
{
    var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
    await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
}

async Task<JsonObject?> ReceiveAsync()
{
    var buffer = new byte[64 * 1024];
    using var text = new MemoryStream();
    while (true)
    {
        WebSocketReceiveResult result;
        try
        {
            result = await socket.ReceiveAsync(buffer, CancellationToken.None);
        }
        catch (WebSocketException)
        {
            return null; // MyMouse se cerró
        }
        if (result.MessageType == WebSocketMessageType.Close) return null;
        text.Write(buffer, 0, result.Count);
        if (!result.EndOfMessage) continue;
        try
        {
            return JsonNode.Parse(text.ToArray()) as JsonObject ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}

string? Arg(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
