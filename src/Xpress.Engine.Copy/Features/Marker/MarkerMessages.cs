using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Marker;

/// <summary>Dejar la marca de sesión en la raíz de un destino.</summary>
/// <param name="Note">La nota del cliente. Null: la que tenga.</param>
internal sealed record WriteMarker(TargetId Target, string Root, Guid Session, string? Note) : IEffect;

/// <summary>Dejarle escrito a un destino qué aparato es.</summary>
internal sealed record WriteUuid(TargetId Target, string Root, Guid Uuid) : IEffect;

/// <summary>Se intentó: si quedó.</summary>
internal sealed record UuidWritten(WriteUuid Asked, bool Written) : ICommand;

/// <summary>Un destino conectado no lleva escrito qué aparato es.</summary>
internal sealed record UuidMissing(TargetId Target) : IFact;

/// <summary>Se intentó dejar la marca: si quedó.</summary>
internal sealed record MarkerWritten(WriteMarker Asked, bool Written) : ICommand;

/// <summary>Cambiar la nota que un destino lleva en su marca.</summary>
internal sealed record SetNote(TargetId Target, string Note) : ICommand;

/// <summary>La marca de sesión de un destino quedó en su dispositivo.</summary>
internal sealed record MarkerPlaced(TargetId Target) : IFact;
