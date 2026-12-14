using System.Text;

namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Compara rutas de un dispositivo como las ve su sistema de ficheros: sin distinguir mayúsculas, con
/// los acentos compuestos o descompuestos por igual (macOS lista en NFD lo que se copió en NFC) y sin
/// el BOM (U+FEFF) con el que empiezan algunos nombres y que macOS quita al listar en FAT/exFAT. Así lo
/// borrado desde el explorador encuentra su entrega aunque el disco lo nombre distinto.
/// </summary>
internal sealed class DeviceNameComparer : IEqualityComparer<string>
{
    public static readonly DeviceNameComparer Instance = new();

    public bool Equals(string? x, string? y) =>
        ReferenceEquals(x, y) || x is not null && y is not null && StringComparer.OrdinalIgnoreCase.Equals(Fold(x), Fold(y));

    public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(Fold(obj));

    /// <summary>La forma común: NFC y sin BOM. Lo que es ASCII (casi todo) vuelve tal cual, sin copiar.</summary>
    public static string Fold(string path)
    {
        if (Ascii.IsValid(path)) return path;
        var folded = path.Contains('﻿') ? path.Replace("﻿", "", StringComparison.Ordinal) : path;
        return folded.IsNormalized(NormalizationForm.FormC) ? folded : folded.Normalize(NormalizationForm.FormC);
    }
}
