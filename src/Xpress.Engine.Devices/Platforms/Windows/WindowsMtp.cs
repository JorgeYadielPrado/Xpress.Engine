using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Xpress.Engine.Devices.Phones;

internal sealed unsafe partial class WindowsWpd
{
    /// <summary>Abre el teléfono para leer y escribir, compartido (el Explorador puede seguir mirándolo).</summary>
    public IMtpSession Open(string pnpId)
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
            client.SetUnsignedIntegerValue(Keys.ClientDesiredAccess, GenericRead | GenericWrite);
            client.SetUnsignedIntegerValue(Keys.ClientShareMode, FileShareReadWrite);
            device.Open(pnpId, client);
            return new WindowsMtpSession(device);
        }
        catch
        {
            Release(device);
            throw;
        }
        finally { Release(client); }
    }

    internal const uint GenericWrite = 0x40000000;
}

/// <summary>Una conexión con un teléfono por WPD. Quien la usa garantiza una llamada a la vez.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsMtpSession(IPortableDevice device) : IMtpSession
{
    private readonly IPortableDeviceContent _content = device.Content();
    private IPortableDeviceProperties? _properties;

    private IPortableDeviceProperties Properties => _properties ??= _content.Properties();

    public IReadOnlyList<MtpEntry> Children(string parentId, Action beat)
    {
        WindowsWpd.EnsureCom();
        var result = new List<MtpEntry>();
        foreach (var id in WindowsWpd.Children(_content, parentId))
        {
            if (Read(id) is { } entry)
            {
                result.Add(entry);
            }

            beat();
        }

        return result;
    }

    public MtpEntry? Entry(string objectId)
    {
        WindowsWpd.EnsureCom();
        try
        {
            return Read(objectId);
        }
        // El teléfono no tiene ese id (no se creó o ya no está); «ocupado» y lo demás siguen siendo errores.
        catch (COMException e) when (e.HResult is unchecked((int)0x80070490) or unchecked((int)0x80070002))
        {
            return null;
        }
    }

    private MtpEntry? Read(string id)
    {
        var values = Properties.GetValues(id, 0);
        try
        {
            var type = WindowsWpd.ReadGuid(values, Keys.ObjectContentType);
            var name = WindowsWpd.ReadString(values, Keys.ObjectOriginalFileName) ?? WindowsWpd.ReadString(values, Keys.ObjectName);
            if (name is null)
            {
                return null;
            }

            var folder = type == _contentTypeFolder || type == WindowsWpd.ContentTypeFunctionalObject;
            var length = folder ? 0 : (long)Math.Min(WindowsWpd.ReadUInt64(values, Keys.ObjectSize), long.MaxValue);
            return new MtpEntry(id, name, folder, length, ReadDate(values, Keys.ObjectDateModified));
        }
        finally { WindowsWpd.Release(values); }
    }

    public string CreateFolder(string parentId, string name)
    {
        WindowsWpd.EnsureCom();
        var values = NewValues();
        try
        {
            values.SetStringValue(Keys.ObjectParentId, parentId);
            values.SetStringValue(Keys.ObjectName, name);
            values.SetStringValue(Keys.ObjectOriginalFileName, name);
            values.SetGuidValue(Keys.ObjectContentType, _contentTypeFolder);
            values.SetGuidValue(Keys.ObjectFormat, _formatPropertiesOnly);
            nint id = 0;
            _content.CreateObjectWithPropertiesOnly(values, &id);
            return TakeString(id) ?? throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneFolderNotReturned, name);
        }
        finally { WindowsWpd.Release(values); }
    }

    public IMtpUpload CreateFile(string parentId, string name, long length, DateTime lastWriteUtc)
    {
        WindowsWpd.EnsureCom();
        var values = NewValues();
        try
        {
            values.SetStringValue(Keys.ObjectParentId, parentId);
            values.SetStringValue(Keys.ObjectName, name);
            values.SetStringValue(Keys.ObjectOriginalFileName, name);
            values.SetUnsignedLargeIntegerValue(Keys.ObjectSize, (ulong)length);
            values.SetGuidValue(Keys.ObjectContentType, _contentTypeGenericFile);
            values.SetGuidValue(Keys.ObjectFormat, _formatUnspecified);
            // La fecha del origen: muchos Android la ignoran y ponen la de su reloj.
            var date = new PropVariant { Vt = _vtDate, Value = (nint)BitConverter.DoubleToInt64Bits(lastWriteUtc.ToLocalTime().ToOADate()) };
            values.SetValue(Keys.ObjectDateModified, &date);
            uint optimal = 0;
            nint cookie = 0;
            _content.CreateObjectWithPropertiesAndData(values, out var stream, &optimal, &cookie);
            if (cookie != 0)
            {
                Marshal.FreeCoTaskMem(cookie);
            }

            return new Upload(stream, (int)Math.Min(optimal, int.MaxValue));
        }
        finally { WindowsWpd.Release(values); }
    }

    public void Rename(string objectId, string name)
    {
        WindowsWpd.EnsureCom();
        var values = NewValues();
        try
        {
            values.SetStringValue(Keys.ObjectOriginalFileName, name);
            nint results = 0;
            var hr = Properties.SetValues(objectId, values, &results);
            if (results != 0)
            {
                Marshal.Release(results);
            }

            if (hr < 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }
            // S_FALSE: el teléfono no dejó cambiarlo. No se puede dar el fichero por bueno.
            if (hr != 0)
            {
                throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneRenameRefused, name);
            }
        }
        finally { WindowsWpd.Release(values); }
    }

    public void Delete(string objectId)
    {
        WindowsWpd.EnsureCom();
        var ids = WindowsWpd.Create<IPortableDevicePropVariantCollection>(_clsidPropVariantCollection, typeof(IPortableDevicePropVariantCollection).GUID);
        var text = Marshal.StringToCoTaskMemUni(objectId);
        try
        {
            var item = new PropVariant { Vt = _vtLpwstr, Value = text };
            ids.Add(&item);   // la colección guarda su propia copia
            var hr = _content.Delete(_deleteWithRecursion, ids, null);
            if (hr < 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }
            // S_FALSE: el teléfono no lo borró (o no todo). Nunca se da por borrado.
            if (hr != 0)
            {
                throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneDeleteRefusedItem);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
            WindowsWpd.Release(ids);
        }
    }

    public IMtpDownload OpenFile(string objectId)
    {
        WindowsWpd.EnsureCom();
        var resources = _content.Transfer();
        try
        {
            uint optimal = 0;
            resources.GetStream(objectId, Keys.ResourceDefault, _stgmRead, &optimal, out var stream);
            return new Download(stream, (int)Math.Min(optimal, int.MaxValue));
        }
        finally { WindowsWpd.Release(resources); }
    }

    public byte[] Read(string objectId, int max)
    {
        using var file = OpenFile(objectId);
        var buffer = new byte[max];
        var total = 0;
        while (total < max && file.Read(buffer.AsSpan(total)) is > 0 and var read)
        {
            total += read;
        }

        return buffer.AsSpan(0, total).ToArray();
    }

    public void Cancel()
    {
        WindowsWpd.EnsureCom();
        device.Cancel();
    }

    public void Dispose()
    {
        // Si ya se desconectó, Close lanza; quien cierra lo da por cerrado igual (MtpPhone).
        try
        {
            device.Close();
        }
        finally
        {
            if (_properties is not null)
            {
                WindowsWpd.Release(_properties);
            }

            WindowsWpd.Release(_content);
            WindowsWpd.Release(device);
        }
    }

    private static IPortableDeviceValues NewValues() =>
        WindowsWpd.Create<IPortableDeviceValues>(WindowsWpd.ClsidPortableDeviceValues, typeof(IPortableDeviceValues).GUID);

    private static string? TakeString(nint text)
    {
        if (text == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally { Marshal.FreeCoTaskMem(text); }
    }

    private static DateTime? ReadDate(IPortableDeviceValues values, in PropertyKey key)
    {
        var value = new PropVariant();
        if (values.GetValue(key, &value) < 0 || value.Vt != _vtDate)
        {
            return null;
        }

        try
        {
            return DateTime.SpecifyKind(DateTime.FromOADate(BitConverter.Int64BitsToDouble(value.Value)), DateTimeKind.Local).ToUniversalTime();
        }
        catch (ArgumentException) { return null; }   // fecha imposible: no se sabe
    }

    private sealed class Upload(IStream stream, int optimal) : IMtpUpload
    {
        public int OptimalBufferSize => optimal;

        public void Write(ReadOnlySpan<byte> data)
        {
            fixed (byte* p = data)
            {
                var done = 0;
                while (done < data.Length)
                {
                    uint written = 0;
                    var hr = stream.Write(p + done, (uint)(data.Length - done), &written);
                    if (hr < 0)
                    {
                        Marshal.ThrowExceptionForHR(hr);
                    }

                    if (written == 0)
                    {
                        throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneDataRejected);
                    }

                    done += (int)written;
                }
            }
        }

        public void Commit() => stream.Commit(0);

        public void Revert() => stream.Revert();

        public void Dispose() => WindowsWpd.Release(stream);
    }

    private sealed class Download(IStream stream, int optimal) : IMtpDownload
    {
        public int OptimalBufferSize => optimal;

        public int Read(Span<byte> into)
        {
            WindowsWpd.EnsureCom();   // cada trozo puede venir de otro hilo
            uint read = 0;
            fixed (byte* p = into)
            {
                var hr = stream.Read(p, (uint)into.Length, &read);
                if (hr < 0)
                {
                    Marshal.ThrowExceptionForHR(hr);
                }
            }

            return (int)read;
        }

        public void Dispose() => WindowsWpd.Release(stream);
    }

    private const ushort _vtDate = 7;
    private const ushort _vtLpwstr = 31;
    private const uint _stgmRead = 0;
    private const uint _deleteWithRecursion = 1;
    private static readonly Guid _contentTypeFolder = new("27E2E392-A111-48E0-AB0C-E17705A05F85");
    private static readonly Guid _contentTypeGenericFile = new("0085E0A6-8D34-45D7-BC5C-447E59C73D48");
    private static readonly Guid _formatPropertiesOnly = new("30010000-AE6C-4804-98BA-C57B46965FE7");
    private static readonly Guid _formatUnspecified = new("30000000-AE6C-4804-98BA-C57B46965FE7");
    private static readonly Guid _clsidPropVariantCollection = new("08A99E2F-6D6D-4B80-AF5A-BAF2BCBE4CB9");
}
