using System.Globalization;

namespace Xpress.Engine.Convert.Jobs;

/// <summary>Por dónde va.</summary>
/// <param name="Done">De 0 a 1.</param>
/// <param name="Speed">Cuántas veces más rápido que verlo.</param>
internal sealed record Advance(double Done, double? Speed, double? SecondsLeft);

/// <summary>Lo que va contando FFmpeg: líneas «dato=valor», y «progress=…» al acabar cada tanda.</summary>
internal sealed class ProgressReader(double? seconds, Action<Advance> onAdvance)
{
    private double _at;
    private double? _speed;

    public void Read(string line)
    {
        if (line.Split('=', 2) is not [var name, var value])
        {
            return;
        }

        switch (name)
        {
            // En millonésimas, aunque se llame así.
            case "out_time_us" when Number(value) is { } at:
                _at = Math.Max(_at, at / 1_000_000);
                break;
            case "speed":
                _speed = Number(value.TrimEnd('x', ' '));
                break;
            case "progress" when seconds is > 0 and var total:
                onAdvance(new Advance(Math.Clamp(_at / total, 0, 1), _speed, _speed > 0 ? Math.Max(0, total - _at) / _speed : null));
                break;
        }
    }

    private static double? Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
}
