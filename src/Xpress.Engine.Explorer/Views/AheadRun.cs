using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>
/// Lo que se lee por adelantado de un dispositivo, de una carpeta en una. Lo de la carpeta que se acaba de abrir va antes que el recorrido. La que no
/// se deja leer se queda para cuando se entre en ella.
/// </summary>
internal sealed class AheadRun(Device device, Learner learner, Func<Item, bool> isInside)
{
    private static readonly TimeSpan _tellEvery = TimeSpan.FromSeconds(1);

    private readonly Lock _sync = new();
    private readonly Stack<Queue<string>> _opened = new();
    private readonly Queue<(string Path, int Level)> _walk = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<string> _toTell = new(Paths.Comparer);
    private Task _working = Task.CompletedTask;
    private bool _walked;
    private long _told;

    public int Pending
    {
        get
        {
            lock (_sync)
            {
                return _walk.Count + _opened.Sum(q => q.Count) + (_working.IsCompleted ? 0 : 1);
            }
        }
    }

    private int Levels => device.View.Ahead switch { Ahead.Off => -1, Ahead.Root => 0, Ahead.Two => 1, _ => int.MaxValue };

    /// <summary>Se empieza a usar, o se abrió una carpeta suya. No espera a nada.</summary>
    /// <param name="folder">Null si no se abrió ninguna.</param>
    public void Go(string? folder, IReadOnlyList<Item> inside)
    {
        var levels = Levels;
        if (levels < 0 || _stop.IsCancellationRequested)
        {
            return;
        }
        // En modo virtual, abrir una carpeta la lee a ella y nada más: el recorrido se pidió, esto no.
        Queue<string> next = folder is null || levels == 0 || device.View.FromMemory ? new() : new(inside.Where(IsWanted).Select(i => i.Path).Where(p => !device.Memory.Knows(p)));
        lock (_sync)
        {
            if (next.Count > 0)
            {
                _opened.Push(next);
            }
            // Si ya no se conoce la raíz es que el disco se fue y volvió: otra vez desde el principio.
            if (!_walked || _walk.Count == 0 && _working.IsCompleted && !device.Memory.Knows(device.Root))
            {
                _walked = true;
                _walk.Enqueue((device.Root, 0));
            }
            if (_working.IsCompleted && (_walk.Count > 0 || _opened.Count > 0))
            {
                _working = Task.Run(WorkAsync);
            }
        }
    }

    /// <summary>Contesta cuando ya paró.</summary>
    public Task StopAsync()
    {
        _stop.Cancel();
        lock (_sync)
        {
            return _working;
        }
    }

    private async Task WorkAsync()
    {
        try
        {
            while (Take() is { } next)
            {
                await ReadAsync(next.Path, next.Level).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Se paró, o el disco no contesta: lo que faltaba se deja. Al abrir algo suyo se vuelve a empezar, y lo que ya se conoce no se lee otra vez.
            lock (_sync)
            {
                _opened.Clear();
                _walk.Clear();
                (_walked, _working) = (false, Task.CompletedTask);
            }
        }
        Tell(now: true);
    }

    /// <summary>Lo siguiente. Null si no queda nada: entonces el que trabaja ya acabó, y lo que se pida desde ahora arranca otro.</summary>
    /// <remarks>El nivel es null en lo de la carpeta abierta: de ahí no se sigue hacia dentro.</remarks>
    private (string Path, int? Level)? Take()
    {
        lock (_sync)
        {
            while (_opened.TryPeek(out var queue))
            {
                if (queue.TryDequeue(out var path))
                {
                    return (path, null);
                }

                _opened.Pop();
            }
            if (_walk.TryDequeue(out var next))
            {
                return (next.Path, next.Level);
            }

            _working = Task.CompletedTask;
            return null;
        }
    }

    private async Task ReadAsync(string folder, int? level)
    {
        _stop.Token.ThrowIfCancellationRequested();
        IReadOnlyList<Item> items;
        var isNew = !device.Memory.Knows(folder);
        try
        {
            items = await learner.ReadAsync(device, folder, _stop.Token).ConfigureAwait(false) ?? [];
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException and not NoAnswerException) { return; }
        if (isNew)
        {
            lock (_sync)
            {
                for (var above = folder; above is not null && FilePath.IsIn(device.Root, above); above = FilePath.Parent(above))
                {
                    _toTell.Add(above);
                }
            }

            Tell(now: false);
        }
        if (level is not { } at || at >= Levels)
        {
            return;
        }

        lock (_sync)
        {
            foreach (var item in items.Where(IsWanted))
            {
                _walk.Enqueue((item.Path, at + 1));
            }
        }
    }

    private bool IsWanted(Item item) => item is { IsFolder: true, IsLink: false } && !device.IsSkipped(item.Path) && isInside(item);

    /// <summary>Lo que ocupan esas carpetas se sabe mejor: quien las enseña lo refresca, sin avisarle por cada una.</summary>
    private void Tell(bool now)
    {
        List<string> folders;
        lock (_sync)
        {
            if (_toTell.Count == 0 || !now && TimeProvider.System.GetElapsedTime(_told) < _tellEvery)
            {
                return;
            }

            _told = TimeProvider.System.GetTimestamp();
            folders = [.. _toTell];
            _toTell.Clear();
        }
        foreach (var folder in folders)
        {
            device.TellChanged(folder);
        }
    }
}
