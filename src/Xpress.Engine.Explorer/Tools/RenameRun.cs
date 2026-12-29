using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>
/// Cambiar los nombres de una carpeta en el orden en que caben: primero los que van a un nombre libre, que dejan libre el suyo. Si se los
/// cambian en redondo («a» por «b» y «b» por «a»), uno espera con un nombre de paso.
/// </summary>
internal sealed class RenameRun(Device device, CopyPermit permit, Tally tally)
{
    /// <param name="spare">Un nombre que no usa nadie.</param>
    public async Task RunAsync(string folder, IReadOnlyList<RenameStep> steps, string spare, CancellationToken cancel)
    {
        // Por el nombre que tienen ahora: dónde está cada uno, de quién se dice, y a dónde va.
        var left = new Dictionary<string, (string Now, RenameStep Step)>(Paths.Comparer);
        foreach (var step in steps)
        {
            // El mismo nombre con los acentos escritos de otra forma: no se sabe de cuál se habla.
            if (!left.TryAdd(Paths.Fold(FilePath.Name(step.Path)), (step.Path, step)))
            {
                tally.Failed(step.Path, Texts.Format(TextKey.AlreadyExists, FilePath.Name(step.Path)), files: 1);
            }
        }

        var free = new Queue<string>(left.Where(s => !Waits(s.Key, s.Value.Step)).Select(s => s.Key));
        // A cada uno le espera como mucho otro: el que quiere su nombre.
        var next = left.Where(s => Waits(s.Key, s.Value.Step)).GroupBy(s => Paths.Fold(s.Value.Step.NewName), s => s.Key, Paths.Comparer).ToDictionary(g => g.Key, g => g.ToList(), Paths.Comparer);
        string? aside = null;   // el que espera con un nombre de paso
        while (left.Count > 0)
        {
            while (free.TryDequeue(out var name))
            {
                if (aside is null)
                {
                    cancel.ThrowIfCancellationRequested();   // con uno apartado se acaba la vuelta: nadie se queda con un nombre que no es suyo
                }

                if (!left.Remove(name, out var one))
                {
                    continue;
                }

                var failed = await MoveAsync(one.Now, FilePath.Join(folder, one.Step.NewName), one.Step).ConfigureAwait(false) is not null;
                if (one.Now == aside)
                {
                    if (failed)
                    {
                        await MoveAsync(aside, one.Step.Path, null).ConfigureAwait(false);
                    }

                    aside = null;
                }
                foreach (var waiting in next.GetValueOrDefault(name) ?? [])
                {
                    free.Enqueue(waiting);
                }
            }
            if (left.Count == 0)
            {
                return;
            }
            // Solo quedan vueltas en redondo: uno se aparta y su nombre queda libre.
            var (key, apart) = left.First();
            left.Remove(key);
            if (await MoveAsync(apart.Now, spare, null).ConfigureAwait(false) is { } why)
            {
                tally.Failed(apart.Step.Path, why, files: 1);
            }
            else
            {
                aside = spare;
                left[FilePath.Name(aside)] = (aside, apart.Step);
                next[Paths.Fold(apart.Step.NewName)].Add(FilePath.Name(aside));   // su sitio lo deja libre el último de la vuelta: entonces va él
            }
            foreach (var waiting in next.GetValueOrDefault(key) ?? [])
            {
                free.Enqueue(waiting);
            }
        }

        bool Waits(string name, RenameStep step) => !Paths.Comparer.Equals(name, Paths.Fold(step.NewName)) && left.ContainsKey(Paths.Fold(step.NewName));
    }

    /// <param name="step">De quién se cuenta. Null, es un paso intermedio.</param>
    /// <returns>Por qué no se pudo. Null si se pudo.</returns>
    private async Task<string?> MoveAsync(string from, string to, RenameStep? step)
    {
        try
        {
            if (await device.CheckAsync(from).ConfigureAwait(false) is not { } item)
            {
                throw Texts.Error(m => new FileNotFoundException(m), TextKey.FileGone, FilePath.Name(from));
            }

            if (!Paths.Comparer.Equals(from, to) && await device.CheckAsync(to).ConfigureAwait(false) is not null)
            {
                throw Texts.Error(m => new IOException(m), TextKey.AlreadyExists, FilePath.Name(to));
            }

            await device.MoveAsync(item, to).ConfigureAwait(false);
            permit.Renamed(from, to);
            if (step is not null)
            {
                tally.Done(0);
            }

            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (step is not null)
            {
                tally.Failed(step.Path, e.Message, files: 1);
            }

            return e.Message;
        }
    }
}
