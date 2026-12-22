namespace Xpress.Engine.Copy.Next.Platforms;

/// <summary>
/// Memoria pedida directamente al sistema, en páginas (alineadas a 4 KB): al soltarla vuelve al sistema en el acto. La de
/// <c>malloc</c> no sirve: en macOS se queda con lo soltado.
/// </summary>
internal interface IPages
{
    nint TakePages(int length);

    void ReturnPages(nint pages, int length);
}
