namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Un aparato: un disco, una memoria, un recurso compartido, un celular. Existe aunque nadie le copie nada, y es el mismo
/// si se lee de él o se escribe en él. Sabe sus datos.
/// </summary>
internal interface IDevice
{
    /// <summary>Dónde está (o dónde estaba, si no está).</summary>
    string Root { get; }

    /// <summary>Lo que distingue a este de otro igual (número de serie…). Vacío si no se sabe.</summary>
    DeviceIdentity Identity { get; }

    /// <summary>Lo volvieron a conectar, quizá en otro sitio.</summary>
    void IsNowAt(string root);
}

/// <summary>Un aparato que el sistema monta como una carpeta.</summary>
internal sealed class DiskDevice(string root, DeviceIdentity? identity = null) : IDevice
{
    public string Root { get; private set; } = root;

    public DeviceIdentity Identity { get; } = identity ?? DeviceIdentity.Empty;

    public void IsNowAt(string root) => Root = root;
}
