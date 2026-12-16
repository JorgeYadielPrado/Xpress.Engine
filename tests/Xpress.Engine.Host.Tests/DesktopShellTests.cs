using Xpress.Engine.Host.Services;

namespace Xpress.Engine.Host.Tests;

/// <summary>Cómo se pide al Explorador de Windows que señale un fichero (sin abrir nada de verdad).</summary>
public sealed class DesktopShellTests
{
    [Fact]
    public void Windows_explorer_gets_the_path_quoted_after_select_even_with_spaces()
    {
        // Lo que pasó: la carpeta de datos «Xpress Engine» tiene un espacio y el Explorador abría Documentos.
        var path = @"C:\Users\Ana\AppData\Local\Xpress Engine\registro\2026-12-16.log";

        Assert.Equal(@"/select,""C:\Users\Ana\AppData\Local\Xpress Engine\registro\2026-12-16.log""", DesktopShell.WindowsSelect(path));
    }
}
