namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Intentar romper el motor: pausas, cancelaciones, repetidos, tiradas nuevas,
/// prioridades, discos que se van y vuelven, otro disco de origen que ayuda o sustituye al primero y un cierre a mitad con continuación, todo al azar mientras
/// copia con poca RAM. Con semilla, para repetir un fallo.
/// </summary>
public sealed class ChaosScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1, 12)];

    /// <summary>Qué le falta a cada destino, para entender un atasco.</summary>
    private static async Task<string> StateAsync(IEngineUnderTest engine, IReadOnlyList<TargetRef> targets)
    {
        var lines = new List<string> { "Alguna tirada no terminó:" };
        foreach (var target in targets)
        {
            var work = (await engine.WorkAsync(target)).GroupBy(w => w.State).Select(g => $"{g.Key} {g.Count()}");
            lines.Add($"{Path.GetFileName(target.Root)}: conectado {await engine.IsConnectedAsync(target)}, en pausa {await engine.IsPausedAsync(target)}, "
                + $"marca {File.Exists(Path.Combine(target.Root, Assertions.SessionMarker))}, {string.Join(", ", work)}");
        }
        return string.Join('\n', lines);
    }

    [Theory, MemberData(nameof(Seeds))]
    public async Task Chaos_never_breaks_the_invariants(int seed)
    {
        var random = new Random(seed);
        using var src = new TempDir($"caos{seed}");
        using var twin = new TempDir($"gemelo{seed}");   // otro disco con lo mismo: ayuda y sustituye
        using var data = new TempDir("data");
        for (var i = 0; i < 30; i++)
        {
            src.File($"Show/T{i % 3}/f{i:00}.bin", random.Next(4) == 0 ? random.Next(1, 2_000) : random.Next(1, 1_500_000), seed: seed * 100 + i);
        }

        var show = Path.Combine(src.Path, "Show");
        foreach (var file in Directory.GetFiles(show, "*", SearchOption.AllDirectories))
        {
            var same = Path.Combine(twin.Path, Path.GetRelativePath(src.Path, file));
            Directory.CreateDirectory(Path.GetDirectoryName(same)!);
            File.Copy(file, same);
            File.SetLastWriteTimeUtc(same, File.GetLastWriteTimeUtc(file));
        }
        var files = Directory.GetFiles(show, "*", SearchOption.AllDirectories);
        var dirs = Enumerable.Range(0, 5).Select(i => new TempDir($"caos{seed}-{i}")).ToList();
        var away = new int[dirs.Count];
        var journal = Path.Combine(data.Path, "session.json");
        var options = new CopySetup { Repeats = (Repeated)(seed % 3), Conflicts = (Clash)(seed % 2) };
        var setup = new EngineSetup
        {
            SharedChunk = 64 * 1024,
            Memory = new MemorySetup { SharedRam = 1024 * 1024, Native = seed % 2 == 0, KeepFreeRam = 0 },
            JournalPath = journal,
            VolumeOf = path => path.StartsWith(twin.Path, StringComparison.Ordinal) ? twin.Path : src.Path,
            DeviceProbeWindow = TimeSpan.FromMilliseconds(50),
            Unplugged = root => dirs.FindIndex(d => d.Path == root) is >= 0 and var i && Volatile.Read(ref away[i]) == 1,
        };
        try
        {
            var closeInTheMiddle = seed % 3 == 0;
            var targets = new List<TargetRef>();
            await using (var engine = Engines.Create(setup))
            {
                for (var i = 0; i < dirs.Count; i++)
                {
                    targets.Add(await engine.AddTargetAsync(dirs[i].Path, new TargetSetup { Isolated = i >= 3, SmallFilesShared = i == 1 }));
                }

                var jobs = new List<IJobUnderTest> { engine.Copy([show], targets, options) };
                for (var step = 0; step < 120; step++)
                {
                    await Task.Delay(random.Next(0, 4), Ct);
                    var n = random.Next(targets.Count);
                    var target = targets[n];
                    switch (random.Next(15))
                    {
                        case 0:
                            engine.Pause(target, atNextFile: random.Next(2) == 0);
                            break;
                        case 1:
                            engine.Resume(target);
                            break;
                        case 2:
                            engine.SetPriority(target, random.Next(-3, 4));
                            break;
                        case 3:
                            if (await engine.WorkAsync(target) is { Count: > 0 } work)
                            {
                                await engine.CancelFileAsync(target, work[random.Next(work.Count)].Id);
                            }

                            break;
                        case 4:
                            try
                            {
                                await jobs[0].AddAsync([files[random.Next(files.Length)]]);
                            }
                            catch (InvalidOperationException) { /* ya terminó: vale */ }
                            break;
                        case 5:
                            jobs.Add(engine.Copy([files[random.Next(files.Length)]], [target, targets[(n + 1) % targets.Count]], options));
                            break;
                        case 6:
                            jobs.Add(engine.Copy([show], [target], options));
                            break;
                        case 7:
                            Volatile.Write(ref away[n], 1);
                            break;
                        case 8:
                            Volatile.Write(ref away[n], 0);
                            break;
                        case 9:
                            if (await engine.WorkAsync(target) is { Count: > 0 } list)
                            {
                                await engine.CopyFirstAsync(target, list[random.Next(list.Count)].Id);
                            }

                            break;
                        case 10:
                            if (random.Next(2) == 0)
                            {
                                engine.PauseAll();
                            }
                            else
                            {
                                engine.ResumeAll();
                            }

                            break;
                        case 11:
                            engine.SetParallel(random.Next(2) == 0 ? src.Path : twin.Path, random.Next(1, 6));
                            break;
                        case 12:
                            if (random.Next(3) == 0)
                            {
                                engine.PauseReader(random.Next(2) == 0 ? src.Path : twin.Path);
                            }
                            else
                            {
                                foreach (var disk in new[] { src, twin })
                                {
                                    engine.ResumeReader(disk.Path);
                                }
                            }

                            break;
                        case 13:
                            _ = random.Next(2) == 0 ? await engine.AddHelperAsync(src.Path, twin.Path) : await engine.AddHelperAsync(twin.Path, src.Path);
                            break;
                        case 14:
                            _ = random.Next(2) == 0 ? await engine.SwitchAsync(src.Path, twin.Path) : await engine.SwitchAsync(twin.Path, src.Path);
                            break;
                    }
                }
                Array.Clear(away);
                if (!closeInTheMiddle)
                {
                    engine.ResumeAll();
                    foreach (var disk in new[] { src, twin })
                    {
                        engine.ResumeReader(disk.Path);
                    }

                    foreach (var t in targets)
                    {
                        engine.Resume(t);
                    }

                    var all = Task.WhenAll(jobs.Select(j => j.Completion));
                    if (await Task.WhenAny(all, Task.Delay(_timeout, Ct)) != all)
                    {
                        Assert.Fail(await StateAsync(engine, targets));
                    }

                    var outcomes = await all;
                    Assert.All(outcomes, o => Assert.Equal(0, o.Failed));
                    Assert.DoesNotContain(engine.Seen, e => e.Kind is "FileFailed" or "FileRetrying");
                    Assert.Equal(0, engine.RamInUse);
                }
                else
                {
                    // Cerrar con todo a medias: toda tirada termina.
                    await engine.DisposeAsync();
                    await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(_timeout, Ct);
                }
            }
            if (closeInTheMiddle)
            {
                await using var again = Engines.Create(setup);
                var pending = again.ReadJournal(journal);
                await (await again.RestoreAsync(journal)).Completion.WaitAsync(_timeout, Ct);
                Assert.NotNull(pending);
            }

            // Todo lo que tiene su nombre final es idéntico al origen, no quedan parciales y cada disco tiene su marca.
            var marks = new HashSet<string>();
            foreach (var dir in dirs)
            {
                Assertions.NoPartials(dir.Path);
                foreach (var file in Assertions.Files(dir.Path))
                {
                    Assertions.SameFile(file.StartsWith("Show/", StringComparison.Ordinal) ? Path.Combine(src.Path, file) : files.Single(f => Path.GetFileName(f) == file),
                        Path.Combine(dir.Path, file));
                }

                var marker = Path.Combine(dir.Path, Assertions.SessionMarker);
                if (File.Exists(marker))
                {
                    Assert.True(marks.Add(File.ReadAllLines(marker)[1]), "dos discos con la misma marca");
                }
            }
        }
        finally
        {
            foreach (var dir in dirs)
            {
                dir.Dispose();
            }
        }
    }
}
