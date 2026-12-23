using MyMouse.HostCore.Plugins;
using WinForms = System.Windows.Forms;

namespace MyMouse.Host.Ui;

/// <summary>
/// Los iconos propios de los plugins en la bandeja (docs/spec-v8-plugins-aiverse.md §8): uno por plugin activado con <c>tray: true</c> y
/// una página <c>tray</c>. El clic izquierdo abre o cierra esa página junto a la barra de tareas; el derecho, un menú para abrir el plugin.
/// </summary>
internal sealed class PluginTrayIcons(PluginManager plugins, Action<string> toggle, Action<string, string> open) : IDisposable
{
    private sealed record Shown(WinForms.NotifyIcon Icon, WinForms.ToolStripItem OpenItem)
    {
        /// <summary>Con qué se dibujó, para no rehacerlo si no cambia.</summary>
        public (string? Path, DateTime Written, int Badge)? Drawn { get; set; }
    }

    private readonly Dictionary<string, Shown> _shown = [];

    /// <summary>Los pone al día con los plugins. Devuelve si ha aparecido alguno.</summary>
    public bool Update()
    {
        var wanted = plugins.TrayIcons;
        var added = false;
        foreach (var id in _shown.Keys.Except(wanted.Select(w => w.Id)).ToList())
        {
            Remove(_shown[id]);
            _shown.Remove(id);
        }
        foreach (var item in wanted)
        {
            if (!_shown.TryGetValue(item.Id, out var shown))
            {
                var id = item.Id;
                var menu = new WinForms.ContextMenuStrip();
                var openItem = menu.Items.Add("", null, (_, _) => open(id, plugins.TrayIcons.FirstOrDefault(t => t.Id == id)?.Name ?? id));
                var icon = new WinForms.NotifyIcon { ContextMenuStrip = menu };
                icon.MouseClick += (_, e) =>
                {
                    if (e.Button == WinForms.MouseButtons.Left) toggle(id);
                };
                _shown[id] = shown = new Shown(icon, openItem);
                added = true;
            }
            shown.OpenItem.Text = Loc.F("pg_open", item.Name);
            var text = item.Card is null ? item.Name : $"{item.Name}: {item.Card}";
            shown.Icon.Text = text.Length > 120 ? text[..120] : text; // admite 127
            var drawn = (item.IconPath, item.IconPath is null ? default : File.GetLastWriteTimeUtc(item.IconPath), item.Badge);
            if (shown.Drawn != drawn)
            {
                var old = shown.Icon.Icon;
                shown.Icon.Icon = TrayIcons.ForPlugin(item.IconPath, item.Badge);
                shown.Drawn = drawn;
                old?.Dispose();
            }
            shown.Icon.Visible = true;
        }
        return added;
    }

    private static void Remove(Shown shown)
    {
        shown.Icon.Visible = false;
        shown.Icon.ContextMenuStrip?.Dispose();
        var icon = shown.Icon.Icon;
        shown.Icon.Dispose();
        icon?.Dispose();
    }

    public void Dispose()
    {
        foreach (var shown in _shown.Values) Remove(shown);
        _shown.Clear();
    }
}
