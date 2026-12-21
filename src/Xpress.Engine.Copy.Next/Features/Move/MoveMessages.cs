using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Move;

/// <summary>Un origen que se puede quitar, tal como era al tirarlo, y dónde tiene que estar completo.</summary>
/// <param name="Drop">La carpeta tirada: hasta ella (incluida) se quitan las que queden vacías. Null, ninguna.</param>
internal sealed record MovedSource(string Path, long Length, DateTime LastWriteUtc, string Volume, string? Drop, IReadOnlyList<string> Destinations);

/// <summary>Comprobar que el origen no cambió y que cada destino lo tiene, y asegurarlos en el disco (E/S: su trabajador).</summary>
internal sealed record VerifyMoved(long Entry, MovedSource Source) : IEffect;

/// <summary>Lo que dio la comprobación: null si se puede quitar, o por qué se queda.</summary>
internal sealed record MovedVerified(long Entry, ReasonCode? Keep) : ICommand;

/// <summary>Quitar el origen, ya comprobado, y las carpetas que deje vacías.</summary>
internal sealed record RemoveSource(long Entry, MovedSource Source, MoveOptions Options) : IEffect;

/// <summary>Lo que pasó al quitarlo: null si se quitó, o por qué no.</summary>
internal sealed record SourceRemovalDone(long Entry, ReasonCode? Keep, string? Detail) : ICommand;

/// <summary>Un origen movido ya no está.</summary>
internal sealed record SourceGone(JobId Job, string Path, bool Recycled) : IFact;

/// <summary>Un origen que se movía se queda, y por qué.</summary>
internal sealed record SourceStays(JobId Job, string Path, ReasonCode Code, string? Detail) : IFact;

/// <summary>De una tirada que mueve y ya copió todo: los orígenes quitados y los que se quedan (o esperan a un destino).</summary>
internal sealed record MovesSettled(JobId Job, int Removed, int Kept) : IFact;
