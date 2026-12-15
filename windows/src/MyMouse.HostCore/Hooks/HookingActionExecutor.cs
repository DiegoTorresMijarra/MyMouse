using System.Text.Json.Nodes;
using MyMouse.Api;
using MyMouse.HostCore.Gestures;

namespace MyMouse.HostCore.Hooks;

/// <summary>
/// Ejecuta «Ejecutar comando» con <see cref="HookRunner"/> y pasa el resto de acciones al ejecutor de Windows. Sin evento que la
/// dispare (el botón Probar del editor), el comando recibe un <c>action.ran</c> de prueba.
/// </summary>
public sealed class HookingActionExecutor(IActionExecutor inner, HookRunner hooks) : IActionExecutor
{
    public void Execute(GestureAction action) => Execute(action, TestEvent());

    public void Execute(GestureAction action, ApiEvent trigger)
    {
        if (action is CommandAction c)
        {
            // Arranca aquí (si no arranca, la forma sale como error) y termina en segundo plano: los hooks solo avisan.
            _ = hooks.Run("action|" + c.Command.Text, "hook: " + trigger.Name, c.Command, trigger);
            return;
        }
        inner.Execute(action, trigger);
    }

    public static ApiEvent TestEvent() =>
        ApiEvent.Create(ApiEventNames.ActionRan, new JsonObject { ["id"] = "test", ["by"] = "MyMouse" });
}
