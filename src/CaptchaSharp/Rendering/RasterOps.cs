namespace CaptchaSharp.Rendering;

/// <summary>
/// Backend-agnostic pixel helpers. Images are handled through <see cref="FacadeImage.AcquirePixels"/>, which always
/// exposes canonical straight RGBA32, top-down pixels, so the same code works on every ImageFacade backend.
/// </summary>
internal static class RasterOps
{
  public const int BytesPerPixel = 4;

  public static void Blend(Span<byte> destination, int offset, Rgba32 color, float coverage)
  {
    var sourceAlpha = color.A / 255f * coverage;
    if (sourceAlpha <= 0)
      return;

    var destinationAlpha = destination[offset + 3] / 255f;
    var outAlpha = sourceAlpha + (destinationAlpha * (1 - sourceAlpha));
    if (outAlpha <= 0)
    {
      destination[offset] = 0;
      destination[offset + 1] = 0;
      destination[offset + 2] = 0;
      destination[offset + 3] = 0;
      return;
    }

    var inverse = destinationAlpha * (1 - sourceAlpha);
    destination[offset] = (byte)Math.Clamp(MathF.Round(((color.R * sourceAlpha) + (destination[offset] * inverse)) / outAlpha), 0, 255);
    destination[offset + 1] = (byte)Math.Clamp(MathF.Round(((color.G * sourceAlpha) + (destination[offset + 1] * inverse)) / outAlpha), 0, 255);
    destination[offset + 2] = (byte)Math.Clamp(MathF.Round(((color.B * sourceAlpha) + (destination[offset + 2] * inverse)) / outAlpha), 0, 255);
    destination[offset + 3] = (byte)Math.Clamp(MathF.Round(outAlpha * 255), 0, 255);
  }

  public static void FillLinearGradient(FacadeImage image, Rgba32 start, Rgba32 end, float angleRadians)
  {
    var width = image.Width;
    var height = image.Height;
    var centerX = width / 2f;
    var centerY = height / 2f;
    var radius = Math.Max(1f, Math.Max(width, height) / 2f);
    var directionX = MathF.Cos(angleRadians);
    var directionY = MathF.Sin(angleRadians);

    using var lease = image.AcquirePixels();
    var pixels = lease.Pixels;
    for (var y = 0; y < height; y++)
    {
      var row = y * lease.Stride;
      var dy = (y + 0.5f) - centerY;
      for (var x = 0; x < width; x++)
      {
        var dx = (x + 0.5f) - centerX;
        var t = Math.Clamp(0.5f + (((dx * directionX) + (dy * directionY)) / (2 * radius)), 0f, 1f);
        var offset = row + (x * BytesPerPixel);
        pixels[offset] = Lerp(start.R, end.R, t);
        pixels[offset + 1] = Lerp(start.G, end.G, t);
        pixels[offset + 2] = Lerp(start.B, end.B, t);
        pixels[offset + 3] = Lerp(start.A, end.A, t);
      }
    }
  }

  public static void CompositeOver(FacadeImage destinationImage, FacadeImage sourceImage, float opacity)
  {
    var width = Math.Min(destinationImage.Width, sourceImage.Width);
    var height = Math.Min(destinationImage.Height, sourceImage.Height);
    var globalAlpha = Math.Clamp(opacity, 0f, 1f);
    if (globalAlpha <= 0 || width <= 0 || height <= 0)
      return;

    using var destination = destinationImage.AcquirePixels();
    using var source = sourceImage.AcquirePixels();
    for (var y = 0; y < height; y++)
    {
      var sourceRow = y * source.Stride;
      var destinationRow = y * destination.Stride;
      for (var x = 0; x < width; x++)
      {
        var sourceOffset = sourceRow + (x * BytesPerPixel);
        var alpha = source.Pixels[sourceOffset + 3] / 255f * globalAlpha;
        if (alpha <= 0)
          continue;

        Blend(
          destination.Pixels,
          destinationRow + (x * BytesPerPixel),
          new Rgba32(source.Pixels[sourceOffset], source.Pixels[sourceOffset + 1], source.Pixels[sourceOffset + 2], 255),
          alpha);
      }
    }
  }

  public static void Rotate(FacadeImage image, float degrees, PointF pivot)
  {
    if (MathF.Abs(degrees) < 0.01f)
      return;

    var width = image.Width;
    var height = image.Height;
    using var lease = image.AcquirePixels();
    var source = lease.Pixels.ToArray();
    var radians = degrees * MathF.PI / 180f;
    var cos = MathF.Cos(radians);
    var sin = MathF.Sin(radians);

    for (var y = 0; y < height; y++)
    {
      var row = y * lease.Stride;
      var dy = (y + 0.5f) - pivot.Y;
      for (var x = 0; x < width; x++)
      {
        var dx = (x + 0.5f) - pivot.X;
        var sourceX = (dx * cos) + (dy * sin) + pivot.X - 0.5f;
        var sourceY = (-dx * sin) + (dy * cos) + pivot.Y - 0.5f;
        SampleBilinear(source, lease.Stride, width, height, sourceX, sourceY, lease.Pixels, row + (x * BytesPerPixel));
      }
    }
  }

  public static void Warp(FacadeImage image, float amplitude, float wavelength, float rippleAmplitude, Random random)
  {
    amplitude = Math.Max(0, amplitude);
    rippleAmplitude = Math.Max(0, rippleAmplitude);
    if (amplitude == 0 && rippleAmplitude == 0)
      return;

    var width = image.Width;
    var height = image.Height;
    using var lease = image.AcquirePixels();
    var source = lease.Pixels.ToArray();

    var waveLength = Math.Max(4f, wavelength * NextFloat(random, 0.75f, 1.25f));
    var rippleLength = Math.Max(4f, height * NextFloat(random, 0.6f, 1.2f));
    var phase = random.NextDouble() * Math.PI * 2;
    var ripplePhase = random.NextDouble() * Math.PI * 2;

    for (var y = 0; y < height; y++)
    {
      var row = y * lease.Stride;
      var dx = rippleAmplitude * Math.Sin((2 * Math.PI * y / rippleLength) + ripplePhase);
      for (var x = 0; x < width; x++)
      {
        var dy = amplitude * Math.Sin((2 * Math.PI * x / waveLength) + phase);
        SampleBilinear(source, lease.Stride, width, height, (float)(x + dx), (float)(y + dy), lease.Pixels, row + (x * BytesPerPixel));
      }
    }
  }

  public static void AddPixelNoise(FacadeImage image, float gaussianSigma, float saltPepperRate, Random random)
  {
    gaussianSigma = Math.Clamp(gaussianSigma, 0f, 255f);
    saltPepperRate = Math.Clamp(saltPepperRate, 0f, 1f);
    if (gaussianSigma == 0 && saltPepperRate == 0)
      return;

    var width = image.Width;
    var height = image.Height;
    using var lease = image.AcquirePixels();
    if (gaussianSigma > 0)
    {
      for (var y = 0; y < height; y++)
      {
        var row = y * lease.Stride;
        for (var x = 0; x < width; x++)
        {
          var offset = row + (x * BytesPerPixel);
          lease.Pixels[offset] = ClampByte(lease.Pixels[offset] + (NextGaussian(random) * gaussianSigma));
          lease.Pixels[offset + 1] = ClampByte(lease.Pixels[offset + 1] + (NextGaussian(random) * gaussianSigma));
          lease.Pixels[offset + 2] = ClampByte(lease.Pixels[offset + 2] + (NextGaussian(random) * gaussianSigma));
        }
      }
    }

    var count = (int)(width * height * saltPepperRate);
    for (var i = 0; i < count; i++)
    {
      var x = random.Next(width);
      var y = random.Next(height);
      var value = random.Next(2) == 0 ? byte.MinValue : byte.MaxValue;
      var offset = (y * lease.Stride) + (x * BytesPerPixel);
      lease.Pixels[offset] = value;
      lease.Pixels[offset + 1] = value;
      lease.Pixels[offset + 2] = value;
    }
  }

  public static void EraseLine(FacadeImage image, PointF from, PointF to, float width)
  {
    var radius = Math.Max(0.5f, width / 2f);
    var minX = Math.Max(0, (int)MathF.Floor(Math.Min(from.X, to.X) - radius - 1));
    var maxX = Math.Min(image.Width - 1, (int)MathF.Ceiling(Math.Max(from.X, to.X) + radius + 1));
    var minY = Math.Max(0, (int)MathF.Floor(Math.Min(from.Y, to.Y) - radius - 1));
    var maxY = Math.Min(image.Height - 1, (int)MathF.Ceiling(Math.Max(from.Y, to.Y) + radius + 1));
    if (minX > maxX || minY > maxY)
      return;

    using var lease = image.AcquirePixels();
    for (var y = minY; y <= maxY; y++)
    {
      var row = y * lease.Stride;
      for (var x = minX; x <= maxX; x++)
      {
        var distance = DistanceToSegment(x + 0.5f, y + 0.5f, from, to);
        var keep = Math.Clamp(distance - radius, 0f, 1f);
        if (keep >= 1)
          continue;

        var offset = row + (x * BytesPerPixel);
        lease.Pixels[offset + 3] = (byte)MathF.Round(lease.Pixels[offset + 3] * keep);
      }
    }
  }

  public static void EraseCircle(FacadeImage image, PointF center, float radius)
  {
    var minX = Math.Max(0, (int)MathF.Floor(center.X - radius - 1));
    var maxX = Math.Min(image.Width - 1, (int)MathF.Ceiling(center.X + radius + 1));
    var minY = Math.Max(0, (int)MathF.Floor(center.Y - radius - 1));
    var maxY = Math.Min(image.Height - 1, (int)MathF.Ceiling(center.Y + radius + 1));
    if (minX > maxX || minY > maxY)
      return;

    using var lease = image.AcquirePixels();
    for (var y = minY; y <= maxY; y++)
    {
      var row = y * lease.Stride;
      var dy = (y + 0.5f) - center.Y;
      for (var x = minX; x <= maxX; x++)
      {
        var dx = (x + 0.5f) - center.X;
        var distance = MathF.Sqrt((dx * dx) + (dy * dy));
        var keep = Math.Clamp(distance - radius, 0f, 1f);
        if (keep >= 1)
          continue;

        var offset = row + (x * BytesPerPixel);
        lease.Pixels[offset + 3] = (byte)MathF.Round(lease.Pixels[offset + 3] * keep);
      }
    }
  }

  public static Rgba32 JitterColor(Rgba32 color, float jitter, Random random)
  {
    jitter = Math.Clamp(jitter, 0f, 1f);
    if (jitter == 0)
      return color;

    var range = jitter * 255;
    return new Rgba32(
      ClampByte(color.R + SymmetricFloat(random, range)),
      ClampByte(color.G + SymmetricFloat(random, range)),
      ClampByte(color.B + SymmetricFloat(random, range)),
      color.A);
  }

  public static float NextFloat(Random random, float min, float max)
  {
    if (max < min)
      (min, max) = (max, min);
    return min + ((float)random.NextDouble() * (max - min));
  }

  public static float SymmetricFloat(Random random, float maxMagnitude)
    => maxMagnitude <= 0 ? 0 : NextFloat(random, -maxMagnitude, maxMagnitude);

  public static float NextGaussian(Random random)
  {
    var u1 = 1.0 - random.NextDouble();
    var u2 = random.NextDouble();
    return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
  }

  public static byte ClampByte(float value) => (byte)Math.Clamp(MathF.Round(value), 0, 255);

  private static byte Lerp(byte from, byte to, float t) => (byte)MathF.Round(from + ((to - from) * t));

  private static float DistanceToSegment(float x, float y, PointF from, PointF to)
  {
    var dx = to.X - from.X;
    var dy = to.Y - from.Y;
    var lengthSquared = (dx * dx) + (dy * dy);
    if (lengthSquared <= 0.0001f)
      return MathF.Sqrt(((x - from.X) * (x - from.X)) + ((y - from.Y) * (y - from.Y)));

    var t = Math.Clamp((((x - from.X) * dx) + ((y - from.Y) * dy)) / lengthSquared, 0f, 1f);
    var nearestX = from.X + (t * dx);
    var nearestY = from.Y + (t * dy);
    return MathF.Sqrt(((x - nearestX) * (x - nearestX)) + ((y - nearestY) * (y - nearestY)));
  }

  private static void SampleBilinear(byte[] source, int sourceStride, int width, int height, float x, float y, Span<byte> destination, int destinationOffset)
  {
    x = Math.Clamp(x, 0, width - 1);
    y = Math.Clamp(y, 0, height - 1);
    var x0 = (int)x;
    var y0 = (int)y;
    var x1 = Math.Min(x0 + 1, width - 1);
    var y1 = Math.Min(y0 + 1, height - 1);
    var fx = x - x0;
    var fy = y - y0;

    var topLeft = (y0 * sourceStride) + (x0 * BytesPerPixel);
    var topRight = (y0 * sourceStride) + (x1 * BytesPerPixel);
    var bottomLeft = (y1 * sourceStride) + (x0 * BytesPerPixel);
    var bottomRight = (y1 * sourceStride) + (x1 * BytesPerPixel);

    for (var channel = 0; channel < BytesPerPixel; channel++)
    {
      var top = source[topLeft + channel] + ((source[topRight + channel] - source[topLeft + channel]) * fx);
      var bottom = source[bottomLeft + channel] + ((source[bottomRight + channel] - source[bottomLeft + channel]) * fx);
      destination[destinationOffset + channel] = (byte)Math.Clamp(MathF.Round(top + ((bottom - top) * fy)), 0, 255);
    }
  }
}
