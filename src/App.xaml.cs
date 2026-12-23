using System.Diagnostics;
using System.Windows;
namespace PunteriaPro;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        // --capturas <carpeta>: dibuja cada pantalla fuera de la vista, para revisar el diseño sin molestar.
        var shots = e.Args is ["--capturas", var dir] ? dir : null;
        new MainWindow(shots).Show();
    }
}
