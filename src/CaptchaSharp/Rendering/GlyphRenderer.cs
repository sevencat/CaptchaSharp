namespace CaptchaSharp.Rendering;

/// <summary>
/// A rasterized character: an A8 coverage bitmap plus the metrics needed to place it on a canvas.
/// </summary>
internal sealed class GlyphMask
{
  public required int Width { get; init; }

  public required int Height { get; init; }

  public required byte[] Coverage { get; init; }

  /// <summary>Advance width of the character, in pixels.</summary>
  public required float Advance { get; init; }

  /// <summary>Baseline position inside the bitmap (top-down pixels).</summary>
  public required float BaselineY { get; init; }

  /// <summary>Pen position inside the bitmap; subtract it to draw the glyph at the pen position itself.</summary>
  public required float PenOffsetX { get; init; }

  /// <summary>Rotation pivot inside the bitmap.</summary>
  public required PointF Pivot { get; init; }

  /// <summary>Leftmost inked pixel, or <see cref="PenOffsetX"/> when the mask is empty.</summary>
  public required float InkLeft { get; init; }

  /// <summary>Rightmost inked pixel, or <see cref="PenOffsetX"/> when the mask is empty.</summary>
  public required float InkRight { get; init; }

  /// <summary>Topmost inked pixel, or <see cref="BaselineY"/> when the mask is empty.</summary>
  public required float InkTop { get; init; }

  /// <summary>Bottommost inked pixel, or <see cref="BaselineY"/> when the mask is empty.</summary>
  public required float InkBottom { get; init; }

  public bool IsEmpty { get; init; }
}

/// <summary>
/// Rasterizes single characters into coverage masks and blends transformed masks onto a canvas.
/// </summary>
internal static class GlyphRenderer
{
  private static readonly Rgba32 MaskColor = Rgba32.White;

  public static GlyphMask Render(ImageEngine engine, FacadeImage scratch, string text, FontRef font, float size, float outlineThickness)
  {
    var style = new TextStyle
    {
      Font = font,
      Size = Math.Max(1, size),
      Color = MaskColor,
      Anchor = TextAnchor.Baseline,
      Antialias = true,
    };

    var metrics = scratch.MeasureText(text, style);
    var padding = MathF.Ceiling(size * 0.4f) + 2;
    var width = Math.Max(1, (int)MathF.Ceiling(metrics.Width + (2 * padding)));
    var height = Math.Max(1, (int)MathF.Ceiling((size * 2f) + (2 * padding)));
    var baselineY = padding + (size * 1.3f);

    using var canvas = engine.Create(width, height);
    _ = canvas.DrawText(text, new PointF(padding, baselineY), style);

    var coverage = new byte[width * height];
    using (var lease = canvas.AcquirePixels())
    {
      for (var y = 0; y < height; y++)
      {
        var row = y * lease.Stride;
        for (var x = 0; x < width; x++)
          coverage[(y * width) + x] = lease.Pixels[row + (x * RasterOps.BytesPerPixel) + 3];
      }
    }

    var empty = true;
    foreach (var value in coverage)
    {
      if (value != 0)
      {
        empty = false;
        break;
      }
    }

    if (!empty && outlineThickness > 0)
      coverage = ToOutline(coverage, width, height, Math.Max(0.5f, outlineThickness));

    var (inkLeft, inkRight, inkTop, inkBottom) = empty
      ? (padding, padding, baselineY, baselineY)
      : InkBounds(coverage, width, height);

    return new GlyphMask
    {
      Width = width,
      Height = height,
      Coverage = coverage,
      Advance = metrics.Width,
      BaselineY = baselineY,
      PenOffsetX = padding,
      Pivot = new PointF(padding + (metrics.Width / 2), baselineY - (size * 0.35f)),
      InkLeft = inkLeft,
      InkRight = inkRight,
      InkTop = inkTop,
      InkBottom = inkBottom,
      IsEmpty = empty,
    };
  }

  private static (float Left, float Right, float Top, float Bottom) InkBounds(byte[] coverage, int width, int height)
  {
    var left = width;
    var right = 0;
    var top = height;
    var bottom = 0;
    for (var y = 0; y < height; y++)
    {
      var row = y * width;
      for (var x = 0; x < width; x++)
      {
        if (coverage[row + x] == 0)
          continue;

        if (x < left)
          left = x;
        if (x > right)
          right = x;
        if (y < top)
          top = y;
        if (y > bottom)
          bottom = y;
      }
    }

    return left > right ? (0, 0, 0, 0) : (left, right + 1, top, bottom + 1);
  }

  public static void Draw(FacadeImage layer, GlyphMask mask, Matrix3x2 transform, Rgba32 color)
  {
    if (mask.IsEmpty)
      return;

    if (!Matrix3x2.Invert(transform, out var inverse))
      return;

    var corners = new[]
    {
      Vector2.Transform(new Vector2(0, 0), transform),
      Vector2.Transform(new Vector2(mask.Width, 0), transform),
      Vector2.Transform(new Vector2(0, mask.Height), transform),
      Vector2.Transform(new Vector2(mask.Width, mask.Height), transform),
    };

    var minX = Math.Max(0, (int)MathF.Floor(corners.Min(c => c.X)));
    var maxX = Math.Min(layer.Width - 1, (int)MathF.Ceiling(corners.Max(c => c.X)));
    var minY = Math.Max(0, (int)MathF.Floor(corners.Min(c => c.Y)));
    var maxY = Math.Min(layer.Height - 1, (int)MathF.Ceiling(corners.Max(c => c.Y)));
    if (minX > maxX || minY > maxY)
      return;

    using var lease = layer.AcquirePixels();
    for (var y = minY; y <= maxY; y++)
    {
      var row = y * lease.Stride;
      for (var x = minX; x <= maxX; x++)
      {
        var source = Vector2.Transform(new Vector2(x + 0.5f, y + 0.5f), inverse);
        var coverage = SampleCoverage(mask, source.X - 0.5f, source.Y - 0.5f);
        if (coverage <= 0)
          continue;

        RasterOps.Blend(lease.Pixels, row + (x * RasterOps.BytesPerPixel), color, coverage);
      }
    }
  }

  private static float SampleCoverage(GlyphMask mask, float x, float y)
  {
    if (x < -0.5f || y < -0.5f || x > mask.Width - 0.5f || y > mask.Height - 0.5f)
      return 0;

    x = Math.Clamp(x, 0, mask.Width - 1);
    y = Math.Clamp(y, 0, mask.Height - 1);
    var x0 = (int)x;
    var y0 = (int)y;
    var x1 = Math.Min(x0 + 1, mask.Width - 1);
    var y1 = Math.Min(y0 + 1, mask.Height - 1);
    var fx = x - x0;
    var fy = y - y0;

    var topLeft = mask.Coverage[(y0 * mask.Width) + x0];
    var topRight = mask.Coverage[(y0 * mask.Width) + x1];
    var bottomLeft = mask.Coverage[(y1 * mask.Width) + x0];
    var bottomRight = mask.Coverage[(y1 * mask.Width) + x1];

    var top = topLeft + ((topRight - topLeft) * fx);
    var bottom = bottomLeft + ((bottomRight - bottomLeft) * fx);
    return (top + ((bottom - top) * fy)) / 255f;
  }

  private static byte[] ToOutline(byte[] coverage, int width, int height, float thickness)
  {
    var radius = Math.Max(1, (int)MathF.Round(thickness));
    var horizontal = new byte[coverage.Length];
    var eroded = new byte[coverage.Length];

    for (var y = 0; y < height; y++)
    {
      var row = y * width;
      for (var x = 0; x < width; x++)
      {
        var min = byte.MaxValue;
        for (var dx = -radius; dx <= radius; dx++)
        {
          var sx = Math.Clamp(x + dx, 0, width - 1);
          min = Math.Min(min, coverage[row + sx]);
        }

        horizontal[row + x] = min;
      }
    }

    for (var y = 0; y < height; y++)
    {
      for (var x = 0; x < width; x++)
      {
        var min = byte.MaxValue;
        for (var dy = -radius; dy <= radius; dy++)
        {
          var sy = Math.Clamp(y + dy, 0, height - 1);
          min = Math.Min(min, horizontal[(sy * width) + x]);
        }

        var index = (y * width) + x;
        var outline = coverage[index] - min;
        eroded[index] = (byte)Math.Clamp(outline, 0, 255);
      }
    }

    return eroded;
  }
}
