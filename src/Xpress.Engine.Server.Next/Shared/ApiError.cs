namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Un error de la API.</summary>
/// <param name="Code">Fijo, para decidir.</param>
/// <param name="Error">El texto, en el idioma del motor, para enseñarlo.</param>
internal sealed record ApiError(string Code, string Error);
