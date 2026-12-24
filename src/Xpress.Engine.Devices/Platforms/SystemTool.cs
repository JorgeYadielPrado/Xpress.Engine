using System.Diagnostics;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>Cómo acabó un programa del sistema.</summary>
internal sealed record ToolAnswer(bool Ok, bool TimedOut, string Output, string Error)
{
    public static ToolAnswer Late { get; } = new(false, true, "", "");
}

/// <summary>Los programas del sistema a los que se pregunta (<c>diskutil</c>, <c>mount</c>, <c>udisksctl</c>), siempre con plazo: uno colgado se quita.</summary>
internal static class SystemTool
{
    /// <exception cref="System.ComponentModel.Win32Exception">Ese programa no está.</exception>
    public static ToolAnswer Run(string path, TimeSpan limit, params string[] arguments)
    {
        var until = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(path, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false },
        };
        process.Start();
        // Se leen a la vez que corre: si se llenara la tubería, no acabaría nunca.
        var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        if (process.WaitForExit(limit) && Task.WaitAll([output, error], Math.Max(1, (int)(until - Environment.TickCount64))))
        {
            return new(process.ExitCode == 0, false, output.Result, error.Result);
        }

        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return ToolAnswer.Late; }   // ya acabó, o no se deja
        return ToolAnswer.Late;
    }
}
