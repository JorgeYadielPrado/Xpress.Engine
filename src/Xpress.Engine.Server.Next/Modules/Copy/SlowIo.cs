using System.Globalization;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy;

/// <summary>Frena la copia para ver con calma lo que pasa. Solo si se pide: <c>XPRESS_DEMO_MBPS</c>, cada destino; <c>XPRESS_DEMO_READ_MBPS</c>, cada lectura.</summary>
internal sealed class SlowIo(double? readMbps, double? writeMbps) : IIoThrottle
{
    public static SlowIo? FromEnvironment() => (Rate("XPRESS_DEMO_READ_MBPS"), Rate("XPRESS_DEMO_MBPS")) is var (read, write) && (read ?? write) is not null ? new SlowIo(read, write) : null;

    public Task BeforeReadAsync(string path, int size) => WaitAsync(size, readMbps);

    public Task BeforeWriteAsync(TargetId target, int size) => WaitAsync(size, writeMbps);

    private static Task WaitAsync(int size, double? mbps) => mbps is { } rate ? Task.Delay(TimeSpan.FromSeconds(size / (rate * 1024 * 1024))) : Task.CompletedTask;

    private static double? Rate(string variable) =>
        double.TryParse(Environment.GetEnvironmentVariable(variable), CultureInfo.InvariantCulture, out var mbps) && mbps > 0 ? mbps : null;
}
