namespace Xpress.Engine.Server.Shared;

/// <summary>La RAM que ya no usa nadie. La devuelve quien copia, que sabe cuándo no estorba; lo pide quien acaba de soltar mucha.</summary>
internal interface ISpareRam
{
    /// <summary>La devuelve al sistema, si no se está copiando: pararía la copia un momento.</summary>
    /// <returns>Si se devolvió.</returns>
    public Task<bool> ReturnAsync();
}
