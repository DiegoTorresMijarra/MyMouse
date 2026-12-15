using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Gestures;
using MyMouse.HostCore.Plugins;

namespace MyMouse.HostCore.Hooks;

/// <summary>
/// Ejecuta «Ejecutar comando» con <see cref="HookRunner"/>, las acciones de plugins con el gestor de plugins, y pasa el resto al
/// ejecutor de Windows. Sin evento que la dispare (el botón Probar del editor), el comando recibe un <c>action.ran</c> de prueba.
/// </summary>
public sealed class HookingActionExecutor(IActionExecutor inner, HookRunner hooks) : IActionExecutor
{
    /// <summary>Las acciones de los plugins. Se pone cuando existe el gestor de plugins.</summary>
    public IPluginActions? Plugins { get; set; }

    public void Execute(GestureAction action) => Execute(action, TestEvent());

    public void Execute(GestureAction action, ApiEvent trigger)
    {
        if (action is CommandAction c)
        {
            // Arranca aquí (si no arranca, la forma sale como error) y termina en segundo plano: los hooks solo avisan.
            _ = hooks.Run("action|" + c.Command.Text, "hook: " + trigger.Name, c.Command, trigger);
            return;
        }
        if (action is PluginAction p)
        {
            var plugins = Plugins ?? throw new InvalidOperationException("Los plugins aún no están cargados");
            try
            {
                plugins.RunAction(p.Plugin, p.Action, From(trigger), trigger);
            }
            catch (ApiException ex)
            {
                throw new InvalidOperationException(ex.Message, ex);
            }
            return;
        }
        inner.Execute(action, trigger);
    }

    /// <summary>De dónde viene, para <c>plugin.action {from}</c>: una forma, un botón del panel o el botón Probar.</summary>
    public static string From(ApiEvent trigger) => trigger.Name switch
    {
        ApiEventNames.ShapeRecognized => "shape",
        ApiEventNames.PanelPressed => "panel",
        _ => "test",
    };

    public static ApiEvent TestEvent() =>
        ApiEvent.Create(ApiEventNames.ActionRan, new JsonObject { ["id"] = "test", ["by"] = "MyMouse" });
}
