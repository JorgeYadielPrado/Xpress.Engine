using System.Globalization;

namespace Xpress.Engine.Convert.Planning;

/// <summary>La marca: su tamaño, dónde va y cómo entra.</summary>
internal static class WatermarkFilter
{
    /// <param name="logo">Cómo se llama la imagen de la marca en la orden.</param>
    /// <param name="width">Lo ancho del vídeo.</param>
    /// <returns>La marca preparada, y cómo se pone encima.</returns>
    public static (string Prepare, string Overlay) Of(Watermark mark, string logo, int width)
    {
        var effect = mark.Effect == WatermarkEffect.None ? 0 : Math.Max(0.1, mark.EffectSeconds);
        List<string> steps = ["format=rgba", $"scale={Math.Max(2, width * Math.Clamp(mark.WidthPercent, 1, 100) / 100)}:-1"];
        if (mark.Opacity < 100)
        {
            steps.Add($"colorchannelmixer=aa={Number(Math.Clamp(mark.Opacity, 1, 100) / 100.0)}");
        }

        if (mark.Effect == WatermarkEffect.Fade)
        {
            steps.Add($"fade=t=in:st=0:d={Number(effect)}:alpha=1");
        }

        if (mark.Seconds is { } seconds && effect > 0)
        {
            steps.Add($"fade=t=out:st={Number(Math.Max(0, seconds - effect))}:d={Number(effect)}:alpha=1");
        }

        var (x, y) = Moving(mark, effect);
        var until = mark.Seconds is { } end ? $":enable='lte(t,{end})'" : "";
        return ($"{logo}{string.Join(',', steps)}", $"overlay=x='{x}':y='{y}':shortest=1{until}");
    }

    private static (string X, string Y) Moving(Watermark mark, double seconds)
    {
        var (x, y) = Still(mark.Place, mark.Margin);
        var time = Number(seconds);
        return mark.Effect switch
        {
            WatermarkEffect.FromLeft => (Slide("-w", x), y),
            WatermarkEffect.FromRight => (Slide("W", x), y),
            WatermarkEffect.FromTop => (x, Slide("-h", y)),
            WatermarkEffect.FromBottom => (x, Slide("H", y)),
            WatermarkEffect.Bounce => (x, $"if(lte(t,{time}),{y}-h*abs(sin(t/{time}*PI*2))*exp(-t/{time}*2),{y})"),
            _ => (x, y),
        };

        string Slide(string from, string to) => $"if(lte(t,{time}),{from}+({to}-({from}))*t/{time},{to})";
    }

    private static (string X, string Y) Still(WatermarkPlace place, int margin)
    {
        var x = place switch
        {
            WatermarkPlace.TopLeft or WatermarkPlace.Left or WatermarkPlace.BottomLeft => $"{margin}",
            WatermarkPlace.Top or WatermarkPlace.Center or WatermarkPlace.Bottom => "(W-w)/2",
            _ => $"W-w-{margin}",
        };
        var y = place switch
        {
            WatermarkPlace.TopLeft or WatermarkPlace.Top or WatermarkPlace.TopRight => $"{margin}",
            WatermarkPlace.Left or WatermarkPlace.Center or WatermarkPlace.Right => "(H-h)/2",
            _ => $"H-h-{margin}",
        };
        return (x, y);
    }

    private static string Number(double number) => number.ToString("0.###", CultureInfo.InvariantCulture);
}
