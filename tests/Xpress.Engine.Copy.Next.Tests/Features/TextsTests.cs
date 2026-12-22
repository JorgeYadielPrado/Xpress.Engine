using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Los textos del motor y su idioma. Del motor viejo: <c>LocalizationTests</c>. Que no haya literales en el código lo
/// mira el de Host sobre todo <c>src/</c>.
/// </summary>
public sealed class TextsTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");
    private static readonly CultureInfo English = CultureInfo.InvariantCulture;
    private static readonly DateTimeOffset At = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetId Usb = new(1);
    private static readonly TransferInfo File1 = new(new TransferId(1), new JobId(1), Usb, "/v/Show/e1.mkv", "/usb/Show/e1.mkv", 1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Say(CopyEvent e, CultureInfo culture) => EventTexts.Describe(e, culture, id => id == Usb ? "USB 1" : "USB 2");

    /// <summary>Uno de cada, y las dos caras de los que las tienen.</summary>
    private static IReadOnlyList<CopyEvent> Every =>
    [
        new FileStarted(At, File1), new FileCompleted(At, File1), new FileCompleted(At, File1, IsRecopy: true),
        new FileSkipped(At, File1, ReasonCode.EmptyFile, "why"), new FileFailed(At, File1, ReasonCode.DiskFull, "why"),
        new FileRetrying(At, File1, 2, ReasonCode.Stalled, "why"), new FileRequeued(At, File1, ReasonCode.SourceUnavailable, "why"),
        new FileCancelled(At, File1), new FilesNoRoom(At, new JobId(1), Usb, 3, 1_610_612_736), new NoRoomRequeued(At, new JobId(1), Usb, 3, 10, true),
        new FailedRequeued(At, new JobId(1), Usb, 3, true), new FileDeleted(At, default, Usb, "Show/e1.mkv", 1), new FileMoved(At, default, Usb, "a", "b", 1),
        new SourceRemoved(At, new JobId(1), "/v/a", false), new SourceRemoved(At, new JobId(1), "/v/a", true), new SourceKept(At, new JobId(1), "/v/a", ReasonCode.MoveCancelled, "why"),
        new TargetDisconnected(At, Usb, "/usb"), new TargetReconnected(At, Usb, "/usb", "/usb2", ReconnectHow.Marker),
        new TargetSlow(At, Usb, true), new TargetSlow(At, Usb, false), new EngineRecovered(At, Usb, 3), new SourceAvailability(At, "/v", true), new SourceAvailability(At, "/v", false), new PauseExpired(At, Usb), new PauseExpired(At, Volume: "/v"), new PauseExpired(At), new ReconnectAmbiguous(At, Usb, [new TargetId(2), new TargetId(3)]),
        new SessionFound(At, Usb, Guid.Empty, null), new SessionReset(At, Usb, Guid.Empty), new DuplicateIdentity(At, Usb, new TargetId(2)),
        new ReaderSwitched(At, "/v", "/g", "/v/Show", "/g/Show", 4, 10), new HelperStopped(At, "/v", "/g"),
        new ItemFailed(At, new JobId(1), "/v/a", ReasonCode.SourceMissing, "why"), new JobFinished(At, new JobId(1), new JobResult(4, 3, 2, 1)),
    ];

    [Fact]
    public void Every_event_has_its_sentence_in_both_languages()
    {
        var types = typeof(CopyEvent).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(CopyEvent)) && !t.IsAbstract);
        Assert.Equal(types.Select(t => t.Name).Order(), Every.Select(e => e.GetType().Name).Distinct().Order());
        foreach (var e in Every)
        {
            var (english, spanish) = (Say(e, English), Say(e, Spanish));
            Assert.NotEqual(e.GetType().Name, english);
            Assert.Contains(' ', english);
            Assert.NotEqual(english, spanish);
            Assert.DoesNotContain("{", english + spanish);
        }
        Assert.Equal(Every.Count, Every.Select(e => Say(e, English)).Distinct().Count());
    }

    [Fact]
    public void Sentences_say_what_and_where()
    {
        Assert.Equal("e1.mkv copiado otra vez a USB 1.", Say(new FileCompleted(At, File1, IsRecopy: true), Spanish));
        Assert.Equal("Reintento 2 de e1.mkv en USB 1: why", Say(new FileRetrying(At, File1, 2, ReasonCode.Stalled, "why"), Spanish));
        Assert.Equal("Ficheros que no caben en USB 1: 3 (1,5 GB).", Say(new FilesNoRoom(At, new JobId(1), Usb, 3, 1_610_612_736), Spanish));
        Assert.Equal("Files that do not fit on USB 1: 3 (1.5 GB).", Say(new FilesNoRoom(At, new JobId(1), Usb, 3, 1_610_612_736), English));
    }

    [Fact]
    public void Both_languages_have_the_same_keys_and_placeholders_and_nothing_is_missing()
    {
        var (english, spanish) = (Entries(English), Entries(Spanish));
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), spanish.Keys.Order(StringComparer.Ordinal));
        foreach (var (key, text) in english) Assert.True(Placeholders(text).SetEquals(Placeholders(spanish[key])), $"Marcadores distintos en {key}");
        var needed = Enum.GetNames<TextKey>().Concat(Enum.GetNames<ReasonCode>().Select(c => "Reason_" + c)).ToList();
        Assert.Empty(needed.Except(english.Keys));
        Assert.All(english.Keys.Except(needed), key => Assert.StartsWith("Event_", key));
    }

    // Lo ya dicho no cambia; lo de después, sí. También los errores, que se pueden pedir en el idioma del motor.
    [Fact]
    public async Task The_language_can_be_changed_while_running()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var files = new[] { src.File("a.txt", 0), src.File("b.txt", 0) };
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        target.SetAlias("caja");

        var before = await SkippedAsync(engine, files[0], target);
        engine.Culture = Spanish;
        var after = await SkippedAsync(engine, files[1], target);

        Assert.Equal("Empty file (0 bytes): not copied.", before.Reason);
        Assert.Equal("Fichero vacío (0 bytes): no se copia.", after.Reason);
        Assert.Equal("b.txt omitido en CAJA: Fichero vacío (0 bytes): no se copia.", await engine.DescribeAsync(after));
        var missing = Path.Combine(dst.Path, "no");
        var error = await Assert.ThrowsAsync<DirectoryNotFoundException>(() => engine.AddTargetAsync(missing));
        Assert.Equal(Texts.Format(TextKey.TargetMissing, Spanish, missing), engine.Describe(error));
        Assert.Contains(missing, engine.Describe(error));
        Assert.Equal("ajeno", engine.Describe(new IOException("ajeno")));
        engine.Culture = null;
        Assert.Equal(English, engine.Culture);
    }

    private static async Task<FileSkipped> SkippedAsync(CopyEngine engine, string file, CopyTarget target)
    {
        var job = engine.Copy([file], [target]);
        await job.Completion.WaitAsync(Timeout, Ct);
        await foreach (var e in job.ReadEventsAsync(Ct)) if (e is FileSkipped skipped) return skipped;
        throw new InvalidOperationException("No se omitió.");
    }

    private static Dictionary<string, string> Entries(CultureInfo culture) =>
        new ResourceManager("Xpress.Engine.Copy.Next.Resources.Strings", typeof(CopyEngine).Assembly)
            .GetResourceSet(culture, createIfNotExists: true, tryParents: false)!.Cast<DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!, StringComparer.Ordinal);

    private static HashSet<string> Placeholders(string text) => [.. Regex.Matches(text, @"\{\d+\}").Select(m => m.Value)];
}
