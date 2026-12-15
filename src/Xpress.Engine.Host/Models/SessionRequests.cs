namespace Xpress.Engine.Host.Models;

/// <summary>Guardar la copia sin terminar con un nombre.</summary>
internal sealed record SaveSessionRequest(string? Name, bool? Replace);
