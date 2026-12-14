using System.Text.RegularExpressions;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// Las raíces de los celulares (<c>mtp://serie/almacenamiento/</c>) en los diarios. Hasta que el engine
/// supo restaurar un destino que no es carpeta, un celular de una copia retomada se guardaba con la
/// raíz convertida en ruta de este equipo (<c>&lt;carpeta actual&gt;\mtp:\serie\almacenamiento</c>):
/// ni existe ni se puede crear. Aquí se devuelve a su forma.
/// </summary>
public static partial class MtpRoots
{
    [GeneratedRegex(@"(?:^|[\\/])mtp:[\\/]+(?<serial>[^\\/]+)[\\/]+(?<storage>[^\\/]+)[\\/]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mangled();

    /// <summary>La raíz de un celular a su forma <c>mtp://serie/almacenamiento/</c>; cualquier otra, igual.</summary>
    public static string Repair(string root)
    {
        if (root.StartsWith("mtp://", StringComparison.OrdinalIgnoreCase)) return root;
        var m = Mangled().Match(root);
        return m.Success ? $"mtp://{m.Groups["serial"].Value}/{m.Groups["storage"].Value}/" : root;
    }

    /// <summary>El diario con las raíces de sus celulares reparadas (el mismo objeto si no había nada que reparar).</summary>
    public static JournalSession Repair(JournalSession session)
    {
        var changed = false;
        string Fix(string root)
        {
            var fixedRoot = Repair(root);
            changed |= !ReferenceEquals(fixedRoot, root);
            return fixedRoot;
        }
        var targets = session.Targets.Select(t => t with { Root = Fix(t.Root) }).ToList();
        var moves = session.Moves?.Select(m => m with
        {
            Legs = [.. m.Legs.Select(l => l.Root is null ? l : l with { Root = Fix(l.Root) })],
        }).ToList();
        return changed ? session with { Targets = targets, Moves = moves } : session;
    }
}
