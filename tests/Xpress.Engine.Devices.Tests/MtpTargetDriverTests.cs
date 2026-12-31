using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// El driver MTP contra un teléfono falso a nivel de WPD (<see cref="FakeMtpPhone"/>): mirar, crear y borrar en él, y cuándo lo suelta.
/// Copiar con él se prueba con el motor (<c>RealPhoneDriverTests</c>) y explorarlo, con el explorador (<c>PhoneTests</c>).
/// </summary>
public sealed class MtpTargetDriverTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (MtpDeviceProvider Provider, MtpTargetDriver Driver) Connect(FakeMtpPhone phone, TimeSpan? idleClose = null, TimeSpan? phoneWait = null)
    {
        var provider = new MtpDeviceProvider(phone, phone)
        {
            IdleClose = idleClose ?? TimeSpan.FromSeconds(2),
            InfoInterval = TimeSpan.Zero,    // cada repaso vuelve a leerlo (si puede)
            RetryInterval = TimeSpan.Zero,
            PhoneWait = phoneWait ?? TimeSpan.FromSeconds(30),
        };
        provider.Refresh();
        var root = Assert.Single(provider.List()).Root;
        Assert.Equal(FakeMtpPhone.Root, root);
        return (provider, provider.DriverFor(root)!);
    }

    private static async Task PutAsync(MtpTargetDriver driver, string path, int length, Action? middle = null)
    {
        var part = driver.Start(new DriverWrite(path, length, DateTime.UtcNow, WriteMode.Buffered), _ => { });
        await part.WriteAsync(new byte[length / 2], 0, Ct);
        middle?.Invoke();
        await part.WriteAsync(new byte[length - length / 2], length / 2, Ct);
        await part.CompleteAsync();
    }

    // Abierta, Windows no deja que otros programas (el Explorador) lo usen.
    [Fact]
    public async Task The_connection_stays_open_between_files_and_closes_once_it_is_unused()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone, idleClose: TimeSpan.FromMilliseconds(500));
        var before = phone.Opened;
        for (var i = 0; i < 5; i++)
        {
            await PutAsync(driver, $"Show/e{i}.bin", 100_000);
        }

        Assert.Equal(before + 1, phone.Opened);
        for (var limit = DateTime.UtcNow.AddSeconds(30); phone.OpenNow != 0; await Task.Delay(20, Ct))
        {
            Assert.True(DateTime.UtcNow < limit, "no se cierra");
        }

        Assert.Equal(5, driver.List("Show")!.Count);   // mirar otra vez lo abre
        Assert.Equal(before + 2, phone.Opened);
        Assert.Empty(phone.Violations);
    }

    // Al fallar soltó el teléfono, y para quitar lo suyo lo vuelve a pedir: nunca habla con él mientras lo tiene otro.
    [Fact]
    public async Task A_file_that_could_not_be_finished_is_cleaned_only_with_the_phone_in_hand()
    {
        var phone = new FakeMtpPhone { BusyRenames = 5 };
        var (_, driver) = Connect(phone, phoneWait: TimeSpan.FromMilliseconds(100));
        var part = driver.Start(new DriverWrite("a.bin", 10, DateTime.UtcNow, WriteMode.Buffered), _ => { });
        await part.WriteAsync(new byte[10], 0, Ct);
        var busy = await Assert.ThrowsAsync<ReasonException>(async () => await part.CompleteAsync());
        Assert.Equal(ReasonCode.DeviceBusy, busy.Code);

        using (driver.Phone.Enter(FakeMtpPhone.PnpId, TimeSpan.FromSeconds(1)))
        {
            Assert.False(await part.AbortAsync());
            Assert.Equal(part.Path, Assert.Single(phone.Files).Key);
        }

        Assert.True(await part.AbortAsync());
        Assert.Empty(phone.Files);
        using var free = driver.Phone.TryEnter(FakeMtpPhone.PnpId);
        Assert.NotNull(free);
    }

    [Fact]
    public async Task Browsing_while_uploading_shows_what_was_seen_or_says_it_is_busy_and_never_cuts_the_file()
    {
        var phone = new FakeMtpPhone();
        phone.Put("Fotos/a.jpg", new byte[10]);
        var (_, driver) = Connect(phone);
        var live = driver.Browse("Fotos");
        Assert.Equal((false, false, "Fotos/a.jpg"), (live.IsOld, live.IsBusy, Assert.Single(live.Entries!).Path));

        await PutAsync(driver, "Show/e0.bin", 100_000, () =>
        {
            var seen = driver.Browse("Fotos");
            Assert.Equal((true, false, "Fotos/a.jpg"), (seen.IsOld, seen.IsBusy, Assert.Single(seen.Entries!).Path));
            var never = driver.Browse("Nunca");
            Assert.True(never is { IsBusy: true, Entries: null });
        });

        driver.WriteMarker(Guid.NewGuid());
        Assert.Equal(["Fotos", "Show"], driver.Browse("").Entries!.Select(e => e.Path).Order());   // la marca no se enseña
        Assert.False(driver.Browse("Show").IsOld);
        Assert.Equal(100_000, phone.Files["Show/e0.bin"].Length);
        Assert.Equal(0, phone.Reverts);
        Assert.Empty(phone.Violations);
    }

    // Mientras se lee un fichero, el teléfono es suyo: lo demás oye «ocupado» y no lo corta.
    [Fact]
    public void A_file_is_read_in_order_and_the_phone_is_its_own_until_it_is_closed()
    {
        var phone = new FakeMtpPhone();
        var data = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();
        phone.Put("DCIM/Camera/a.jpg", data);
        phone.Put("DCIM/Camera/.oculto/b.jpg", new byte[10]);
        var (_, driver) = Connect(phone, phoneWait: TimeSpan.FromMilliseconds(100));
        IDriverSource source = driver;
        Assert.True(source.Find("")!.IsFolder);
        Assert.True(source.Find("DCIM/Camera")!.IsFolder);
        Assert.Null(source.Find("DCIM/no está"));
        Assert.Equal(["DCIM/Camera", "DCIM/Camera/a.jpg"], source.Inside("DCIM", e => !e.Path.EndsWith(".oculto", StringComparison.Ordinal), (_, _) => { }).Select(e => e.Path).Order());

        using (var reading = source.Open("DCIM/Camera/a.jpg"))
        {
            Assert.Equal(new DriverFile(100_000, new DateTime(2024, 3, 9, 12, 0, 0, DateTimeKind.Utc)), reading.Look());
            var read = new byte[data.Length];
            var at = 0;
            while (reading.Read(read.AsMemory(at), at) is > 0 and var got)
            {
                at += got;
                Assert.Null(driver.Phone.TryEnter(FakeMtpPhone.PnpId));
            }

            Assert.Equal(data, read);
            Assert.Throws<IOException>(() => reading.Read(new byte[10], 5));
        }

        Assert.False(phone.IsReading);
        using (driver.Phone.TryEnter(FakeMtpPhone.PnpId))
        {
        }

        Assert.Throws<FileNotFoundException>(() => source.Open("DCIM/no está.jpg"));
        phone.Unplug();
        Assert.ThrowsAny<Exception>(() => source.Open("DCIM/Camera/a.jpg"));
        phone.Plug();
        Assert.Empty(phone.Violations);
    }

    // El motor deja la lectura (cancelar, no contesta) sin esperar a que vuelva: el teléfono se suelta cuando vuelve, no antes.
    [Fact]
    public async Task Closing_in_the_middle_of_a_read_lets_go_of_the_phone_when_it_returns()
    {
        var phone = new FakeMtpPhone();
        phone.Put("a.jpg", new byte[1_000]);
        var (_, driver) = Connect(phone);
        using var go = new ManualResetEventSlim();
        using var inside = new ManualResetEventSlim();
        phone.BeforeRead = (_, _) =>
        {
            inside.Set();
            go.Wait(TimeSpan.FromSeconds(30));
        };
        var reading = ((IDriverSource)driver).Open("a.jpg");
        var read = Task.Run(() => reading.Read(new byte[1_000], 0), Ct);
        Assert.True(inside.Wait(TimeSpan.FromSeconds(30), Ct));
        reading.Dispose();
        Assert.Null(driver.Phone.TryEnter(FakeMtpPhone.PnpId));
        go.Set();
        await read;
        using var free = driver.Phone.TryEnter(FakeMtpPhone.PnpId);
        Assert.NotNull(free);
        Assert.False(phone.IsReading);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task Renaming_and_deleting_folders_never_leaves_stale_ids_for_the_copy()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        await PutAsync(driver, "Show/Extras/e0.bin", 1_000);
        driver.Move("Show", "Serie");   // el teléfono le da otro id
        Assert.Null(driver.Entry("Show"));
        Assert.True(driver.Entry("Serie")!.IsFolder);
        Assert.Throws<NotSupportedException>(() => driver.Move("Serie/Extras", "Otra/Extras"));
        await PutAsync(driver, "Show/Extras/e0.bin", 2_000);
        Assert.Equal((1_000, 2_000), (phone.Files["Serie/Extras/e0.bin"].Length, phone.Files["Show/Extras/e0.bin"].Length));

        driver.Delete("Serie");   // con lo de dentro
        driver.Delete("Show/Extras");
        Assert.Empty(phone.Files);
        await PutAsync(driver, "Show/Extras/e0.bin", 3_000);
        Assert.Equal(["Show/Extras", "Show/Extras/e0.bin"], driver.List("Show", recursive: true)!.Select(e => e.Path));
        Assert.Equal((1L << 39, 1L << 40), driver.Space());
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public void Without_the_phone_listed_it_is_not_there_like_an_unplugged_disk()
    {
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);
        phone.Unplug();
        provider.Refresh();
        Assert.False(driver.RootExists());
        Assert.False(driver.TryReadMarker(out _), "no está: su marca no se sabe");
        Assert.False(driver.DeletePart("Show/e0.bin.xpart"));
        Assert.Null(driver.FreeSpace());
        Assert.Equal(ReasonCode.TargetDisconnected, Assert.Throws<ReasonException>(() => driver.Stat(["a"])).Code);
    }

    // Recién colgado se da por ausente un rato, aunque siga en la lista: decir entonces que no tiene marca lo haría pasar por otro celular.
    [Fact]
    public async Task A_phone_that_just_hung_does_not_say_it_has_no_marker()
    {
        var phone = new FakeMtpPhone();
        var provider = new MtpDeviceProvider(phone, phone) { Watchdog = TimeSpan.FromMilliseconds(100) };
        provider.Refresh();
        var driver = provider.DriverFor(FakeMtpPhone.Root)!;
        var session = Guid.NewGuid();
        driver.WriteMarker(session);
        Assert.True(driver.TryReadMarker(out var marker) && marker == session);

        phone.Hang();
        await Assert.ThrowsAnyAsync<Exception>(() => PutAsync(driver, "Show/e0.bin", 2_000));

        Assert.Single(provider.List());
        Assert.False(driver.RootExists());
        Assert.False(driver.TryReadMarker(out _));
    }

    [Fact]
    public void A_phone_that_will_not_delete_a_full_folder_gets_it_emptied_first()
    {
        var phone = new FakeMtpPhone { NoRecursiveDelete = true };
        var (_, driver) = Connect(phone);
        driver.CreateFolder("Show");
        driver.CreateFolder("Show/Extras");
        Assert.NotNull(driver.List("", recursive: true, hidden: false));
        phone.Put("Show/a.bin", [1, 2, 3]);
        phone.Put("Show/Extras/b.bin", [4, 5]);

        driver.Delete("Show");

        Assert.Null(driver.Entry("Show"));
        Assert.Empty(phone.Files);
    }

    [Fact]
    public void A_delete_the_phone_refuses_is_an_error_never_a_silent_success()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        driver.CreateFolder("Show");
        phone.Put("Show/a.bin", [1, 2, 3]);
        phone.RefusesDeletes = true;

        Assert.Throws<IOException>(() => driver.Delete("Show/a.bin"));
        Assert.Throws<IOException>(() => driver.Delete("Show"));
        Assert.Single(phone.Files);
    }

    [Fact]
    public void Deleting_from_the_explorer_waits_out_a_busy_phone_and_sees_what_changed_outside()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        driver.CreateFolder("Show");
        Assert.NotNull(driver.List("", recursive: false, hidden: false));   // lo visto: la carpeta está
        phone.BusyDeletes = 8;   // más de lo que aguanta una operación normal
        driver.Delete("Show");
        Assert.Equal(0, phone.BusyDeletes);
        Assert.Null(driver.Entry("Show"));
    }

    // Tras crear una carpeta el teléfono puede estar un rato ocupado: mirar aguanta lo mismo que borrar.
    [Fact]
    public void A_busy_phone_does_not_fail_what_the_user_asks_when_it_looks_first()
    {
        const int Many = 7;   // más de lo que aguanta una operación normal
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        phone.Put("Fotos/a.jpg", [1]);
        driver.CreateFolder("Show");
        phone.BusyReads = Many;
        driver.Delete("Show");
        Assert.Equal(0, phone.BusyReads);
        phone.BusyReads = Many;
        Assert.Single(driver.List("Fotos", recursive: false, hidden: false)!);   // aún no se había mirado
        Assert.Equal(0, phone.BusyReads);
    }

    /// <summary>Un borrado que el teléfono no hace a la primera se vuelve a probar antes de darlo por fallido.</summary>
    [Fact]
    public void A_delete_the_phone_ignores_once_is_retried_and_one_it_always_refuses_still_fails()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        phone.Put("Fotos/a.jpg", [1, 2, 3]);
        phone.Put("Fotos/b.jpg", [4, 5, 6]);

        phone.IgnoredDeletes = 2;   // dos veces «hecho» sin borrar: al tercero, borrado
        driver.Delete("Fotos/a.jpg");
        Assert.Null(driver.Entry("Fotos/a.jpg"));

        phone.RefusesDeletes = true;   // siempre que no: falla, con su razón
        var refused = Assert.Throws<IOException>(() => driver.Delete("Fotos/b.jpg"));
        Assert.NotNull(DeviceTexts.ProblemOf(refused));
        Assert.NotNull(driver.Entry("Fotos/b.jpg"));
    }

    [Fact]
    public void Creating_a_folder_the_phone_refuses_or_does_not_keep_is_a_clear_error_never_a_silent_success()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);

        phone.ComCreateFailures = 1;
        var refused = Assert.Throws<IOException>(() => driver.CreateFolder("Nueva"));
        Assert.Equal(PhoneProblem.PhoneCreateFailed, DeviceTexts.ProblemOf(refused));
        Assert.Null(driver.Entry("Nueva"));

        phone.FoldersVanish = true;
        var gone = Assert.Throws<IOException>(() => driver.CreateFolder("Nueva"));
        Assert.Equal(PhoneProblem.PhoneFolderNotCreated, DeviceTexts.ProblemOf(gone));

        phone.FoldersVanish = false;
        driver.CreateFolder("Nueva");
        Assert.True(driver.Entry("Nueva")!.IsFolder);
    }

    [Fact]
    public void Creating_a_folder_asks_the_phone_for_it_alone_and_never_reads_its_parent_again()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        phone.Put("Fotos/a.jpg", [1]);
        Assert.Single(driver.Browse("Fotos").Entries!);

        var before = phone.FolderLists;
        driver.CreateFolder("Fotos/Nueva");
        driver.CreateFolder("Fotos/Nueva/Dentro");   // la recién creada se sabe vacía: tampoco se lee

        Assert.Equal(before, phone.FolderLists);
        Assert.Contains(driver.Browse("Fotos").Entries!, e => e is { Path: "Fotos/Nueva", IsFolder: true });
        Assert.True(driver.Entry("Fotos/Nueva/Dentro")!.IsFolder);
        var taken = Assert.Throws<IOException>(() => driver.CreateFolder("Fotos/Nueva"));
        Assert.Equal(PhoneProblem.PhoneNameTaken, DeviceTexts.ProblemOf(taken));
    }

    [Fact]
    public void Only_phone_roots_get_a_driver_and_always_the_same_one()
    {
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);
        Assert.Same(driver, provider.DriverFor(FakeMtpPhone.Root));
        Assert.Null(provider.DriverFor("/Volumes/USB"));
        Assert.Null(provider.DriverFor(@"E:\"));
        Assert.Null(new MtpDeviceProvider(phone).DriverFor(FakeMtpPhone.Root));   // sin conector, solo lista
    }
}
