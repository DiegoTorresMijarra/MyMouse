using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.Protocol;

namespace MyMouse.HostCore.Api;

/// <summary>
/// Los eventos que nacen de una forma o de un botón del panel, iguales para la API (<c>events.subscribe</c>) y para «Ejecutar comando»
/// (docs/spec-v8-plugins-aiverse.md §3.3 y §5: el mismo JSON).
/// </summary>
public static class ApiEventData
{
    public static ApiEvent Shape(string name, GestureStatus status, GestureBinding? binding, TimeProvider? time = null)
    {
        var data = new JsonObject { ["shape"] = name, ["status"] = StatusText(status) };
        if (binding is not null)
        {
            data["action"] = MyMouseApiBackend.ShapePrefix + name;
            data["help"] = binding.HelpText;
        }
        return ApiEvent.Create(ApiEventNames.ShapeRecognized, data, time);
    }

    public static ApiEvent Panel(byte id, string label, GestureStatus status, TimeProvider? time = null) =>
        ApiEvent.Create(ApiEventNames.PanelPressed,
            new JsonObject { ["id"] = MyMouseApiBackend.PanelPrefix + id, ["label"] = label, ["status"] = StatusText(status) }, time);

    public static string StatusText(GestureStatus s) => s switch
    {
        GestureStatus.Executed => "executed",
        GestureStatus.Unassigned => "unassigned",
        _ => "error",
    };
}
