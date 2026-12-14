using System.Diagnostics;

namespace Xpress.Engine.Server;

/// <summary>Si la app que nos lanzó ya no existe (se cerró de golpe), el servidor se cierra: no deja el puerto ocupado.</summary>
public static class ParentWatch
{
    public static void WatchParent(this WebApplication app, int parentId)
    {
        var stopping = app.Lifetime.ApplicationStopping;
        _ = Task.Run(async () =>
        {
            while (!stopping.IsCancellationRequested)
            {
                await Task.Delay(1000);
                if (!IsAlive(parentId)) { app.Lifetime.StopApplication(); return; }
            }
        });
    }

    /// <summary>Lo que se deja al cierre ordenado antes de salir igual.</summary>
    internal static readonly TimeSpan StopDeadline = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Al pedir el cierre, el proceso sale seguro: si el cierre ordenado no acaba en
    /// <see cref="StopDeadline"/> (un dispositivo que no suelta una operación, un teléfono colgado),
    /// sale igual. Un servidor que se queda vivo tiene cogidos el puerto y el teléfono, y no deja
    /// borrar lo que tenía abierto.
    /// </summary>
    public static void ExitForSureOnStop(this WebApplication app)
    {
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            var deadline = new Thread(() =>
            {
                Thread.Sleep(StopDeadline);
                Console.Error.WriteLine("xpress-engine-server: el cierre no terminó a tiempo; se sale igual.");
                Environment.Exit(0);
            }) { IsBackground = true, Name = "cierre seguro" };
            deadline.Start();
        });
    }

    private static bool IsAlive(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            // Ya no hay ningún proceso con ese id.
            return false;
        }
    }
}
