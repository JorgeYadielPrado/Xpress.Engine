using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// La marca de sesión se queda en el dispositivo al terminar y vale un tiempo: un dispositivo que
/// ocupa la ruta de otro nunca hereda su sesión, y uno que vuelve con su marca sigue con ella.
/// </summary>
public sealed class SessionMarkerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string MakeShow(TempDir src, int files = 3)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", 100_000, seed: i + 1);
        return Path.Combine(src.Path, "Show");
    }

    /// <summary>Quita el dispositivo de su ruta (se lo lleva a otra carpeta) y pone otro vacío en ella.</summary>
    private static string Swap(TempDir dst)
    {
        var away = dst.Path + ".fuera";
        Directory.Move(dst.Path, away);
        Directory.CreateDirectory(dst.Path);
        return away;
    }

    private static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == SessionMarker.FileName) continue;
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
        }
    }

    [Fact]
    public async Task Another_device_in_the_same_path_after_finishing_never_gets_the_old_session()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);
        var identity = DeviceIdentity.Of(("Model", "USB DISK"));
        await using var engine = CopyEngine.Create();
        var a = engine.AddTarget(dst.Path, identity: identity);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(a.SessionId, SessionMarker.Read(dst.Path));

        // Otra memoria igual, con la misma tirada, ocupa la ruta antes de notar la desconexión.
        var away = Swap(dst);
        try
        {
            CopyTree(away, dst.Path);
            var b = engine.AddTarget(dst.Path, identity: identity);

            Assert.NotSame(a, b);
            Assert.NotEqual(a.SessionId, b.SessionId);
            Assert.False(a.IsConnected);
            Assert.Empty(b.GetDelivered());
            Assert.Equal(3, a.GetDelivered().Count);   // la sesión de antes sigue con lo suyo
        }
        finally { Directory.Delete(away, recursive: true); }
    }

    [Fact]
    public async Task A_device_with_the_same_files_and_identity_but_no_marker_is_not_taken_for_the_old_one()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var other = new TempDir("other");
        var show = MakeShow(src);
        var identity = DeviceIdentity.Of(("Model", "USB DISK"));
        await using var engine = CopyEngine.Create();
        var a = engine.AddTarget(dst.Path, identity: identity);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);

        var away = Swap(dst);
        try
        {
            await WaitUntilAsync(() => !a.IsConnected, "a se da por desconectado");
            // En otra ruta, una memoria con los mismos ficheros y datos, sin marca: no es «a».
            CopyTree(away, other.Path);
            var b = engine.AddTarget(other.Path, identity: identity);
            Assert.NotSame(a, b);
            Assert.False(a.IsConnected);
        }
        finally { Directory.Delete(away, recursive: true); }
    }

    [Fact]
    public async Task The_same_device_coming_back_after_finishing_reattaches_by_its_marker()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);
        await using var engine = CopyEngine.Create();
        await using var log = await EventLog.StartAsync(engine);
        var a = engine.AddTarget(dst.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);

        var away = dst.Path + ".fuera";
        Directory.Move(dst.Path, away);
        await WaitUntilAsync(() => !a.IsConnected, "a se da por desconectado");
        Directory.Move(away, dst.Path);

        Assert.Same(a, engine.AddTarget(dst.Path));
        Assert.True(a.IsConnected);
        Assert.Equal(3, a.GetDelivered().Count);
    }

    [Fact]
    public async Task A_valid_marker_from_another_run_keeps_its_session_and_an_expired_one_does_not()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);
        Guid first;
        await using (var engine = CopyEngine.Create())
        {
            var a = engine.AddTarget(dst.Path);
            await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
            first = a.SessionId;
        }
        Assert.Equal(first, SessionMarker.Read(dst.Path));

        // Otro arranque, dentro del plazo: sigue con esa sesión y lo avisa.
        await using (var engine = CopyEngine.Create())
        await using (var log = await EventLog.StartAsync(engine))
        {
            var again = engine.AddTarget(dst.Path);
            Assert.Equal(first, again.SessionId);
            await log.WaitForAsync(e => e is SessionFound f && f.SessionId == first && f.TargetId == again.Id);
        }

        // Pasado el plazo (24 h por defecto), entra como nuevo.
        File.SetLastWriteTimeUtc(SessionMarker.PathIn(dst.Path), DateTime.UtcNow.AddDays(-2));
        await using (var engine = CopyEngine.Create())
        {
            var fresh = engine.AddTarget(dst.Path);
            Assert.NotEqual(first, fresh.SessionId);
        }
    }

    [Fact]
    public async Task Resetting_the_session_forgets_what_was_delivered_and_rewrites_the_marker()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);
        await using var engine = CopyEngine.Create();
        var a = engine.AddTarget(dst.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
        var old = a.SessionId;

        var fresh = a.ResetSession();

        Assert.NotEqual(old, fresh);
        Assert.Equal(fresh, a.SessionId);
        Assert.Equal(fresh, SessionMarker.Read(dst.Path));
        Assert.Empty(a.GetDelivered());
        Assert.Empty(a.WorkList.GetItems());
        var stats = engine.GetSnapshot().Targets.Single();
        Assert.Equal((0, 0), (stats.FilesDone, stats.FilesTotal));
        Assert.True(File.Exists(Path.Combine(dst.Path, "Show", "e0.bin")));   // los ficheros siguen ahí
    }

    [Fact]
    public async Task Resetting_the_session_is_refused_while_there_is_work()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src);
        await using var engine = CopyEngine.Create();
        var a = engine.AddTarget(dst.Path);
        a.Pause();
        var job = engine.Copy([show], [a]);
        await job.WhenPlanned.WaitAsync(Timeout, Ct);

        Assert.Throws<InvalidOperationException>(() => a.ResetSession());

        a.Resume();
        await job.Completion.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task Copying_a_device_to_another_never_copies_its_marker()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        using var other = new TempDir("other");
        var show = MakeShow(src);
        await using var engine = CopyEngine.Create();
        var a = engine.AddTarget(usb.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);

        // Se tira la memoria entera (su raíz) a otro dispositivo.
        var b = engine.AddTarget(other.Path);
        await engine.Copy([usb.Path], [b]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(b.SessionId, SessionMarker.Read(other.Path));
        Assert.DoesNotContain(Directory.EnumerateFiles(other.Path, SessionMarker.FileName, SearchOption.AllDirectories),
            f => Path.GetDirectoryName(f) != other.Path);
    }

    [Fact]
    public async Task A_marker_dropped_on_its_own_is_never_copied_in_any_way()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        using var other = new TempDir("other");
        var show = MakeShow(src);
        await using var engine = CopyEngine.Create();
        var a = engine.AddTarget(usb.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
        // Otro «.xpress-session» cualquiera, también en una subcarpeta del origen.
        File.WriteAllText(Path.Combine(show, SessionMarker.FileName), "otra");

        var b = engine.AddTarget(other.Path);
        // Tirada suelta: la marca de la memoria y la del origen; solo esas.
        var result = await engine.Copy([SessionMarker.PathIn(usb.Path), Path.Combine(show, SessionMarker.FileName)], [b]).Completion.WaitAsync(Timeout, Ct);
        // Y en una tirada de carpeta.
        await engine.Copy([show], [b]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, result.Failed);
        Assert.Equal(b.SessionId, SessionMarker.Read(other.Path));
        Assert.Equal([SessionMarker.PathIn(other.Path)], Directory.EnumerateFiles(other.Path, SessionMarker.FileName, SearchOption.AllDirectories));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }
}
