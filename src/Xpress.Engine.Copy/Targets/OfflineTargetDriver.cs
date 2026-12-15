namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// El driver de un destino restaurado de un diario cuya raíz no es una carpeta de este equipo (un
/// teléfono, otro PC: <c>mtp://…</c>, <c>xpress://…</c>). El engine no sabe hablar con ese dispositivo
/// ni le inventa una ruta: el destino espera desconectado con su raíz tal cual, y cuando el dispositivo
/// vuelve, el cliente lo registra con su driver real (<see cref="CopyEngine.AddTarget(ITargetDriver, TargetConfig?, DeviceIdentity?)"/>)
/// y su marca lo reengancha. Nunca está, nunca responde y no escribe nada.
/// </summary>
internal sealed class OfflineTargetDriver(string root) : ITargetDriver
{
    // Todo lo que podría pedir la configuración guardada, salvo ser una carpeta: se comprueba de
    // verdad con el driver real al reengancharse.
    private static readonly TargetDriverCapabilities Waiting = TargetDriverCapabilities.FileSystemDefaults with { FileSystem = false };

    public string Root { get; } = root;

    public TargetDriverCapabilities Capabilities => Waiting;

    public bool RootExists() => false;

    public bool Responds() => false;

    public long? FreeSpace() => null;

    public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => throw Gone();

    public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) => throw Gone();

    public bool DeletePart(string path) => false;

    public Guid? ReadMarker() => null;

    public bool TryReadMarker(out Guid? marker)
    {
        marker = null;
        return false;   // no se puede leer: ni se da por perdida la marca ni se decide nada
    }

    public void WriteMarker(Guid sessionId) => throw Gone();

    public void DeleteMarker() => throw Gone();

    private static IOException Gone() => EngineErrors.Reason(ReasonCode.TargetDisconnected);

    /// <summary>¿Es una ruta de este equipo (y no la clave de otro driver)?</summary>
    public static bool IsLocalPath(string root) =>
        !root.Contains("://", StringComparison.Ordinal) && Path.IsPathFullyQualified(root);
}
