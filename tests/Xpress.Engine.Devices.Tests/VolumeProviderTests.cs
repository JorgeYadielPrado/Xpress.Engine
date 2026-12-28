using System.Diagnostics;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>Preguntar a los volúmenes: uno que no contesta o que falla es asunto solo suyo.</summary>
public sealed class VolumeProviderTests
{
    /// <summary>Dos raíces que existen en cualquier sistema: la del disco y la misma escrita de otra forma.</summary>
    private static readonly string _good = Path.GetPathRoot(Path.GetTempPath())!;
    private static readonly string _other = OperatingSystem.IsWindows() ? _good.ToLowerInvariant() + "." : _good + "./";

    private sealed class Volumes(string[] roots, Func<string, string> describe) : VolumeProvider
    {
        protected override IEnumerable<string> Mounted() => roots;

        protected override DeviceInfo? Describe(string root, string format, long total) =>
            new(root, root, describe(root), DeviceKind.External, DeviceBus.Usb, false, false, format, total, 0, null, DeviceIdentity.Empty);
    }

    [Fact]
    public void One_that_does_not_answer_holds_nobody_and_is_waited_for_only_once()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "En Windows no hay otra forma de nombrar la misma raíz.");
        using var answer = new ManualResetEventSlim();
        var provider = new Volumes([_good, _other], root =>
        {
            if (root == _other)
            {
                answer.Wait(TimeSpan.FromSeconds(30));
            }

            return "ok";
        })
        { AnswerLimit = TimeSpan.FromMilliseconds(500) };

        Assert.Equal([_good], provider.List().Select(d => d.Root));
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 3; i++)
        {
            Assert.Contains(provider.List(), d => d.Root == _good);
        }

        Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(500), $"se le volvió a esperar: {clock.Elapsed}");

        answer.Set();
        Assert.True(SpinWait.SpinUntil(() => provider.List().Count == 2, TimeSpan.FromSeconds(10)), "al contestar no salió");
    }

    [Fact]
    public void One_that_could_not_be_looked_at_is_listed_and_looked_at_again()
    {
        var asked = 0;
        var provider = new Volumes([_good], _ => ++asked == 1 ? throw new InvalidOperationException("no se deja") : "ya") { RetryAfter = TimeSpan.FromMilliseconds(50) };

        var first = Assert.Single(provider.List());
        Assert.Null(first.Label);
        Assert.Equal(DeviceBus.Unknown, first.Bus);

        Assert.True(SpinWait.SpinUntil(() => provider.List()[0].Label == "ya", TimeSpan.FromSeconds(10)), "no se volvió a mirar");
        provider.List();
        Assert.Equal(2, asked);   // sabido qué es, no se le pregunta más mientras siga montado
    }

    // Dos memorias iguales: sale una y entra la otra en la misma letra entre dos vueltas.
    [Fact]
    public void Another_one_as_big_in_the_same_place_is_not_the_first()
    {
        var provider = new Swapped(_good) { Inside = 1 };
        Assert.Equal("1", Assert.Single(provider.List()).Label);
        provider.Inside = 2;
        Assert.Equal("2", Assert.Single(provider.List()).Label);
    }

    private sealed class Swapped(string root) : VolumeProvider
    {
        public uint Inside { get; set; }

        protected override IEnumerable<string> Mounted() => [root];

        protected override VolumeSize? Measure(string root) => new(1000, 500, "exFAT", Inside);

        protected override DeviceInfo? Describe(string root, string format, long total) =>
            new($"{Inside}", root, $"{Inside}", DeviceKind.Memory, DeviceBus.Usb, true, false, format, total, 0, null, DeviceIdentity.Empty);
    }
}
