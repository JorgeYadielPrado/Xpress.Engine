using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Marker;

/// <summary>Dejar la marca de sesión en la raíz de un destino.</summary>
/// <param name="Alias">El nombre que se le puso.</param>
/// <param name="Note">La nota del cliente. Null: la que tenga.</param>
internal sealed record WriteMarker(TargetId Target, string Root, Guid Session, string? Alias, string? Note) : IEffect;

/// <summary>Se intentó dejar la marca: si quedó.</summary>
internal sealed record MarkerWritten(WriteMarker Asked, bool Written) : ICommand;

/// <summary>Cambiar la nota que un destino lleva en su marca.</summary>
internal sealed record SetNote(TargetId Target, string Note) : ICommand;

/// <summary>La marca de sesión de un destino quedó en su dispositivo.</summary>
internal sealed record MarkerPlaced(TargetId Target) : IFact;
