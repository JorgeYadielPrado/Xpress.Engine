namespace Xpress.Engine.Copy.Next;

/// <summary>Un destino registrado en el motor. Estable mientras vive el motor; nunca se reutiliza.</summary>
internal readonly record struct TargetId(int Value)
{
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Una tirada.</summary>
internal readonly record struct JobId(long Value)
{
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Un fichero hacia un destino.</summary>
internal readonly record struct TransferId(long Value)
{
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
