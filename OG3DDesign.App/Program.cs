using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using OG3DDesign.Core;
using System;
using System.Threading;

[assembly: AvaloniaTestApplication(typeof(OG3DDesign.App.TestAppBuilder))]

namespace OG3DDesign.App;

internal static class Program
{
    // carpeta de campo a cargar al abrir (prueba automatizada) y ruta de captura
    public static string AutoLoadFolder = "";
    public static string ScreenshotPath = "";

    // traza de diagnóstico a un fichero temporal; nunca debe romper la app
    public static void Log(string m)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "og3ddesign.log"),
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + m + "\n");
        }
        catch { /* sin permisos de log: la app continúa */ }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        foreach (var a in args)
        {
            if (a.StartsWith("--screenshot=")) ScreenshotPath = a[13..];
            else if (Directory.Exists(a)) AutoLoadFolder = a;
        }
        Log("Main: iniciando app\n");
        I18n.Load(); // idioma guardado o autodetectado del sistema (fase 1.5)
        Units.Load(); // sistema de unidades guardado (fase 9: métrico/imperial)

        if (ScreenshotPath.Length > 0)
        {
            // prueba automatizada sin display: sesión headless oficial de Avalonia
            var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(Program).Assembly);
            session.Dispatch(async () =>
            {
                MainWindow.Log("headless: creando ventana");
                var w = new MainWindow();
                w.Show();
                await Task.Delay(300);
                await w.LoadAndScreenshotAsync(Program.AutoLoadFolder, Program.ScreenshotPath);
                return 0;
            }, CancellationToken.None).Wait();
            Log("Main: sesión headless terminada\n");
        }
        else
        {
            BuildAvaloniaApp()
                .AfterSetup(b => Log("Main: after setup (plataforma lista)\n"))
                .StartWithClassicDesktopLifetime(args);
        }
        Log("Main: lifetime terminado\n");
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

// builder que usa la sesión headless de prueba (mismo layout que la app real)
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
