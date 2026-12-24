namespace Xpress.Engine.Convert.Planning;

/// <summary>El tamaño de la imagen que sale.</summary>
/// <param name="Width">El de la imagen, sin bandas.</param>
/// <param name="FullWidth">El del fichero, con ellas.</param>
internal sealed record FrameSize(int Width, int Height, int FullWidth, int FullHeight)
{
    public bool HasBars => (Width, Height) != (FullWidth, FullHeight);

    public static FrameSize Of(VideoTrack video, VideoProfile profile)
    {
        // Lo que se ve: de unos puntos estirados salen puntos cuadrados.
        var (width, height) = ((double)video.DisplayWidth, (double)video.Height);
        var (boxWidth, boxHeight) = (profile.Width ?? double.PositiveInfinity, profile.Height ?? double.PositiveInfinity);
        if (profile.Fit == FrameFit.Stretch)
        {
            return Same(profile.Width ?? width, profile.Height ?? height);
        }

        var scale = Math.Min(boxWidth / width, boxHeight / height);
        // Solo las bandas piden llegar al tamaño exacto; agrandar por agrandar no da más detalle.
        if (!double.IsFinite(scale) || scale > 1 && profile.Fit == FrameFit.Inside)
        {
            scale = 1;
        }

        var image = Same(width * scale, height * scale);
        return profile.Fit == FrameFit.Bars
            ? image with { FullWidth = Math.Max(image.Width, Even(profile.Width ?? image.Width)), FullHeight = Math.Max(image.Height, Even(profile.Height ?? image.Height)) }
            : image;
    }

    private static FrameSize Same(double width, double height) => new(Even(width), Even(height), Even(width), Even(height));

    /// <summary>Los códecs guardan el color de dos en dos puntos.</summary>
    private static int Even(double size) => Math.Max(2, (int)Math.Round(size / 2) * 2);
}
