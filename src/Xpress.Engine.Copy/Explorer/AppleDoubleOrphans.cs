namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// macOS en discos FAT/exFAT: un nombre que empieza por un BOM (U+FEFF, frecuente en títulos de
/// música) se guarda con un «._nombre» al lado, y al listar el sistema da el nombre sin el BOM. Borrar
/// por el nombre listado borra el fichero o la carpeta, pero deja su «._» huérfano, que ya no se deja
/// borrar por ningún nombre: la carpeta que lo tiene no se puede quitar («no está vacía»). Se quita
/// recreando su fichero (o su carpeta) con el nombre real y borrándolo: el sistema se lleva el «._».
/// <para>En esos mismos discos, el sistema lista los nombres con los acentos descompuestos (NFD) y
/// borrar por ese nombre no hace nada, sin error; con el nombre compuesto (NFC) sí. Por eso todo
/// borrado va por <see cref="Real"/>.</para>
/// </summary>
internal static class AppleDoubleOrphans
{
    /// <summary>La ruta con la que borrar: compuesta (NFC) fuera de Windows. En APFS/HFS+ es la misma.</summary>
    public static string Real(string path) =>
        OperatingSystem.IsWindows() || path.IsNormalized(System.Text.NormalizationForm.FormC) ? path : path.Normalize(System.Text.NormalizationForm.FormC);

    /// <summary>
    /// Un intento de borrar un fichero, comprobando que ya no está (borrar uno que no está no da error).
    /// Fuera de Windows prueba su nombre compuesto, el listado y, si tiene el «._» de un nombre con BOM,
    /// ese nombre. Devuelve si ya no está; si estaba ocupado, lanza su error. No espera: justo después de
    /// copiar, el sistema (o Spotlight) puede no soltar un fichero unos segundos, y los reintentos con
    /// espera los hace quien borra, una vez para todo lo que quedó (ver <c>DeleteCore</c>).
    /// </summary>
    public static bool DeleteFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Delete(path);
            return !File.Exists(path);
        }
        IOException? last = null;
        foreach (var name in Names(path))
        {
            try
            {
                if ((File.GetAttributes(name) & FileAttributes.ReadOnly) != 0) File.SetAttributes(name, FileAttributes.Normal);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Por ese nombre no se llega: se prueba a borrar igual (y el siguiente nombre).
            }
            try { File.Delete(name); }
            catch (IOException e) { last = e; }   // ocupado: se prueba el siguiente nombre
            if (!File.Exists(path) && !File.Exists(Real(path))) return true;
        }
        if (last is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(last);
        return false;
    }

    /// <summary>Los nombres por los que se intenta borrar: compuesto, el listado y con BOM si lo delata su «._».</summary>
    private static IEnumerable<string> Names(string path)
    {
        var nfc = Real(path);
        yield return nfc;
        if (!string.Equals(nfc, path, StringComparison.Ordinal)) yield return path;
        var dir = Path.GetDirectoryName(nfc)!;
        var name = Path.GetFileName(nfc);
        if (name.StartsWith('\uFEFF')) yield break;
        var withBom = Path.Combine(dir, "\uFEFF" + name);
        bool hasBomSidecar;
        try { hasBomSidecar = Directory.EnumerateFiles(dir, "._*", All).Any(f => Real(Path.GetFileName(f)) == "._\uFEFF" + name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { hasBomSidecar = false; }
        if (hasBomSidecar) yield return withBom;
    }

    /// <summary>
    /// Borra una carpeta y todo lo de dentro, de abajo arriba, todo lo que se deje: un fichero que no se
    /// va no impide quitar las carpetas vacías de al lado. Cada fichero con <see cref="DeleteFile"/>, cada
    /// carpeta por su nombre compuesto quitando antes sus «._» huérfanos. Un solo intento, sin esperas.
    /// En Windows, <see cref="Directory.Delete(string, bool)"/> tal cual. Devuelve si ya no está.
    /// </summary>
    /// <param name="folder">La carpeta a borrar.</param>
    /// <param name="ct">Para parar entre un fichero y el siguiente.</param>
    /// <param name="before">Antes de cada fichero (el gancho de E/S del engine); si lanza, ese fichero se queda.</param>
    public static bool DeleteTree(string folder, CancellationToken ct = default, Action<string>? before = null)
    {
        if (OperatingSystem.IsWindows())
        {
            // El gancho decide por cada fichero; si alguno no se deja, la carpeta se queda entera esta vez.
            if (before is not null)
                foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                {
                    if (ct.IsCancellationRequested) return false;
                    try { before(file); }
                    catch (IOException) { return false; }
                }
            Directory.Delete(folder, recursive: true);
            return true;
        }
        var real = Real(folder);
        List<string> subs, files;
        try
        {
            subs = [.. Directory.EnumerateDirectories(real, "*", All)];
            files = [.. Directory.EnumerateFiles(real, "*", All).OrderBy(IsSidecar)];
        }
        catch (DirectoryNotFoundException)
        {
            return !Directory.Exists(folder);   // ya no está (o no se llega por ese nombre)
        }
        var all = true;
        foreach (var sub in subs)
        {
            if (ct.IsCancellationRequested) return false;
            all &= DeleteTree(sub, ct, before);
        }
        foreach (var file in files)
        {
            if (ct.IsCancellationRequested) return false;
            if (!File.Exists(file)) continue;   // un «._» que se fue con su fichero, o huérfano (abajo)
            try
            {
                before?.Invoke(file);
                if (!DeleteFile(file) && !IsSidecar(file)) all = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                all = false;   // ocupado: se queda, y con él esta carpeta
            }
        }
        return all && DeleteEmptyFolder(real);
    }

    /// <summary>
    /// Un intento de borrar una carpeta ya vacía (salvo «._» huérfanos, que se quitan antes). Devuelve si
    /// ya no está; si no se deja (no está vacía u ocupada), false: quien borra decide si reintenta.
    /// </summary>
    public static bool DeleteEmptyFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.Delete(folder);
            return true;
        }
        var real = Real(folder);
        Remove(real);
        try { Directory.Delete(real); }
        catch (DirectoryNotFoundException) { /* ya no está */ }
        catch (IOException) { return false; }   // no vacía u ocupada: se queda (y se reintenta fuera)
        if (Directory.Exists(real) || Directory.Exists(folder)) return false;
        Remove(Path.GetDirectoryName(real)!);   // su propio «._» pudo quedar huérfano arriba
        return true;
    }

    /// <summary>Si es un «._» de macOS (fuera de Windows).</summary>
    public static bool IsSidecar(string path) => !OperatingSystem.IsWindows() && Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal);

    private static readonly EnumerationOptions All = new() { AttributesToSkip = 0, IgnoreInaccessible = true };

    /// <summary>Quita los «._» huérfanos de <paramref name="folder"/>. Devuelve cuántos. Nunca lanza.</summary>
    public static int Remove(string folder)
    {
        if (OperatingSystem.IsWindows()) return 0;
        List<string> sidecars;
        try { sidecars = [.. Directory.EnumerateFiles(folder, "._*", All)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }   // la carpeta ya no está

        var removed = 0;
        foreach (var sidecar in sidecars)
        {
            // Si se puede mirar, no es huérfano: es de un fichero que sigue ahí (o se borra con él).
            if (File.Exists(sidecar)) continue;
            var main = Real(Path.Combine(folder, Path.GetFileName(sidecar)[2..]));
            if (File.Exists(main) || Directory.Exists(main)) continue;
            try
            {
                using (File.Open(main, FileMode.CreateNew, FileAccess.Write)) { }
                File.Delete(main);
                if (!Listed(folder, sidecar))
                {
                    removed++;
                    continue;
                }
                // El de una carpeta solo se va con una carpeta.
                Directory.CreateDirectory(main);
                Directory.Delete(main);
                if (!Listed(folder, sidecar)) removed++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Se queda: la carpeta que lo tiene fallará al borrarse con su propio error.
            }
        }
        return removed;
    }

    private static bool Listed(string folder, string file) =>
        Directory.EnumerateFiles(folder, "._*", All).Contains(file, StringComparer.Ordinal);
}
