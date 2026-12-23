using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using System.Collections.Concurrent;
using Xpress.Engine.Devices;
using Xpress.Engine.Devices.Tests;
using static Xpress.Engine.Copy.Next.Tests.Phones.PhoneKit;

namespace Xpress.Engine.Copy.Next.Tests.Phones;

/// <summary>
/// El driver MTP de verdad, el que habla con un celular en Windows, con el motor nuevo: debajo hay un teléfono de mentira que contesta
/// como Windows (<see cref="FakeMtpPhone"/>). Del motor viejo: <c>MtpTargetDriverTests</c>, lo que es de copiar.
/// </summary>
public sealed class RealPhoneDriverTests
{
    private static (MtpDeviceProvider Provider, MtpTargetDriver Driver) Connect(FakeMtpPhone phone, TimeSpan? watchdog = null, TimeSpan? phoneWait = null)
    {
        var provider = new MtpDeviceProvider(phone, phone)
        {
            IdleClose = TimeSpan.FromSeconds(2),
            Watchdog = watchdog ?? TimeSpan.FromSeconds(60),
            PhoneWait = phoneWait ?? TimeSpan.FromSeconds(30),
            HungPause = TimeSpan.FromMilliseconds(500),
            InfoInterval = TimeSpan.Zero,
            RetryInterval = TimeSpan.Zero,
        };
        provider.Refresh();
        return (provider, (MtpTargetDriver)provider.DriverFor(FakeMtpPhone.Root)!);
    }

    private static void Ok(string show, FakeMtpPhone phone)
    {
        SameTree(show, phone.Files);
        Assert.Empty(phone.Violations);
    }

    private static Action<string, long> Once(FakeMtpPhone phone, long written, int files, Action act)
    {
        var once = 0;
        return (_, bytes) =>
        {
            if (bytes >= written && phone.Files.Count >= files && Interlocked.Exchange(ref once, 1) == 0) act();
        };
    }

    [Fact]
    public async Task It_keeps_the_contract_of_a_driver() => Assert.Empty(await DriverContract.BrokenAsync(() => new OldDriver(Connect(new FakeMtpPhone()).Driver)));

    [Fact]
    public async Task It_gets_every_file_and_the_list_never_asks_it_meanwhile()
    {
        using var src = new TempDir("src");
        var show = Show(src, 6, 400_000);
        var phone = new FakeMtpPhone();
        phone.Put("Show/e0.bin", [1, 2, 3]);   // uno de antes: se cambia por el nuevo
        var (provider, driver) = Connect(phone);
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(new OldDriver(driver), Small);
        var opened = phone.Opened;
        var job = engine.Copy([show], [target]);
        while (!job.Completion.IsCompleted)
        {
            provider.Refresh();   // en la app, cada 2 s
            Assert.True(await target.IsConnectedAsync());
            await Task.Delay(5, Ct);
        }

        Assert.Equal((6, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        Assert.Equal(0, phone.ReadsWhileBusy);
        Assert.InRange(phone.Opened, opened, opened + 1);   // no se cierra entre ficheros
        Assert.True(phone.HasMarker);
        Ok(show, phone);
    }

    // Lo tiene cogido el explorador, o contesta «ocupado» mucho rato: los ficheros esperan su turno, sin gastar intentos.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_it_is_busy_files_wait_their_turn(bool explorer)
    {
        using var src = new TempDir("src");
        var show = Show(src, 3, 100_000);
        var phone = explorer ? new FakeMtpPhone() : new FakeMtpPhone { BusyCreates = 12, BusyRenames = 12 };
        var (_, driver) = Connect(phone, phoneWait: TimeSpan.FromMilliseconds(100));
        await using var engine = NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(new OldDriver(driver), Small);
        var lease = explorer ? driver.Phone.Enter(FakeMtpPhone.PnpId, Limit) : null;
        var job = engine.Copy([show], [target]);
        if (explorer)
        {
            await UntilAsync(() => log.OfType<FileRequeued>().Any(), "espera su turno");
            await Task.Delay(1000, Ct);
            lease!.Dispose();
        }

        Assert.Equal((3, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        Assert.Empty(log.OfType<FileRetrying>());
        Assert.InRange(log.OfType<FileRequeued>().Count(e => e.Code == ReasonCode.DeviceBusy), explorer ? 1 : 0, 3);   // un aviso por fichero, no uno por vuelta
        Ok(show, phone);
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_half_written()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 1_000_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(new OldDriver(driver), Small);
        phone.BeforeWrite = Once(phone, 256 * 1024, 1, target.Cancel);
        var result = await engine.Copy([show], [target]).Ends();
        Assert.True(result.Cancelled > 0);
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        foreach (var (path, data) in phone.Files) Assert.Equal(File.ReadAllBytes(Path.Combine(src.Path, path)), data);
        Assert.Empty(phone.Violations);
    }

    // La lista aún no sabe que se quitó: lo nota al escribir.
    [Fact]
    public async Task Pulling_the_cable_waits_and_finishes_when_it_comes_back()
    {
        using var src = new TempDir("src");
        var show = Show(src, 5, 600_000);
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);
        await using var engine = NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(new OldDriver(driver), Small);
        phone.BeforeWrite = Once(phone, 256 * 1024, 2, phone.Unplug);
        var job = engine.Copy([show], [target]);
        await UntilAsync(async () => !await target.IsConnectedAsync(), "desconectado");
        Assert.False(job.Completion.IsCompleted);
        phone.Plug();
        provider.Refresh();
        Assert.Equal((5, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        Assert.Empty(log.OfType<FileRetrying>());
        await UntilAsync(() => !HasPartials(phone.Files), "el parcial de antes se quita al volver");
        Ok(show, phone);
    }

    // El driver corta él la llamada colgada, y se sigue.
    [Fact]
    public async Task A_hung_call_is_cut_and_the_copy_finishes()
    {
        using var src = new TempDir("src");
        var show = Show(src, 3, 400_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone, watchdog: TimeSpan.FromMilliseconds(400));
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(new OldDriver(driver), Small);
        phone.BeforeWrite = Once(phone, 128 * 1024, 1, phone.Hang);
        Assert.Equal((3, 0), (await engine.Copy([show], [target]).Ends()) is var r ? (r.Completed, r.Failed) : default);
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        Ok(show, phone);
    }

    // Dejarlo como el origen: lo que sobra se borra, lo que falta se copia, y lo de fuera de la carpeta no se toca.
    [Fact]
    public async Task A_mirror_deletes_what_is_not_in_the_source()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 50_000);
        var phone = new FakeMtpPhone();
        phone.Put("Show/viejo.bin", [1, 2, 3]);
        phone.Put("Show/Otra/viejo.bin", [1, 2, 3]);
        phone.Put("Fotos/mia.jpg", [9]);
        var (_, driver) = Connect(phone);
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(new OldDriver(driver), Small);
        var options = new CopyOptions { Mode = CopyMode.Mirror };
        var plan = Assert.Single(await engine.Preview.PlanSyncAsync([show], [target], options, Ct));
        Assert.Equal(2, plan.Delete.Count);
        Assert.Empty(plan.Move);
        Assert.Equal(3, phone.Files.Count);   // mirar no tocó nada
        var result = await engine.Copy([show], [target], options).Ends();
        Assert.Equal((4, 0), (result.Completed, result.Failed));
        var files = phone.Files;
        Assert.True(files.Remove("Fotos/mia.jpg"));
        SameTree(show, files);
        Assert.Empty(phone.Violations);
    }
}
