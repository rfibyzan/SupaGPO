using Avalonia;
using SupaGPO.Presentation.Services;
using SupaGPO.Core.Diagnostics;
using SupaGPO.Core.Process;

namespace SupaGPO.Presentation;

class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // A second copy (a double-click on the exe) would drive the same Roblox twice: show the first one instead.
        using var instance = SingleInstance.TryAcquire("SupaGPO");
        if (instance is null)
        {
            FileLog.Line("[SupaGPO] Already running in this Windows session: showing that window instead.");
            SingleInstance.ShowRunningCopy();
            return;
        }
        try
        {
            FileLog.Line("[SupaGPO] Application start.");
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            FileLog.Error("Program.Main", ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
