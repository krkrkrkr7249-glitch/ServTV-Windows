using System.Windows;
using LibVLCSharp.Shared;

namespace ServTV;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Core.Initialize();
        }
        catch
        {
            // LibVLC will retry initialization when the player opens
        }
    }
}
