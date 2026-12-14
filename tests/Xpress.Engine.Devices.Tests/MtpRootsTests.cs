using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// Las raíces de celulares que un diario guardó convertidas en carpeta (<c>…\mtp:\serie\almacén</c>) se
/// devuelven a <c>mtp://serie/almacén/</c>; lo demás no se toca.
/// </summary>
public sealed class MtpRootsTests
{
    [Theory]
    [InlineData(@"C:\WINDOWS\system32\mtp:\A1ECCFFF9B494770674FE7B53119284A\SID-%7B10001%2C%2C15926525952%7D",
        "mtp://A1ECCFFF9B494770674FE7B53119284A/SID-%7B10001%2C%2C15926525952%7D/")]
    [InlineData(@"C:\Users\HENRY & ILIANIVIS\AppData\Local\Xpress Copy\mtp:\2E62B395FBD0390D1699A248D7EEB6B1\SID-%7B20001%2C%2C55619596288%7D\",
        "mtp://2E62B395FBD0390D1699A248D7EEB6B1/SID-%7B20001%2C%2C55619596288%7D/")]
    [InlineData("/home/user/app/mtp:/SERIE/SID-1", "mtp://SERIE/SID-1/")]
    public void A_mangled_phone_root_is_repaired(string mangled, string expected) =>
        Assert.Equal(expected, MtpRoots.Repair(mangled));

    [Theory]
    [InlineData("mtp://SERIE/SID-1/")]
    [InlineData(@"E:\")]
    [InlineData(@"D:\Copias\mtp\SERIE\SID-1")]
    [InlineData("/Volumes/DATOS")]
    public void Any_other_root_is_left_alone(string root) => Assert.Same(root, MtpRoots.Repair(root));

    [Fact]
    public void A_journal_is_repaired_in_its_targets_and_its_moves()
    {
        var mangled = @"C:\WINDOWS\system32\mtp:\SERIE\SID-1";
        var id = Guid.NewGuid();
        var config = new JournalConfig(true, null, null, WriteMode.Buffered, VerifyMode.Size, true);
        var session = new JournalSession(DateTime.UtcNow,
            [new JournalTarget(id, mangled, new Dictionary<string, string>(), config, false, [], [], [])],
            [new JournalMove("/src/a.bin", 1, DateTime.UtcNow, SourceRemoval.Delete, false, null, [new JournalMoveLeg(id, "a.bin", false, mangled)])]);

        var repaired = MtpRoots.Repair(session);

        Assert.Equal("mtp://SERIE/SID-1/", repaired.Targets.Single().Root);
        Assert.Equal("mtp://SERIE/SID-1/", repaired.Moves!.Single().Legs.Single().Root);
        var clean = repaired;
        Assert.Same(clean, MtpRoots.Repair(clean));   // nada que reparar: el mismo
    }
}
