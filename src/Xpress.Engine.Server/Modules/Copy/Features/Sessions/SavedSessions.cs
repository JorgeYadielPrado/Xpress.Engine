using System.Globalization;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Sessions;

/// <summary>
/// Las sesiones en disco: lo que quedó de la vez anterior y las guardadas con nombre. Lo ya terminado también se recuerda un
/// tiempo: si el dispositivo vuelve, sigue con lo que tenía; pero no se pregunta por ello.
/// </summary>
internal sealed class SavedSessions(CopyFolders folders, CopyErrors errors)
{
    private const string _badCharacters = "\\/:*?\"<>|";   // los de Windows, en cualquier sistema

    /// <summary>
    /// Antes de crear el motor, que escribe encima: lo que dejó la vez anterior se aparta. Si aún quedaba algo por decidir, se
    /// guarda con su fecha: nunca se pierde nada.
    /// </summary>
    /// <param name="remember">Cuánto se recuerda lo terminado.</param>
    public void TakePrevious(TimeSpan remember)
    {
        try
        {
            var older = Previous;
            if (older is { Unfinished: false } && DateTimeOffset.UtcNow - older.SavedAt > remember)
            {
                older = null;
            }

            if (SavedSession.Read(folders.Session) is not { } last)
            {
                if (older is null)
                {
                    Forget();
                }

                return;
            }
            if (older is { Unfinished: true })
            {
                older.Write(PathOf(FreeName(older.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH.mm", CultureInfo.InvariantCulture))));
            }
            else if (older is not null)
            {
                last = last with { Targets = [.. last.Targets, .. older.Targets.Where(o => last.Targets.All(t => t.Session != o.Session))] };
            }

            last.Write(folders.Previous);
            SavedSession.Delete(folders.Session);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No impide arrancar: el motor empieza la suya.
        }
    }

    /// <summary>Lo de la vez anterior, terminado o no.</summary>
    public SavedSession? Previous => SavedSession.Read(folders.Previous);

    /// <summary>Lo de la vez anterior, si quedó algo por copiar.</summary>
    public Result<SavedSession> Unfinished => Previous is { Unfinished: true } session ? session : errors.NoUnfinishedCopy;

    public void Forget() => File.Delete(folders.Previous);

    /// <summary>Pasa lo que quedó sin terminar a las guardadas, con ese nombre.</summary>
    public Result SaveUnfinished(string name, bool replace)
    {
        if (!IsName(name))
        {
            return errors.SessionNameInvalid;
        }

        if (!Unfinished.Ok)
        {
            return Unfinished.Error;
        }

        if (File.Exists(PathOf(name)) && !replace)
        {
            return errors.SessionNameExists;
        }

        Directory.CreateDirectory(folders.Sessions);
        File.Move(folders.Previous, PathOf(name), overwrite: true);
        return Result.Done;
    }

    /// <summary>Las guardadas, de la más nueva a la más vieja.</summary>
    public IReadOnlyList<(string Name, SavedSession Session)> Named() => !Directory.Exists(folders.Sessions) ? []
        : [.. Directory.EnumerateFiles(folders.Sessions, "*.json")
            .Select(f => (Name: Path.GetFileNameWithoutExtension(f), Session: SavedSession.Read(f)))
            .Where(s => s.Session is not null).Select(s => (s.Name, s.Session!)).OrderByDescending(s => s.Item2.SavedAt)];

    public Result<SavedSession> Find(string name) =>
        IsName(name) && SavedSession.Read(PathOf(name)) is { } session ? session : errors.SessionNotFound;

    public Result Delete(string name)
    {
        if (!IsName(name) || !File.Exists(PathOf(name)))
        {
            return errors.SessionNotFound;
        }

        File.Delete(PathOf(name));
        return Result.Done;
    }

    private string PathOf(string name) => Path.Combine(folders.Sessions, name + ".json");

    private string FreeName(string name) =>
        Enumerable.Range(1, int.MaxValue).Select(i => i == 1 ? name : $"{name} ({i})").First(n => !File.Exists(PathOf(n)));

    /// <summary>Vale de nombre de fichero en cualquier sistema.</summary>
    private static bool IsName(string name) =>
        name.Length is > 0 and <= 80 && name.Trim() == name && !name.EndsWith('.') && !name.Any(c => char.IsControl(c) || _badCharacters.Contains(c));
}
