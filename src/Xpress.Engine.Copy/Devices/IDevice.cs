namespace Xpress.Engine.Copy;

/// <summary>
/// Un aparato: un disco, una memoria, un recurso compartido, un celular. Existe aunque nadie le copie nada, y es el mismo
/// si se lee de él o se escribe en él. Sabe sus datos y es la única forma de tocarlo: el motor le pide y recibe la
/// respuesta, sin saber qué hay detrás. No tiene lógica: cada cosa la hace una de sus partes.
/// <para>Las rutas que reciben las partes van enteras, con la raíz delante.</para>
/// </summary>
internal interface IDevice
{
    public DeviceData Data { get; }

    /// <summary>Dónde está (o dónde estaba, si no está).</summary>
    public string Root { get; }

    /// <summary>Cómo se copia en él mientras el cliente no diga otra cosa (<see cref="TargetConfig.Read"/>).</summary>
    public ReadMode Read { get; }

    /// <summary>Lo que sabe hacer.</summary>
    public DeviceAbilities Can { get; }

    /// <summary>Lo volvieron a conectar, quizá en otro sitio.</summary>
    public void IsNowAt(string root);

    /// <summary>Si está y cuánto le queda.</summary>
    public IDeviceProbe Presence { get; }

    /// <summary>Lo que se le deja escrito para reconocerlo.</summary>
    public IDeviceMarker Marker { get; }

    /// <summary>Qué hay en unas rutas.</summary>
    public IDeviceFiles Files { get; }

    public IDeviceReader Reader { get; }

    public IDeviceWriter Writer { get; }

    /// <summary>Recorrer, mover y borrar. Null: no sabe.</summary>
    public IDeviceTree? Tree { get; }

    /// <summary>Qué significa un error suyo.</summary>
    public IDeviceErrors Errors { get; }
}

/// <summary>Lo que sabe hacer un aparato. Lo que se le pide y no sabe se rechaza al darlo de alta.</summary>
internal sealed record DeviceAbilities
{
    /// <summary>Lo que el sistema monta como una carpeta lo sabe todo.</summary>
    public static DeviceAbilities All { get; } = new();

    /// <summary>El sistema lo monta como una carpeta: los pequeños los puede copiar él, enteros.</summary>
    public bool IsFolder { get; init; } = true;

    /// <summary>Escribir sin la caché del sistema.</summary>
    public bool Unbuffered { get; init; } = true;

    /// <summary>Hacer otra cosa con un fichero a medias. Si no, antes de borrar algo en él acaba el que escribe.</summary>
    public bool StopsMidFile { get; init; } = true;

    /// <summary>Solo copia por su cuenta.</summary>
    public bool OnlyIsolated { get; init; }

    /// <summary>Si se va mientras se copia de él, se le espera.</summary>
    public bool ComesBack { get; init; } = true;

    /// <summary>Leer desde cualquier byte: lo que se cortó sigue donde iba.</summary>
    public bool ReadsFromAnyByte { get; init; } = true;
}

/// <summary>Qué es un aparato que el sistema monta como una carpeta. Lo dice el cliente, que lo detecta: el motor no adivina.</summary>
internal enum DeviceKind
{
    /// <summary>Un disco, interno o externo, o un recurso de red.</summary>
    Disk,

    /// <summary>Una memoria USB o una tarjeta: copia por su cuenta.</summary>
    Memory,
}

/// <summary>Los datos de un aparato que no cambian mientras está. Lo que no se sabe queda vacío.</summary>
internal sealed record DeviceData
{
    public static DeviceData Unknown { get; } = new();

    public DeviceKind Kind { get; init; } = DeviceKind.Disk;

    /// <summary>Lo que lo distingue de otro igual (número de serie…): con esto se le reconoce sin marca.</summary>
    public DeviceIdentity Identity { get; init; } = DeviceIdentity.Empty;

    /// <summary>Qué aparato es, si se sabe y no lo lleva escrito (se lo borraron): es ese destino, y se le vuelve a poner. Null, no se sabe.</summary>
    public Guid? Uuid { get; init; }

    public string? Label { get; init; }

    public string? Model { get; init; }

    /// <summary>Cómo guarda los ficheros (FAT32, exFAT, NTFS, APFS…).</summary>
    public string? Format { get; init; }

    public long? TotalBytes { get; init; }
}

/// <summary>Lo que se ve al buscar la marca de un aparato.</summary>
/// <param name="Read">El aparato dejó leer. Si no (ocupado, desconectándose), no se sabe nada: no es lo mismo que no tenerla.</param>
/// <param name="Session">La sesión que dice.</param>
/// <param name="Damaged">Está, pero estropeada (se sacó mientras se escribía): es de una copia nuestra, no se sabe de cuál.</param>
/// <param name="Uuid">Qué aparato es: no cambia nunca. Null, no lo lleva aún.</param>
/// <param name="OldAlias">El nombre que le dejaron ahí las versiones de antes: puede ser de otro equipo.</param>
internal readonly record struct MarkerSeen(bool Read, Guid? Session, bool Damaged = false, Guid? Uuid = null, string? OldAlias = null);

/// <summary>La marca de sesión en la raíz de un aparato.</summary>
internal interface IDeviceMarker
{
    /// <summary>La lee. Nunca lanza.</summary>
    public MarkerSeen Look(string root);

    /// <summary>Cuándo se escribió, o null si no se sabe. Nunca lanza.</summary>
    public DateTimeOffset? WrittenAt(string root);

    /// <summary>La deja, ya asegurada en el aparato: si lo sacan un momento después, tiene que estar.</summary>
    /// <param name="note">Lo que el cliente quiere dejar escrito detrás; null, lo que hubiera. Un aparato que no sabe guardarlo no lo guarda.</param>
    public void Write(string root, Guid session, string? note = null);

    /// <summary>Le deja escrito qué aparato es. Solo a uno que no lo dice, o que lo dice porque se lo copiaron de otro.</summary>
    public void Identify(string root, Guid uuid) => throw new NotSupportedException();

    /// <summary>
    /// Si dos raíces son el mismo disco visto por dos caminos (su letra y su nombre interno): lo que se escribe en una aparece en la otra. Dos
    /// clonados tienen los mismos datos, pero esto no. Si no se puede escribir, no se sabe: false.
    /// </summary>
    public bool IsSame(string root, string other) => false;

    /// <summary>La nota del cliente, o null si no hay marca o no se deja leer.</summary>
    public DeviceNote? Note(string root);
}

/// <summary>Un fichero, visto sin abrirlo.</summary>
/// <param name="LastWriteUtc">Su fecha. Null: el aparato no la sabe decir.</param>
/// <param name="DateMayLie">Puede no ser la que se le puso: hay celulares que ponen la suya.</param>
internal readonly record struct FileSeen(long Length, DateTime? LastWriteUtc, bool DateMayLie = false)
{
    /// <summary>Se sabe que es ese: mismo tamaño y misma fecha. Sin fecha, no se sabe.</summary>
    public bool Is(Stamp stamp, TimeSpan tolerance) => LastWriteUtc is { } date && new Stamp(Length, date).IsSame(stamp, tolerance);

    /// <summary>
    /// Puede ser ese, y nada dice que no: para lo que se copió ahí y solo se comprueba que sigue. Sin fecha, basta el tamaño.
    /// </summary>
    public bool CanBe(Stamp stamp, TimeSpan tolerance) => LastWriteUtc is null || DateMayLie ? Length == stamp.Length : Is(stamp, tolerance);
}

/// <summary>Mirar ficheros y carpetas de un aparato.</summary>
internal interface IDeviceFiles
{
    /// <summary>Null si no está, no es un fichero o no se deja mirar.</summary>
    public FileSeen? Look(string path);

    /// <summary>False solo si es seguro que no está: si no se deja mirar, no se sabe.</summary>
    public bool MayBeThere(string path);

    public bool FolderExists(string path);

    /// <summary>
    /// Asegura en el aparato un fichero ya escrito y su sitio: que sobreviva a un apagón. Se hace antes de quitar un origen.
    /// </summary>
    public void Secure(string path);

    /// <summary>Si es el mismo fichero que otro, visto por otro camino (un enlace, otro punto de montaje).</summary>
    public bool IsAlso(string path, string other);
}

/// <summary>Qué ficheros se listan de una carpeta.</summary>
internal enum TreeLook
{
    /// <summary>Todos los que se pueda; lo que no se deja leer, se salta.</summary>
    Everything,

    /// <summary>Todos, y si algo no se deja leer, falla.</summary>
    EverythingOrFail,

    /// <summary>Ni ocultos ni de sistema, y sin seguir enlaces (saldrían de la carpeta).</summary>
    Visible,
}

/// <summary>Un fichero de una carpeta.</summary>
internal readonly record struct FoundFile(string Path, long Length, DateTime? LastWriteUtc);

/// <summary>Recorrer, mover y borrar en un aparato.</summary>
internal interface IDeviceTree
{
    /// <summary>Los ficheros de una carpeta y de todas las de dentro. Vacío si la carpeta no está.</summary>
    /// <param name="filter">Qué ficheros interesan y en qué carpetas se entra. Null: en todas.</param>
    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter? filter = null);

    /// <summary>Las carpetas que tiene justo dentro. Vacío si no se puede.</summary>
    public IReadOnlyList<string> Folders(string folder);

    /// <summary>Sabe cambiar un fichero de carpeta. Si no, lo que está en otro sitio se borra y se copia.</summary>
    public bool CanMove => true;

    /// <summary>Cambia un fichero de sitio dentro del aparato, creando las carpetas que falten. No pisa otro.</summary>
    public void Move(string from, string to);

    /// <summary>Contesta si ya no está. Si no se puede (permisos, ocupado), lanza.</summary>
    /// <param name="evenReadOnly">También si está marcado como de solo lectura.</param>
    public bool DeleteFile(string path, bool evenReadOnly = false);

    /// <summary>La carpeta está y no tiene nada. Si no se puede mirar, no.</summary>
    public bool IsEmpty(string folder);

    /// <summary>Borra una carpeta si no tiene nada. Contesta si ya no está.</summary>
    public bool DeleteIfEmpty(string folder);

    /// <summary>Borra las carpetas vacías de dentro de una, sin tocarla a ella.</summary>
    /// <param name="beat">Se llama según avanza: sigue contestando.</param>
    public void DeleteEmptyInside(string folder, Action beat, CancellationToken stop);
}

/// <summary>Leer ficheros de un aparato.</summary>
internal interface IDeviceReader
{
    /// <summary>Qué hay en una ruta de la que se quiere copiar. Null: nada, o no se deja mirar.</summary>
    /// <exception cref="ReasonException">Está con otra cosa o ya no atiende, y no se sabe (un celular).</exception>
    public SourceSeen? Look(string path);

    /// <summary>Los ficheros que hay que copiar de una carpeta, con los de dentro (<see cref="IDeviceTree.Files"/>).</summary>
    /// <param name="unread">Se le dice cada carpeta de dentro que no se pudo leer y por qué: lo demás sale igual.</param>
    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter filter, Action<string, Exception> unread);

    public IOpenFile Open(string path);
}

/// <summary>Algo que se quiere copiar.</summary>
/// <param name="File">Cómo es, si es un fichero.</param>
internal readonly record struct SourceSeen(bool IsFolder, FileSeen File = default);

/// <summary>Un fichero abierto para leerlo. Puede cambiar o desaparecer mientras: no se bloquea a nadie.</summary>
internal interface IOpenFile : IDisposable
{
    /// <summary>Cómo es ahora el fichero de esa ruta. Si ya no está, lanza.</summary>
    public FileSeen Look();

    /// <summary>Contesta cuánto leyó; 0, no hay más.</summary>
    public ValueTask<int> ReadAsync(Memory<byte> into, long offset, CancellationToken cancel);
}

/// <summary>
/// Escribir ficheros en un aparato. Se escribe en un parcial, y solo cuando está entero toma su nombre: un fichero con su
/// nombre final siempre está completo.
/// </summary>
internal interface IDeviceWriter
{
    /// <summary>Empieza un parcial para <paramref name="destination"/>, creando las carpetas que falten (nunca la raíz).</summary>
    /// <param name="length">Lo que va a medir.</param>
    /// <param name="lastWriteUtc">La fecha del origen: hay aparatos que la piden al empezar.</param>
    public IPart Start(string destination, long length, WriteMode mode, DateTime lastWriteUtc = default);

    /// <summary>Copia de una vez un fichero pequeño de este equipo a un parcial.</summary>
    public Task<IPart> CopyAsync(string source, string destination, long length, CancellationToken cancel);

    /// <summary>Quita un parcial que quedó de antes. Contesta si ya no está. Nunca lanza.</summary>
    public bool Discard(string part);
}

/// <summary>Un fichero a medio escribir. Se escribe en orden y termina de una de dos formas: sellado o descartado.</summary>
internal interface IPart
{
    public string Path { get; }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel);

    /// <summary>Cada cuánto conviene asegurar lo escrito mientras se escribe (<see cref="long.MaxValue"/>: solo al final).</summary>
    public long SecureEvery { get; }

    /// <summary>Asegura en el aparato lo escrito hasta ahora.</summary>
    public void Secure();

    /// <summary>Bytes que aún tiene que guardar al sellarlo: con más, más plazo.</summary>
    public long LeftToSeal => 0;

    /// <summary>Parciales de antes que no pudo quitar al empezar: hay que quitarlos cuando se pueda.</summary>
    public IReadOnlyList<string> Leftovers => [];

    /// <summary>Está entero: comprueba su tamaño, le pone la fecha (si sabe) y le da su nombre, en lugar del que hubiera.</summary>
    public void Seal(DateTime lastWriteUtc);

    /// <summary>No va a acabar: lo quita. Contesta si ya no está. Nunca lanza, y se puede repetir.</summary>
    public bool Discard();
}

/// <summary>Qué significa un error de un aparato.</summary>
internal enum FaultKind
{
    /// <summary>Un fallo cualquiera: se reintenta.</summary>
    Other,

    /// <summary>Repetir daría lo mismo (lleno, nombre no válido…).</summary>
    Permanent,

    /// <summary>Se cortó el camino hasta él: no es culpa del fichero. Antes de contar un intento se mira qué se fue.</summary>
    Cut,

    /// <summary>Está ocupado con otra cosa: se espera, sin contar un intento.</summary>
    Busy,

    /// <summary>Ya no atiende, aunque el sistema aún lo vea: se da por desconectado.</summary>
    Gone,
}

internal readonly record struct DeviceFault(FaultKind Kind, ReasonCode Code = ReasonCode.Other);

internal interface IDeviceErrors
{
    public DeviceFault Of(Exception error);
}
