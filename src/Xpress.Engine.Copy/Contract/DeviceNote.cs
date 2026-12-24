namespace Xpress.Engine.Copy;

/// <summary>
/// Lo que un cliente dejó escrito en un aparato, junto a la marca de sesión: viaja con él y se puede leer en otro equipo. El motor no
/// lo mira. Cualquiera con el aparato en la mano puede leerlo, cambiarlo o borrarlo: es una pista, no una prueba.
/// </summary>
/// <param name="Session">La sesión que dice la marca.</param>
/// <param name="At">Cuándo empezó esa sesión. Null: no se sabe.</param>
/// <param name="Text">Vacío, si no dejó nada.</param>
internal sealed record DeviceNote(Guid Session, DateTimeOffset? At, string Text)
{
    /// <summary>Lo más que se guarda, en caracteres.</summary>
    public const int Longest = 32 * 1024;
}
