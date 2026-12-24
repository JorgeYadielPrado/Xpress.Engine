using System.Security.Cryptography;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>Lee ficheros enteros, uno tras otro, para sumarlos o compararlos. Uno por cada cosa que se pide: reutiliza su memoria.</summary>
internal sealed class ContentReader
{
    private byte[] _one = [], _other = [];

    /// <summary>La suma de lo que tiene dentro, en hexadecimal.</summary>
    /// <param name="read">Cada vez que se lee un trozo, cuánto.</param>
    /// <param name="upTo">Solo el principio, para descartar rápido.</param>
    public async Task<string> HashAsync(Device device, string path, HashAlgorithmName kind, Action<int>? read, CancellationToken cancel, int? upTo = null)
    {
        using var hash = IncrementalHash.CreateHash(kind);
        using var content = await device.OpenContentAsync(path).ConfigureAwait(false);
        if (upTo is { } start)
        {
            var head = new byte[start];
            hash.AppendData(head, 0, await content.ReadAsync(head, cancel).ConfigureAwait(false));
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        Prepare();
        var count = await content.ReadAsync(_one, cancel).ConfigureAwait(false);
        while (count > 0)
        {
            // Mientras se suma un trozo se lee el siguiente.
            var next = count == _one.Length ? content.ReadAsync(_other, cancel) : Task.FromResult(0);
            hash.AppendData(_one, 0, count);
            read?.Invoke(count);
            count = await next.ConfigureAwait(false);
            (_one, _other) = (_other, _one);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Si dos ficheros tienen lo mismo, byte a byte. Para en la primera diferencia.</summary>
    public async Task<bool> AreSameAsync(Device leftDevice, string left, Device rightDevice, string right, Action<int> read, CancellationToken cancel)
    {
        Prepare();
        using var one = await leftDevice.OpenContentAsync(left).ConfigureAwait(false);
        using var other = await rightDevice.OpenContentAsync(right).ConfigureAwait(false);
        while (true)
        {
            var counts = await Task.WhenAll(one.ReadAsync(_one, cancel), other.ReadAsync(_other, cancel)).ConfigureAwait(false);
            if (counts[0] != counts[1] || !_one.AsSpan(0, counts[0]).SequenceEqual(_other.AsSpan(0, counts[1])))
            {
                return false;
            }

            read(counts[0]);
            if (counts[0] < _one.Length)
            {
                return true;
            }
        }
    }

    private void Prepare()
    {
        if (_one.Length > 0)
        {
            return;
        }

        (_one, _other) = (GC.AllocateUninitializedArray<byte>(Content.Chunk), GC.AllocateUninitializedArray<byte>(Content.Chunk));
    }
}
