using System.Globalization;
using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Un teléfono cuya raíz no es una carpeta (<c>mtp://…</c>) en una copia retomada del diario, y uno que
/// deja de atender a mitad aunque el sistema aún lo vea: nunca se le inventa una ruta de este equipo ni
/// se gastan reintentos mientras no está.
/// </summary>
public sealed class PhoneSessionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string PhoneRoot = "mtp://C541A071A56940888C793D0605DC0B16/SID-%7B10001%2C%2C115229929472%7D/";

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    private static string MakeShow(TempDir src, int files, int size)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", size, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    private static void SameTree(string sourceRoot, FakeMtpDriver phone)
    {
        var expected = Directory.EnumerateFiles(sourceRoot).ToDictionary(f => "Show/" + Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        var files = phone.Files;
        Assert.Equal(expected.Keys.Order(StringComparer.OrdinalIgnoreCase), files.Keys.Order(StringComparer.OrdinalIgnoreCase));
        foreach (var (rel, full) in expected) Assert.Equal(File.ReadAllBytes(full), files[rel]);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task A_phone_restored_from_the_journal_keeps_its_root_and_comes_back_by_its_marker()
    {
        using var src = new TempDir("src");
        var show = MakeShow(src, files: 4, size: 600_000);
        var phone = new FakeMtpDriver(root: PhoneRoot);
        var pulled = 0;

        JournalSession saved;
        await using (var first = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() }))
        {
            var target = first.AddTarget(phone);
            phone.BeforeWrite = (_, written) =>
            {
                if (written >= 128.KB() && phone.Files.Count >= 1 && Interlocked.Exchange(ref pulled, 1) == 0) phone.Unplug();
            };
            _ = first.Copy([show], [target]);
            await WaitUntilAsync(() => !target.IsConnected, "desconectado");
            saved = first.GetJournal()!;
        }
        Assert.Equal(PhoneRoot, Assert.Single(saved.Targets).Root);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        await using var log = await EventLog.StartAsync(engine);
        var job = engine.Restore(saved);
        Assert.NotNull(job);

        // Espera desconectado con su raíz tal cual: ni una carpeta de este equipo ni nada que crear.
        var restored = Assert.Single(engine.Targets);
        Assert.False(restored.IsConnected);
        Assert.Equal(PhoneRoot, restored.Root);
        Assert.False(restored.Driver.Capabilities.FileSystem);
        Assert.Equal(PhoneRoot, engine.GetJournal()!.Targets.Single().Root);   // el diario no la estropea

        // El cliente lo registra con su driver al volver: su marca lo reengancha.
        phone.BeforeWrite = null;
        phone.Plug();
        Assert.Same(restored, engine.AddTarget(phone));
        Assert.Same(phone, restored.Driver);

        var result = await job.Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(0, result.Failed);
        Assert.Contains(log.Of<TargetReconnected>(), r => r.TargetId == restored.Id && r.How == ReconnectHow.Marker);
        Assert.Empty(log.Of<FileRetrying>());
        await WaitUntilAsync(() => !phone.Files.Keys.Any(k => k.EndsWith(PartFiles.Extension, StringComparison.Ordinal)), "sin parciales");
        SameTree(show, phone);
    }

    [Fact]
    public async Task A_phone_that_stops_answering_while_listed_waits_without_spending_retries()
    {
        // El Redmi que se desconecta y reconecta: Windows lo sigue enumerando, pero escribir da
        // 0x80070141 y el driver lo traduce a «no está». Nunca «reintento» ni «falló».
        using var src = new TempDir("src");
        var show = MakeShow(src, files: 3, size: 300_000);
        var phone = new FakeMtpDriver { GoneOnOpen = 5 };   // más que los reintentos

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(phone);

        var result = await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new JobResult(3, 0, 0, 0), result);
        Assert.Empty(log.Of<FileRetrying>());
        Assert.Empty(log.Of<FileFailed>());
        Assert.Contains(log.Of<TargetDisconnected>(), d => d.TargetId == target.Id);
        SameTree(show, phone);
    }

    [Fact]
    public void An_internal_cancellation_is_described_with_the_app_texts_never_its_own_message()
    {
        var english = Texts.For(CultureInfo.InvariantCulture).Reason(new TaskCanceledException());
        Assert.Equal(ReasonCode.AttemptInterrupted, english.Code);
        Assert.Equal("The attempt was interrupted.", english.Text);
        var spanish = Texts.For(CultureInfo.GetCultureInfo("es")).Reason(new OperationCanceledException());
        Assert.Equal("Se interrumpió el intento.", spanish.Text);
    }
}
