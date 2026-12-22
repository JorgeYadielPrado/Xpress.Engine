namespace Xpress.Engine.Copy.Next;

/// <summary>Un fallo con su razón (el origen cambió, el destino no está…).</summary>
internal class ReasonException(ReasonCode code, string? detail = null) : IOException(Texts.Reason(code, detail, null))
{
    public ReasonCode Code { get; } = code;
    public string? Detail { get; } = detail;
}
