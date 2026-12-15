using System.Text.Json.Nodes;
using MyMouse.Api;

namespace MyMouse.TestClient;

/// <summary>
/// Una app externa de prueba para la API de MyMouse (docs/spec-v8-plugins-aiverse.md §13, v8.0): se conecta por la tubería del
/// usuario, pide permisos (la primera vez MyMouse pregunta), enseña el estado, lista las acciones, lanza una y escucha eventos 60 s.
/// Uso: MyMouse.TestClient api [id de acción]
/// </summary>
internal static class ApiDemo
{
    private static int _nextId;

    public static async Task<int> RunAsync(string[] args)
    {
        var name = ApiPipe.ClientName();
        Console.WriteLine($"Conectando a la tubería {name}…");
        LineChannel channel;
        try
        {
            channel = new LineChannel(await ApiPipe.ConnectAsync(name, TimeSpan.FromSeconds(3)));
        }
        catch (TimeoutException)
        {
            Console.WriteLine("MyMouse no está abierta (o es anterior a la v8).");
            return 1;
        }

        await using (channel)
        {
            Console.WriteLine("Pidiendo permisos: notify, actions, events. Si es la primera vez, MyMouse te preguntará.");
            var init = await CallAsync(channel, "initialize", new JsonObject
            {
                ["api"] = ApiProtocol.Version,
                ["client"] = new JsonObject { ["name"] = "MyMouse TestClient", ["version"] = "1.0" },
                ["permissions"] = new JsonArray("notify", "actions", "events"),
            });
            if (init is null) return 1;
            Console.WriteLine($"Concedidos: {init["granted"]?.ToJsonString()} · MyMouse {init["mymouse"]?["version"]} · idioma {init["lang"]}");
            await channel.SendAsync(RpcCodec.Notification("initialized", null));

            Console.WriteLine($"Estado: {(await CallAsync(channel, "status.get", null))?.ToJsonString()}");
            await CallAsync(channel, "notify.show", new JsonObject { ["title"] = "TestClient", ["text"] = "Hola desde la API" });

            var list = await CallAsync(channel, "action.list", null);
            var actions = list?["actions"]?.AsArray() ?? [];
            Console.WriteLine($"Acciones ({actions.Count}):");
            foreach (var a in actions) Console.WriteLine($"  {a!["id"],-20} {a["name"]}");

            var id = args.FirstOrDefault();
            if (id is not null)
            {
                var ran = await CallAsync(channel, "action.run", new JsonObject { ["id"] = id });
                if (ran is not null) Console.WriteLine($"Lanzada: {id}");
            }

            var all = new JsonArray([.. ApiEventNames.All.Keys.Select(e => (JsonNode)e)]);
            await CallAsync(channel, "events.subscribe", new JsonObject { ["events"] = all });
            Console.WriteLine("Escuchando eventos 60 s (dibuja una forma, pulsa un botón del panel, conecta o desconecta el móvil)…");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                while (await channel.ReceiveAsync(timeout.Token) is { } line)
                {
                    var message = JsonNode.Parse(line);
                    if ((string?)message?["method"] == "event") Console.WriteLine($"  evento: {message!["params"]!.ToJsonString()}");
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
        return 0;
    }

    /// <summary>Llama a un método y espera su respuesta (los eventos que lleguen antes se enseñan). Null si da error.</summary>
    private static async Task<JsonNode?> CallAsync(LineChannel channel, string method, JsonNode? parameters)
    {
        var id = ++_nextId;
        await channel.SendAsync(RpcCodec.Request(id, method, parameters));
        while (await channel.ReceiveAsync() is { } line)
        {
            var reply = JsonNode.Parse(line);
            if ((int?)reply?["id"] != id)
            {
                if ((string?)reply?["method"] == "event") Console.WriteLine($"  evento: {reply!["params"]!.ToJsonString()}");
                continue;
            }
            if (reply!["error"] is { } error)
            {
                Console.WriteLine($"{method}: error {error["code"]} {error["data"]?["code"]} — {error["message"]}");
                return null;
            }
            return reply["result"];
        }
        Console.WriteLine("MyMouse cerró la conexión.");
        return null;
    }
}
