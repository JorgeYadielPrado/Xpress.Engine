using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Xpress.Engine.Convert.Platforms.Windows;

namespace Xpress.Engine.Convert.Tools;

/// <summary>Los de verdad. Uno que se cuelga no cuelga a nadie: si deja de avanzar y de gastar procesador, se cierra.</summary>
internal sealed class ProcessTools(ConvertOptions options) : ITools
{
    private static readonly TimeSpan _lookEvery = TimeSpan.FromSeconds(1);

    /// <summary>Lo que tarda el sistema en quitar un proceso cerrado a la fuerza. Uno atrapado en un disco colgado no se va, y no se le espera más.</summary>
    private static readonly TimeSpan _toDie = TimeSpan.FromSeconds(10);

    public bool AreThere => Find(Tool.Ffmpeg) is not null && Find(Tool.Ffprobe) is not null;

    private string? Find(Tool tool) => ToolFinder.Find(tool, options.ToolsFolder);

    public async Task<ToolResult> RunAsync(ToolCommand command, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        using var process = Start(command);
        command.Brake?.Attach(process.Id);
        try
        {
            var signs = new LifeSigns(process, options);
            var errors = new LastLines();
            var output = new MemoryStream();
            var reading = Task.WhenAll(
                command.OnLine is { } onLine
                    ? ReadLinesAsync(process.StandardOutput, line => { signs.Seen(); onLine(line); })
                    : process.StandardOutput.BaseStream.CopyToAsync(output, CancellationToken.None),
                ReadLinesAsync(process.StandardError, errors.Add));
            var ended = Task.WhenAll(reading, process.WaitForExitAsync(CancellationToken.None));

            while (await Task.WhenAny(ended, Task.Delay(_lookEvery, options.Time, cancel)).ConfigureAwait(false) != ended)
            {
                // Parado a propósito no está atascado.
                if (command.Brake?.IsOn == true)
                {
                    signs.Seen();
                }

                if (!cancel.IsCancellationRequested && !signs.IsStalled())
                {
                    continue;
                }

                await KillAsync(process, ended).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                return new ToolResult(-1, [], errors.Text, IsStalled: true);
            }

            await ended.ConfigureAwait(false);
            return new ToolResult(process.ExitCode, output.ToArray(), errors.Text);
        }
        finally
        {
            command.Brake?.Attach(null);
        }
    }

    private Process Start(ToolCommand command)
    {
        var start = new ProcessStartInfo(Find(command.Tool) ?? throw new FileNotFoundException())
        {
            WorkingDirectory = command.Folder ?? "",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in command.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start)!;
        DieTogether(process);
        if (CanWait(command.Tool))
        {
            StepAside(process);
        }

        return process;
    }

    /// <summary>Si matan al motor, que no siga solo. En los demás sistemas se cierra al no tener a quién contarle cómo va.</summary>
    private static void DieTogether(Process process)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                WindowsFamily.Add(process);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }   // ya acabó
    }

    /// <summary>Convertir puede esperar. Mirar un fichero, no: es un momento y hay alguien delante; detrás de una conversión se quedaría sin turno.</summary>
    internal static bool CanWait(Tool tool) => tool == Tool.Ffmpeg;

    /// <summary>La más baja: usa lo que sobre, y no se lo quita a quien está copiando ni a lo demás del equipo.</summary>
    private static void StepAside(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.Idle;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }   // ya acabó, o el sistema no deja: va con la normal
    }

    private static async Task KillAsync(Process process, Task ended)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }   // acabó justo antes
        await Task.WhenAny(ended, Task.Delay(_toDie)).ConfigureAwait(false);
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            onLine(line);
        }
    }
}
