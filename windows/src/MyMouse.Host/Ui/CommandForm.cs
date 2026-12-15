using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MyMouse.HostCore.Hooks;

namespace MyMouse.Host.Ui;

/// <summary>
/// El formulario de un comando (docs/spec-v8-plugins-aiverse.md §5): la línea de órdenes, la carpeta de trabajo y el tiempo máximo.
/// Lo usan «Ejecutar comando» en el editor de acciones y los hooks de la página «Eventos».
/// </summary>
internal sealed class CommandForm : StackPanel
{
    private readonly Window _owner;
    private readonly TextBox _line = Theme.Input();
    private readonly TextBox _folder = Theme.Input();
    private readonly TextBox _timeout = Theme.Input(HookCommand.DefaultTimeoutSeconds.ToString(CultureInfo.InvariantCulture));

    public CommandForm(Window owner, string hint)
    {
        _owner = owner;
        Children.Add(Wrap(Theme.Label(hint, 12, Theme.Dim)));

        var pickProgram = Theme.FlatButton(Loc.T("ae_choose_program"));
        pickProgram.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("cf_program_filter"), Title = Loc.T("ae_choose_program_title") };
            if (dialog.ShowDialog(_owner) != true) return;
            // El programa elegido sustituye al primero y se quedan los argumentos que hubiera.
            var args = CommandLine.Split(_line.Text).Skip(1);
            _line.Text = CommandLine.Join([dialog.FileName, .. args]);
        };
        Children.Add(Row(_line, pickProgram, 4));

        Children.Add(Wrap(Theme.Label(Loc.T("cf_folder"), 12, Theme.Dim), 12));
        var pickFolder = Theme.FlatButton(Loc.T("cf_choose_folder"));
        pickFolder.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("cf_folder") };
            if (dialog.ShowDialog(_owner) == true) _folder.Text = dialog.FolderName;
        };
        Children.Add(Row(_folder, pickFolder, 4));

        Children.Add(Wrap(Theme.Label(Loc.T("cf_timeout"), 12, Theme.Dim), 12));
        _timeout.Width = 80;
        _timeout.HorizontalAlignment = HorizontalAlignment.Left;
        _timeout.Margin = new Thickness(0, 4, 0, 0);
        Children.Add(_timeout);

        _line.TextChanged += (_, _) => Changed?.Invoke();
        _folder.TextChanged += (_, _) => Changed?.Invoke();
        _timeout.TextChanged += (_, _) => Changed?.Invoke();
    }

    public event Action? Changed;

    public void Set(HookCommand? command)
    {
        _line.Text = command?.Text ?? "";
        _folder.Text = command?.WorkingDirectory ?? "";
        _timeout.Text = (command?.TimeoutSeconds ?? HookCommand.DefaultTimeoutSeconds).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>El comando del formulario. Lanza <see cref="FormatException"/> con un texto para el usuario si falta algo.</summary>
    public HookCommand Get()
    {
        var timeout = HookCommand.DefaultTimeoutSeconds;
        if (!string.IsNullOrWhiteSpace(_timeout.Text) && !int.TryParse(_timeout.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out timeout))
            throw new FormatException(MyMouse.HostCore.CoreLoc.F("hook_err_timeout", HookCommand.MaxTimeoutSeconds));
        return HookCommand.Create(CommandLine.Split(_line.Text), _folder.Text, timeout);
    }

    public new bool Focus() => _line.Focus();

    private static DockPanel Row(TextBox box, Button button, double top)
    {
        var row = new DockPanel { Margin = new Thickness(0, top, 0, 0) };
        button.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(box);
        return row;
    }

    private static TextBlock Wrap(TextBlock t, double top = 0)
    {
        t.Margin = new Thickness(0, top, 0, 0);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        return t;
    }
}
