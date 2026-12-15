using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// Lo que cuenta el enganche (<see cref="DeviceAttacher{TDevice}.ReadEventsAsync"/>): los mismos avisos
/// que sus eventos .NET, para leerlos con <c>await foreach</c>.
/// </summary>
public abstract record AttachEvent<TDevice>;

/// <summary>Se activó como destino (<see cref="DeviceAttacher{TDevice}.Attached"/>).</summary>
/// <param name="Device">El dispositivo.</param>
/// <param name="Target">Su destino en el engine.</param>
public sealed record DeviceAttached<TDevice>(TDevice Device, Target Target) : AttachEvent<TDevice>;

/// <summary>No se pudo activar (<see cref="DeviceAttacher{TDevice}.AttachFailed"/>).</summary>
/// <param name="Device">El dispositivo.</param>
/// <param name="Error">Por qué.</param>
/// <param name="WillRetry">Se vuelve a intentar en la siguiente revisión (<see cref="DeviceAttacher{TDevice}.WillRetry"/>): es un aviso, no un fallo.</param>
public sealed record DeviceAttachFailed<TDevice>(TDevice Device, Exception Error, bool WillRetry) : AttachEvent<TDevice>;

/// <summary>Su carpeta de trabajo se había borrado y se creó otra vez (<see cref="DeviceAttacher{TDevice}.FolderRestored"/>).</summary>
/// <param name="Device">El dispositivo.</param>
public sealed record DeviceFolderRestored<TDevice>(TDevice Device) : AttachEvent<TDevice>;

/// <summary>No se pudo recrear su carpeta de trabajo (<see cref="DeviceAttacher{TDevice}.FolderRestoreFailed"/>).</summary>
/// <param name="Device">El dispositivo.</param>
/// <param name="Error">Por qué.</param>
public sealed record DeviceFolderRestoreFailed<TDevice>(TDevice Device, Exception Error) : AttachEvent<TDevice>;

/// <summary>Una revisión falló entera; la siguiente se hace igual (<see cref="DeviceAttacher{TDevice}.ScanFailed"/>).</summary>
/// <param name="Error">Por qué.</param>
public sealed record DeviceScanFailed<TDevice>(Exception Error) : AttachEvent<TDevice>;

/// <summary>Terminó una revisión (<see cref="DeviceAttacher{TDevice}.Scanned"/>).</summary>
/// <param name="Devices">Los dispositivos que había.</param>
public sealed record DeviceScanFinished<TDevice>(IReadOnlyList<TDevice> Devices) : AttachEvent<TDevice>;
