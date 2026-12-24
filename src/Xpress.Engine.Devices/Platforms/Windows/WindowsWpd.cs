using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Xpress.Engine.Devices.Phones;

/// <summary>
/// WPD de Windows con interop propia: COM con los generadores de .NET (sin reflexión, sin
/// MediaDevices). Solo lo que hace falta para listar teléfonos y leer sus almacenamientos; el
/// dispositivo se abre en solo lectura y se cierra en cada lectura.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsWpd : IWpd, IMtpConnector
{
    private static readonly StrategyBasedComWrappers _wrappers = new();

    public IReadOnlyList<string> Devices()
    {
        EnsureCom();
        var manager = Create<IPortableDeviceManager>(_clsidPortableDeviceManager, typeof(IPortableDeviceManager).GUID);
        try
        {
            manager.RefreshDeviceList();
            uint count = 0;
            manager.GetDevices(null, &count);
            if (count == 0)
            {
                return [];
            }

            var ids = new nint[count];
            fixed (nint* p = ids)
            {
                manager.GetDevices(p, &count);
            }

            return Strings(ids, (int)count);
        }
        finally { Release(manager); }
    }

    public WpdDevice Read(string pnpId)
    {
        EnsureCom();
        var client = Create<IPortableDeviceValues>(ClsidPortableDeviceValues, typeof(IPortableDeviceValues).GUID);
        var device = Create<IPortableDevice>(ClsidPortableDeviceFtm, typeof(IPortableDevice).GUID);
        try
        {
            client.SetStringValue(Keys.ClientName, "Xpress");
            client.SetUnsignedIntegerValue(Keys.ClientMajorVersion, 1);
            client.SetUnsignedIntegerValue(Keys.ClientMinorVersion, 0);
            client.SetUnsignedIntegerValue(Keys.ClientRevision, 0);
            client.SetUnsignedIntegerValue(Keys.ClientSecurityQos, SecurityImpersonation);
            // Solo lectura y compartido: mirar el teléfono no le quita el sitio al Explorador ni a nadie.
            client.SetUnsignedIntegerValue(Keys.ClientDesiredAccess, GenericRead);
            client.SetUnsignedIntegerValue(Keys.ClientShareMode, FileShareReadWrite);
            device.Open(pnpId, client);
            try
            {
                var content = device.Content();
                var properties = content.Properties();
                var info = properties.GetValues(DeviceObjectId, 0);
                var protocol = ReadString(info, Keys.DeviceProtocol);
                var storages = new List<WpdStorage>();
                // Una cámara (PTP) o un reproductor no son teléfonos para copiar: no se mira más.
                if (protocol?.StartsWith("MTP", StringComparison.OrdinalIgnoreCase) == true)
                {
                    foreach (var id in Children(content, DeviceObjectId))
                    {
                        var values = properties.GetValues(id, 0);
                        if (ReadGuid(values, Keys.ObjectContentType) != ContentTypeFunctionalObject
                            || ReadGuid(values, Keys.FunctionalObjectCategory) != _functionalCategoryStorage)
                        {
                            continue;
                        }

                        storages.Add(new WpdStorage(id,
                            ReadString(values, Keys.ObjectPersistentUniqueId),
                            ReadString(values, Keys.StorageDescription) ?? ReadString(values, Keys.ObjectName),
                            ReadString(values, Keys.StorageSerialNumber),
                            (long)Math.Min(ReadUInt64(values, Keys.StorageCapacity), long.MaxValue),
                            (long)Math.Min(ReadUInt64(values, Keys.StorageFreeSpaceInBytes), long.MaxValue)));
                    }
                }

                return new WpdDevice(protocol, ReadString(info, Keys.DeviceSerialNumber), ReadString(info, Keys.DeviceManufacturer),
                    ReadString(info, Keys.DeviceModel), ReadString(info, Keys.DeviceFriendlyName), storages);
            }
            finally { device.Close(); }
        }
        finally
        {
            Release(device);
            Release(client);
        }
    }

    internal static List<string> Children(IPortableDeviceContent content, string parent)
    {
        var result = new List<string>();
        var objects = content.EnumObjects(0, parent, null);
        try
        {
            var batch = stackalloc nint[16];
            while (true)
            {
                uint fetched = 0;
                var hr = objects.Next(16, batch, &fetched);
                if (hr < 0)
                {
                    Marshal.ThrowExceptionForHR(hr);
                }

                for (var i = 0; i < fetched; i++)
                {
                    result.Add(Marshal.PtrToStringUni(batch[i]) ?? "");
                    Marshal.FreeCoTaskMem(batch[i]);
                }
                if (hr != 0 || fetched == 0)
                {
                    return result;   // S_FALSE: no quedan más
                }
            }
        }
        finally { Release(objects); }
    }

    private static List<string> Strings(nint[] pointers, int count)
    {
        var result = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(Marshal.PtrToStringUni(pointers[i]) ?? "");
            Marshal.FreeCoTaskMem(pointers[i]);
        }
        return result;
    }

    // Una propiedad que el teléfono no tiene devuelve error: es «no se sabe», no un fallo.
    internal static string? ReadString(IPortableDeviceValues values, in PropertyKey key)
    {
        nint text = 0;
        if (values.GetStringValue(key, &text) < 0 || text == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    internal static ulong ReadUInt64(IPortableDeviceValues values, in PropertyKey key)
    {
        ulong value = 0;
        return values.GetUnsignedLargeIntegerValue(key, &value) < 0 ? 0 : value;
    }

    internal static Guid ReadGuid(IPortableDeviceValues values, in PropertyKey key)
    {
        Guid value = default;
        return values.GetGuidValue(key, &value) < 0 ? default : value;
    }

    internal static T Create<T>(Guid clsid, Guid iid) where T : class
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, 0, _clsctxInprocServer, iid, out var pointer));
        try
        {
            return (T)_wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        }
        finally { Marshal.Release(pointer); }
    }

    /// <summary>Suelta el objeto COM ya, sin esperar al recolector (el teléfono queda libre antes).</summary>
    internal static void Release(object com)
    {
        if (com is ComObject o)
        {
            o.FinalRelease();
        }
    }

    // El hilo del pool entra en el apartamento multihilo; si ya estaba en uno, vale igual.
    internal static void EnsureCom() => _ = CoInitializeEx(0, _coinitMultithreaded);

    internal const string DeviceObjectId = "DEVICE";
    private const uint _clsctxInprocServer = 1;
    private const uint _coinitMultithreaded = 0;
    internal const uint GenericRead = 0x80000000;
    internal const uint FileShareReadWrite = 0x1 | 0x2;
    internal const uint SecurityImpersonation = 0x20000;

    private static readonly Guid _clsidPortableDeviceManager = new("0AF10CEC-2ECD-4B92-9581-34F6AE0637F3");
    internal static readonly Guid ClsidPortableDeviceFtm = new("F7C0039A-4762-488A-B4B3-760EF9A1BA9B");
    internal static readonly Guid ClsidPortableDeviceValues = new("0C15D503-D017-47CE-9016-7B3F978721CC");
    internal static readonly Guid ContentTypeFunctionalObject = new("99ED0160-17FF-4C44-9D98-1D7A6F941921");
    private static readonly Guid _functionalCategoryStorage = new("23F05BBC-15DE-4C2A-A55B-A9AF5CE412EF");

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);
}

/// <summary>PROPERTYKEY de WPD.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct PropertyKey(Guid fmtId, uint pid)
{
    public readonly Guid FmtId = fmtId;
    public readonly uint Pid = pid;
}

/// <summary>Las propiedades de PortableDevice.h que se usan.</summary>
internal static class Keys
{
    private static readonly Guid _object = new("EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C");
    private static readonly Guid _functional = new("8F052D93-ABCA-4FC5-A5AC-B01DF4DBE598");
    private static readonly Guid _storage = new("01A3057A-74D6-4E80-BEA7-DC4C212CE50A");
    private static readonly Guid _device = new("26D4979A-E643-4626-9E2B-736DC0C92FDC");
    private static readonly Guid _client = new("204D9F0C-2292-4080-9F42-40664E70F859");

    public static readonly PropertyKey ObjectParentId = new(_object, 3);
    public static readonly PropertyKey ObjectName = new(_object, 4);
    public static readonly PropertyKey ObjectPersistentUniqueId = new(_object, 5);
    public static readonly PropertyKey ObjectFormat = new(_object, 6);
    public static readonly PropertyKey ObjectContentType = new(_object, 7);
    public static readonly PropertyKey ObjectSize = new(_object, 11);
    public static readonly PropertyKey ObjectOriginalFileName = new(_object, 12);
    public static readonly PropertyKey ObjectDateModified = new(_object, 19);
    public static readonly PropertyKey ResourceDefault = new(new Guid("E81E79BE-34F0-41BF-B53F-F1A06AE87842"), 0);
    public static readonly PropertyKey FunctionalObjectCategory = new(_functional, 2);
    public static readonly PropertyKey StorageCapacity = new(_storage, 4);
    public static readonly PropertyKey StorageFreeSpaceInBytes = new(_storage, 5);
    public static readonly PropertyKey StorageDescription = new(_storage, 7);
    public static readonly PropertyKey StorageSerialNumber = new(_storage, 8);
    public static readonly PropertyKey DeviceProtocol = new(_device, 6);
    public static readonly PropertyKey DeviceManufacturer = new(_device, 7);
    public static readonly PropertyKey DeviceModel = new(_device, 8);
    public static readonly PropertyKey DeviceSerialNumber = new(_device, 9);
    public static readonly PropertyKey DeviceFriendlyName = new(_device, 12);
    public static readonly PropertyKey ClientName = new(_client, 2);
    public static readonly PropertyKey ClientMajorVersion = new(_client, 3);
    public static readonly PropertyKey ClientMinorVersion = new(_client, 4);
    public static readonly PropertyKey ClientRevision = new(_client, 5);
    public static readonly PropertyKey ClientSecurityQos = new(_client, 8);
    public static readonly PropertyKey ClientDesiredAccess = new(_client, 9);
    public static readonly PropertyKey ClientShareMode = new(_client, 10);
}

// Las interfaces COM, con sus métodos en el orden exacto de la tabla virtual. Los que no se usan
// quedan como huecos sin parámetros: ocupan su sitio y nunca se llaman.

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("A1567595-4C2F-4574-A6FA-ECEF917B9A40")]
internal unsafe partial interface IPortableDeviceManager
{
    public void GetDevices(nint* ids, uint* count);
    public void RefreshDeviceList();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("625E2DF8-6392-4CF0-9AD1-3CFA5F17775C")]
internal partial interface IPortableDevice
{
    public void Open(string pnpId, IPortableDeviceValues clientInfo);
    public void SendCommand();
    public IPortableDeviceContent Content();
    public void Capabilities();
    public void Cancel();
    public void Close();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("6A96ED84-7C73-4480-9938-BF5AF477D426")]
internal unsafe partial interface IPortableDeviceContent
{
    public IEnumPortableDeviceObjectIDs EnumObjects(uint flags, string parentId, IPortableDeviceValues? filter);
    public IPortableDeviceProperties Properties();
    public IPortableDeviceResources Transfer();
    public void CreateObjectWithPropertiesOnly(IPortableDeviceValues values, nint* objectId);
    public void CreateObjectWithPropertiesAndData(IPortableDeviceValues values, out IStream data, uint* optimalWriteBufferSize, nint* cookie);
    // S_FALSE: no se borró todo. Sin PreserveSig, .NET lo da por bueno en silencio.
    [PreserveSig] public int Delete(uint options, IPortableDevicePropVariantCollection objectIds, nint* results);
}

[GeneratedComInterface, Guid("10ECE955-CF41-4728-BFA0-41EEDF1BBF19")]
internal unsafe partial interface IEnumPortableDeviceObjectIDs
{
    [PreserveSig] public int Next(uint count, nint* ids, uint* fetched);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("7F6D695C-03DF-4439-A809-59266BEEE3A6")]
internal unsafe partial interface IPortableDeviceProperties
{
    public void GetSupportedProperties();
    public void GetPropertyAttributes();
    /// <summary>Con <paramref name="keys"/> a 0, todas las propiedades del objeto.</summary>
    public IPortableDeviceValues GetValues(string objectId, nint keys);
    /// <summary>S_FALSE si alguna propiedad no se pudo poner (el teléfono no la deja cambiar).</summary>
    [PreserveSig] public int SetValues(string objectId, IPortableDeviceValues values, nint* results);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("6848F6F2-3155-4F86-B6F5-263EEEAB3143")]
internal unsafe partial interface IPortableDeviceValues
{
    public void GetCount();
    public void GetAt();
    public void SetValue(in PropertyKey key, PropVariant* value);
    [PreserveSig] public int GetValue(in PropertyKey key, PropVariant* value);
    public void SetStringValue(in PropertyKey key, string value);
    [PreserveSig] public int GetStringValue(in PropertyKey key, nint* value);
    public void SetUnsignedIntegerValue(in PropertyKey key, uint value);
    public void GetUnsignedIntegerValue();
    public void SetSignedIntegerValue();
    public void GetSignedIntegerValue();
    public void SetUnsignedLargeIntegerValue(in PropertyKey key, ulong value);
    [PreserveSig] public int GetUnsignedLargeIntegerValue(in PropertyKey key, ulong* value);
    public void SetSignedLargeIntegerValue();
    public void GetSignedLargeIntegerValue();
    public void SetFloatValue();
    public void GetFloatValue();
    public void SetErrorValue();
    public void GetErrorValue();
    public void SetKeyValue();
    public void GetKeyValue();
    public void SetBoolValue();
    public void GetBoolValue();
    public void SetIUnknownValue();
    public void GetIUnknownValue();
    public void SetGuidValue(in PropertyKey key, in Guid value);
    [PreserveSig] public int GetGuidValue(in PropertyKey key, Guid* value);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("FD8878AC-D841-4D17-891C-E6829CDB6934")]
internal unsafe partial interface IPortableDeviceResources
{
    public void GetSupportedResources();
    public void GetResourceAttributes();
    public void GetStream(string objectId, in PropertyKey key, uint mode, uint* optimalBufferSize, out IStream stream);
}

[GeneratedComInterface, Guid("89B2E422-4F1B-4316-BCEF-A44AFEA83EB3")]
internal unsafe partial interface IPortableDevicePropVariantCollection
{
    public void GetCount();
    public void GetAt();
    public void Add(PropVariant* value);
}

/// <summary>IStream de COM (con ISequentialStream delante, en la misma tabla). Solo hasta Revert.</summary>
[GeneratedComInterface, Guid("0000000C-0000-0000-C000-000000000046")]
internal unsafe partial interface IStream
{
    [PreserveSig] public int Read(byte* buffer, uint count, uint* read);
    [PreserveSig] public int Write(byte* buffer, uint count, uint* written);
    public void Seek();
    public void SetSize();
    public void CopyTo();
    public void Commit(uint flags);
    public void Revert();
}

/// <summary>PROPVARIANT con lo que se usa: texto (VT_LPWSTR) y fecha (VT_DATE).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort Vt;
    public ushort Reserved1, Reserved2, Reserved3;
    public nint Value;
    public nint Value2;
}
