namespace Xpress.Engine.Host.Models;

/// <summary>Un lector, por la raíz del volumen que lee.</summary>
internal sealed record ReaderRequest(string Root);

/// <summary>Cambiar de lector: lo pendiente de <paramref name="Root"/> pasa a leerse de <paramref name="To"/>.</summary>
internal sealed record SwitchReaderRequest(string Root, string To);

/// <summary>Cuántos ficheros lee a la vez un lector.</summary>
internal sealed record ReaderParallelRequest(string Root, int Value);

/// <summary>Otra carpeta que ayuda a un lector.</summary>
internal sealed record ReaderHelperRequest(string Root, string Folder);
