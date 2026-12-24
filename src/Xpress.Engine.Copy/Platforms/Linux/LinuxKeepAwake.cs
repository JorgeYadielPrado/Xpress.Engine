using System.ComponentModel;
using System.Diagnostics;

namespace Xpress.Engine.Copy.Platforms.Linux;

/// <summary>
/// Linux: <c>systemd-inhibit</c>, si está. Vale mientras viva el programa que lanza: un <c>cat</c> que espera a que le cierren la entrada,
/// así que también acaba si el motor se cae.
/// </summary>
internal sealed class LinuxKeepAwake : IDisposable
{
    private readonly Process _holding;

    private LinuxKeepAwake(Process holding) => _holding = holding;

    public static LinuxKeepAwake? Start(string reason)
    {
        try
        {
            var start = new ProcessStartInfo("systemd-inhibit", ["--what=idle:sleep", "--mode=block", "--who=Xpress", "--why=" + reason, "cat"])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            return Process.Start(start) is { } holding ? new LinuxKeepAwake(holding) : null;
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            return null;   // no está instalado: se copia igual
        }
    }

    public void Dispose()
    {
        try
        {
            _holding.StandardInput.Close();
        }
        catch (IOException)
        {
            return;   // ya había acabado
        }
        finally
        {
            _holding.Dispose();
        }
    }
}
