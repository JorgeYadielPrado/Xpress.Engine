namespace Xpress.Engine.Copy;

/// <summary>
/// Cómo se habla con un destino que no es una carpeta de este equipo: un celular, un disco de otro equipo o lo que traiga el cliente.
/// Uno por destino. Las rutas que recibe son de dentro, con «/», y nunca salen de su raíz; el motor nunca le pide crearla.
/// <para>
/// El motor lo llama con plazo y desde varios hilos, pero de una escritura en una. Un fallo es una excepción; con
/// <see cref="ReasonException"/> dice cuál: <see cref="ReasonCode.DeviceBusy"/> (ocupado con otra cosa: el fichero espera, sin gastar
/// intentos) o <see cref="ReasonCode.TargetDisconnected"/> (ya no atiende: el destino se da por desconectado hasta que vuelva).
/// </para>
/// </summary>
internal interface ITargetDriver
{
    /// <summary>Su dirección, que lo identifica: <c>mtp://serie/almacén</c>. Nunca se abre como una ruta.</summary>
    public string Root { get; }

    /// <summary>Lo que sabe hacer. No cambia.</summary>
    public DriverAbilities Can { get; }

    /// <summary>Si está. No espera a que acabe lo que tenga entre manos.</summary>
    public bool RootExists();

    /// <summary>Si está y atiende.</summary>
    public bool Responds();

    /// <summary>Bytes libres, o null si no se sabe.</summary>
    public long? FreeSpace();

    /// <summary>Tamaño y fecha de unos ficheros, en el mismo orden. Null: no está, o no es un fichero.</summary>
    public IReadOnlyList<DriverFile?> Stat(IReadOnlyList<string> paths);

    /// <summary>Crea las carpetas que falten (nunca la raíz) y empieza un parcial.</summary>
    /// <param name="left">Se llama con la ruta de un parcial de antes que no se pudo quitar: el motor lo quita cuando pueda.</param>
    public IDriverPart Start(DriverWrite write, Action<string> left);

    /// <summary>Quita un parcial de antes. Contesta si ya no está. Nunca lanza.</summary>
    public bool DeletePart(string path);

    /// <summary>La sesión que dice su marca. False: no se dejó leer (ocupado), que no es lo mismo que no tenerla. Nunca lanza.</summary>
    public bool TryReadMarker(out Guid? session);

    /// <summary>Cuándo se escribió la marca, o null si no se sabe. Nunca lanza.</summary>
    public DateTime? MarkerWrittenUtc() => null;

    public void WriteMarker(Guid session);

    /// <summary>Recorrer y borrar en él. Null: no sabe, y entonces no se puede dejar como el origen (espejo, sincronizar).</summary>
    public IDriverTree? Tree => null;

    /// <summary>Leer de él. Null: no sabe, y de él no se copia.</summary>
    public IDriverSource? Source => null;
}

/// <summary>Lo que sabe hacer un <see cref="ITargetDriver"/>.</summary>
internal sealed record DriverAbilities
{
    /// <summary>
    /// Hace una sola cosa a la vez (un celular por MTP): mientras sube un fichero no puede borrar ni mirar nada. Entonces copia siempre
    /// aislado, y para hacer algo en él se espera a que acabe el fichero.
    /// </summary>
    public bool OneThingAtATime { get; init; }

    /// <summary>
    /// Guarda la fecha del origen. Si no, la que dice no vale para saber si lo copiado sigue ahí: basta el tamaño.
    /// </summary>
    public bool KeepsDate { get; init; }

    /// <summary>Sabe escribir sin la caché del sistema (<see cref="WriteMode.Unbuffered"/>).</summary>
    public bool Unbuffered { get; init; }

    /// <summary>
    /// Si se va, vuelve (otro equipo de la red): lo que se copia de él lo espera, como a un disco. Si no (un celular), quien lo trajo se lo
    /// pudo llevar, y lo suyo falla.
    /// </summary>
    public bool ComesBack { get; init; }

    /// <summary>Lee desde cualquier byte: lo que se cortó sigue donde iba. Si no, siempre desde el principio.</summary>
    public bool ReadsFromAnyByte { get; init; }
}

/// <summary>Un fichero que escribir.</summary>
/// <param name="Path">Su ruta final.</param>
internal sealed record DriverWrite(string Path, long Length, DateTime LastWriteUtc, WriteMode Mode);

/// <param name="LastWriteUtc">Null: no la dice.</param>
internal readonly record struct DriverFile(long Length, DateTime? LastWriteUtc);

/// <summary>Un fichero a medio escribir. Los trozos llegan en orden, sin huecos y de uno en uno.</summary>
internal interface IDriverPart
{
    /// <summary>Dónde se escribe hasta que esté entero.</summary>
    public string Path { get; }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel);

    /// <summary>Está todo: lo confirma, comprueba su tamaño, le pone la fecha si sabe y le da su nombre, en lugar del que hubiera.</summary>
    public ValueTask CompleteAsync();

    /// <summary>No va a acabar: lo quita. Contesta si ya no está. Nunca lanza.</summary>
    public ValueTask<bool> AbortAsync();
}

/// <summary>Recorrer y borrar en un destino que no es una carpeta.</summary>
internal interface IDriverTree
{
    /// <summary>Lo que hay en una carpeta («»: la raíz) o, con <paramref name="recursive"/>, en todas las de dentro. Null: no existe.</summary>
    public IReadOnlyList<DriverEntry>? List(string folder, bool recursive, bool hidden);

    /// <summary>Borra un fichero, o una carpeta vacía.</summary>
    public void Delete(string path);
}

/// <summary>
/// Copiar desde un aparato que no es una carpeta. Nada de esto espera mucho: si está con otra cosa, <see cref="ReasonCode.DeviceBusy"/>,
/// y se vuelve a pedir después.
/// </summary>
internal interface IDriverSource
{
    /// <summary>Qué hay en una ruta: un fichero o una carpeta («»: la raíz). Null: nada.</summary>
    public DriverEntry? Find(string path);

    /// <summary>Todo lo que hay dentro de una carpeta, también en las de dentro.</summary>
    /// <param name="wants">Lo que interesa; en una carpeta que no, no se entra.</param>
    /// <param name="unread">Se le dice lo de dentro que no se pudo leer y por qué: lo demás sale igual.</param>
    public IReadOnlyList<DriverEntry> Inside(string folder, Func<DriverEntry, bool> wants, Action<string, Exception> unread);

    /// <summary>Abre un fichero. Mientras no se cierre, el aparato es suyo.</summary>
    public IDriverReading Open(string path);
}

/// <summary>Un fichero que se está leyendo, en orden y de una en una. Se puede cerrar en cualquier momento, también a mitad de una lectura.</summary>
internal interface IDriverReading : IDisposable
{
    /// <summary>Cómo es ahora.</summary>
    public DriverFile Look();

    /// <summary>Lo siguiente, que tiene que ser <paramref name="offset"/>. Contesta cuánto leyó; 0, no hay más.</summary>
    public int Read(Memory<byte> into, long offset);
}

internal sealed record DriverEntry(string Path, bool IsFolder, long Length, DateTime? LastWriteUtc);
