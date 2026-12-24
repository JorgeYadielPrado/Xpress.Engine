using System.Diagnostics;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Shared;

/// <summary>Cuándo acaba el proceso: con quien lo arrancó, y siempre.</summary>
internal static class ProcessLife
{
    /// <summary>Lo que se deja al cierre ordenado.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(20);

    /// <summary>Si la app que lo arrancó muere de golpe, se cierra: si no, el puerto se queda ocupado.</summary>
    public static void StopWithParent(this WebApplication app, int id)
    {
        try
        {
            var parent = Process.GetProcessById(id);
            parent.EnableRaisingEvents = true;
            parent.Exited += (_, _) => app.Lifetime.StopApplication();
            if (parent.HasExited)
            {
                app.Lifetime.StopApplication();
            }
        }
        catch (ArgumentException) { app.Lifetime.StopApplication(); }   // ya no estaba
    }

    /// <summary>
    /// Pedido el cierre, el proceso sale: si algo no suelta (un celular colgado), sale igual. Uno que se queda vivo tiene cogidos el puerto y el
    /// dispositivo.
    /// </summary>
    public static void ExitForSure(this WebApplication app) => app.Lifetime.ApplicationStopping.Register(() =>
        new Thread(() =>
        {
            Thread.Sleep(_patience);
            Console.Error.WriteLine(app.Services.GetRequiredService<ServerTexts>().Text("ConsoleStopTimeout"));
            Environment.Exit(0);
        })
        { IsBackground = true, Name = "safe shutdown" }.Start());
}
