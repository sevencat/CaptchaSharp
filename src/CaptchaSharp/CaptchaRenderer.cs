using CaptchaSharp.Rendering;

namespace CaptchaSharp;

/// <summary>
/// Default <see cref="ICaptchaRenderer"/> built on Sevencat.ImageFacade. The backend is supplied by the caller, so the same
/// captcha code runs on the pure managed software backend, SkiaSharp, OpenCV or ImageSharp without changes.
/// The renderer is thread-safe as long as the shared <see cref="ImageEngine"/> is.
/// </summary>
public sealed class CaptchaRenderer : ICaptchaRenderer, IDisposable
{
  private const float TextLayerOpacity = 0.80f;
  private const int TextMargin = 2;
  private const int MinimumSeamlessPeriod = 64;

  private static readonly (MotionDirection Direction, int X, int Y)[] Directions =
  [
    (MotionDirection.Down, 0, 1),
    (MotionDirection.Up, 0, -1),
    (MotionDirection.Left, -1, 0),
    (MotionDirection.Right, 1, 0),
  ];

  private readonly CaptchaOptions _options;
  private readonly ImageEngine _engine;
  private readonly bool _ownsEngine;
  private bool _disposed;

  /// <summary>Creates a renderer.</summary>
  /// <param name="options">Rendering settings. They are read on every call, so don't mutate them while generating.</param>
  /// <param name="engine">
  /// Engine used for every image operation. It must be able to encode the configured format for static captchas
  /// (motion captchas are written by the built-in GIF writer and only need drawing support).
  /// </param>
  /// <param name="ownsEngine">When true, disposing the renderer disposes <paramref name="engine"/>.</param>
  public CaptchaRenderer(CaptchaOptions options, ImageEngine engine, bool ownsEngine = false)
  {
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(engine);
    _options = options;
    _engine = engine;
    _ownsEngine = ownsEngine;
  }

  /// <summary>Creates a renderer that owns a new <see cref="ImageEngine"/> over <paramref name="backend"/>.</summary>
  /// <param name="options">Rendering settings.</param>
  /// <param name="backend">Backend providing drawing and codecs, e.g. <c>ImageFacade.SdcbSimdCodecs.SoftwareBackend</c>.</param>
  public CaptchaRenderer(CaptchaOptions options, ImageFacade.Backends.IImageBackend backend)
    : this(options, new ImageEngine(backend, ownsBackend: true), ownsEngine: true)
  {
  }

  /// <inheritdoc/>
  /// <exception cref="ArgumentNullException"><paramref name="stringText"/> is null.</exception>
  /// <exception cref="InvalidOperationException">The engine cannot encode the configured static image format.</exception>
  public byte[] Generate(string stringText)
  {
    ArgumentNullException.ThrowIfNull(stringText);
    ObjectDisposedException.ThrowIf(_disposed, this);

    // One RNG per call: generation is thread-safe and reproducible when a seed is configured.
    var random = _options.Seed is { } seed ? new Random(seed) : new Random();
    using var scratch = _engine.Create(1, 1);

    var layout = LayoutGlyphs(scratch, stringText, random);
    if (_options.AnimationFrames > 0)
      return GenerateMotion(layout, random);

    using var canvas = _engine.Create(layout.CanvasWidth, layout.CanvasHeight);
    DrawBackground(canvas, random);
    DrawDecoys(scratch, canvas, random);
    DrawLegacyLines(canvas, random);

    using (var textLayer = _engine.Create(layout.CanvasWidth, layout.CanvasHeight))
    {
      DrawGlyphs(textLayer, layout);
      DrawInterferenceCurves(textLayer, random, layout.Band);
      DrawOcclusion(textLayer, random, layout.Band);
      RasterOps.Rotate(textLayer, GetRotationDegrees(random), GetRotationPivot(random, layout));
      RasterOps.CompositeOver(canvas, textLayer, TextLayerOpacity);
    }

    DrawLegacyNoise(canvas, random);

    _ = canvas.Resize(new ResizeOptions
    {
      Width = _options.Width,
      Height = _options.Height,
      Mode = ResizeMode.Stretch,
      Sampler = Sampler.Bicubic,
    });

    RasterOps.Warp(canvas, _options.WarpAmplitude, _options.WarpWavelength, _options.RippleAmplitude, random);
    RasterOps.AddPixelNoise(canvas, _options.GaussianNoiseSigma, _options.SaltPepperRate, random);

    ApplyCustomEffects(canvas, stringText, random);

    var saveOptions = _options.ToSaveOptions();
    if (!_engine.CanEncode(saveOptions.Format!.Value))
      throw new InvalidOperationException(
        $"The ImageEngine backed by '{_engine.Backend.Name}' cannot encode {saveOptions.Format}. " +
        "Pass an engine whose backend ships codecs (for example the SoftwareBackend from " +
        "Sevencat.ImageFacade.SdcbSimdCodecsAio).");

    return canvas.Encode(saveOptions);
  }

  /// <inheritdoc/>
  public void Dispose()
  {
    if (_disposed)
      return;

    _disposed = true;
    if (_ownsEngine)
      _engine.Dispose();
  }

  private LayoutResult LayoutGlyphs(FacadeImage scratch, string text, Random random)
  {
    var fonts = _options.Fonts is { Length: > 0 } configured ? configured : [FontRef.BuiltIn];
    var fontSize = Math.Max(1, (float)_options.FontSize);
    var baseFont = Pick(random, fonts);

    var overlap = Math.Clamp(_options.CharacterOverlap, 0f, 0.6f);
    var hollowProbability = Math.Clamp(_options.HollowCharacterProbability, 0f, 1f);
    var minScale = _options.MinCharacterScale > 0 ? _options.MinCharacterScale : 1f;
    var maxScale = _options.MaxCharacterScale > 0 ? _options.MaxCharacterScale : 1f;
    var startWith = random.Next(5, 10);

    var glyphs = new List<PlacedGlyph>(text.Length);
    float position = 0;
    foreach (var character in text)
    {
      var font = _options.RandomFontPerCharacter ? Pick(random, fonts) : baseFont;
      var scale = RasterOps.NextFloat(random, minScale, maxScale);
      var size = Math.Max(1, fontSize * scale);
      var hollow = hollowProbability > 0 && random.NextDouble() < hollowProbability;
      var mask = GlyphRenderer.Render(
        _engine,
        scratch,
        character.ToString(),
        font,
        size,
        hollow ? _options.HollowOutlineThickness : 0);

      glyphs.Add(new PlacedGlyph(
        mask,
        RasterOps.JitterColor(Pick(random, _options.TextColor), _options.ColorJitter, random),
        startWith + position,
        RasterOps.SymmetricFloat(random, _options.MaxCharacterRotationDegrees),
        RasterOps.SymmetricFloat(random, _options.MaxCharacterSkewDegrees),
        RasterOps.SymmetricFloat(random, _options.MaxBaselineJitter)));

      position += (mask.Advance * (1 - overlap)) + _options.CharacterSpacing;
    }

    // The band is measured from the actual ink of the glyphs (relative to the baseline), so per-character scaling and
    // jitter can never push a character outside the canvas.
    var minTop = 0f;
    var maxBottom = 0f;
    var maxRight = 0f;
    foreach (var glyph in glyphs)
    {
      var mask = glyph.Mask;
      minTop = Math.Min(minTop, mask.InkTop - mask.BaselineY + glyph.Jitter);
      maxBottom = Math.Max(maxBottom, mask.InkBottom - mask.BaselineY + glyph.Jitter);
      maxRight = Math.Max(maxRight, glyph.X + mask.InkRight - mask.PenOffsetX);
    }

    var bandHeight = Math.Max(1f, maxBottom - minTop);
    var canvasHeight = Math.Max((int)_options.Height, (int)Math.Ceiling(bandHeight) + (2 * TextMargin));
    var slack = Math.Max(0f, canvasHeight - bandHeight - (2 * TextMargin));
    var bandTop = TextMargin + (slack * RasterOps.NextFloat(random, 0.25f, 0.75f));
    var baseline = bandTop - minTop;
    var canvasWidth = Math.Max((int)Math.Ceiling(Math.Max(position, maxRight)) + 5, 10);

    return new LayoutResult(glyphs, canvasWidth, canvasHeight, new RectF(0, bandTop, canvasWidth, bandHeight), baseline);
  }

  private byte[] GenerateMotion(LayoutResult layout, Random random)
  {
    var width = (int)_options.Width;
    var height = (int)_options.Height;
    var mask = new bool[width * height];

    // Glyphs are always filled: outlines and small occlusion holes are anti-OCR tricks for static images and only make
    // motion-defined text harder for humans.
    using (var textLayer = _engine.Create(layout.CanvasWidth, layout.CanvasHeight))
    {
      DrawGlyphs(textLayer, layout);
      DrawInterferenceCurves(textLayer, random, layout.Band);
      _ = textLayer.Resize(new ResizeOptions
      {
        Width = width,
        Height = height,
        Mode = ResizeMode.Stretch,
        Sampler = Sampler.Bicubic,
      });

      RasterOps.Warp(textLayer, _options.WarpAmplitude, _options.WarpWavelength, _options.RippleAmplitude, random);

      var pixels = textLayer.CopyPixels();
      for (var i = 0; i < mask.Length; i++)
        mask[i] = pixels[(i * 4) + 3] >= 128;
    }

    // Two independent dot textures (in cells of dotSize x dotSize pixels) with identical density,
    // so a single frame is uniform noise everywhere. Only the characters' texture moves unless OppositeScroll is chosen.
    var dotSize = Math.Max(1, (int)_options.MotionDotSize);
    var speed = Math.Max(1, (int)_options.MotionSpeed);
    var (directionX, directionY) = PickDirection(random);

    // Along the motion axis both textures repeat every AnimationFrames * MotionSpeed pixels, so the animation loops
    // seamlessly. Both textures share the same period, so the repetition doesn't distinguish text from background.
    var fullWidth = ((width + dotSize - 1) / dotSize) * dotSize;
    var fullHeight = ((height + dotSize - 1) / dotSize) * dotSize;
    var travel = _options.AnimationFrames * speed;
    var seamless = travel >= MinimumSeamlessPeriod && travel % dotSize == 0;
    var textureWidth = directionX != 0 && seamless ? travel : fullWidth;
    var textureHeight = directionY != 0 && seamless ? travel : fullHeight;
    var cellsX = textureWidth / dotSize;
    var cellsY = textureHeight / dotSize;
    var density = Math.Clamp(_options.MotionNoiseDensity, 0.1f, 0.9f);
    var foreground = new bool[cellsX * cellsY];
    var background = new bool[cellsX * cellsY];
    for (var i = 0; i < foreground.Length; i++)
    {
      foreground[i] = random.NextDouble() < density;
      background[i] = random.NextDouble() < density;
    }

    var dark = Pick(random, _options.TextColor).WithAlpha(255);
    var light = Pick(random, _options.BackgroundColor).WithAlpha(255);
    var refreshRate = Math.Clamp(_options.MotionNoiseRefreshRate, 0f, 0.9f);
    var backgroundMoves = _options.MotionStyle == MotionStyle.OppositeScroll;

    var frames = new List<byte[]>(_options.AnimationFrames);
    for (var f = 0; f < _options.AnimationFrames; f++)
    {
      var shiftX = f * speed * directionX;
      var shiftY = f * speed * directionY;
      if (f > 0 && refreshRate > 0)
      {
        for (var i = 0; i < foreground.Length; i++)
        {
          if (random.NextDouble() < refreshRate)
            foreground[i] = random.NextDouble() < density;
          if (backgroundMoves && random.NextDouble() < refreshRate)
            background[i] = random.NextDouble() < density;
        }
      }

      var frame = new byte[width * height];
      for (var y = 0; y < height; y++)
      {
        var foregroundRow = Mod(y - shiftY, textureHeight) / dotSize * cellsX;
        var backgroundRow = Mod(backgroundMoves ? y + shiftY : y, textureHeight) / dotSize * cellsX;
        for (var x = 0; x < width; x++)
        {
          var on = mask[(y * width) + x]
            ? foreground[foregroundRow + (Mod(x - shiftX, textureWidth) / dotSize)]
            : background[backgroundRow + (Mod(backgroundMoves ? x + shiftX : x, textureWidth) / dotSize)];
          frame[(y * width) + x] = on ? (byte)1 : (byte)0;
        }
      }

      frames.Add(frame);
    }

    var delay = Math.Max(2, _options.AnimationFrameDelayMilliseconds / 10);
    return GifWriter.Encode(width, height, light, dark, frames, delay);
  }

  private void DrawBackground(FacadeImage canvas, Random random)
  {
    var background = Pick(random, _options.BackgroundColor);
    _ = canvas.Clear(background);

    if (_options.BackgroundGradient && _options.BackgroundGradientColors is { Length: > 0 } gradientColors)
    {
      var angle = (float)(random.NextDouble() * Math.PI * 2);
      RasterOps.FillLinearGradient(canvas, Pick(random, gradientColors), Pick(random, gradientColors), angle);
    }

    var intensity = Math.Clamp(_options.BackgroundTextureIntensity, 0f, 1f);
    if (intensity <= 0)
      return;

    var palette = _options.TextColor.Concat(_options.DrawLinesColor).ToArray();
    if (palette.Length == 0)
      palette = [background];

    var blotches = (int)(canvas.Width * canvas.Height / 150f * intensity);
    for (var i = 0; i < blotches; i++)
    {
      var color = Pick(random, palette).WithAlpha((byte)(RasterOps.NextFloat(random, 0.05f, 0.3f) * intensity * 255));
      var rect = new RectF(
        random.Next(0, canvas.Width),
        random.Next(0, canvas.Height),
        RasterOps.NextFloat(random, 2, 12),
        RasterOps.NextFloat(random, 2, 8));
      _ = canvas.FillEllipse(rect, color);
    }

    var strokes = (int)(canvas.Width / 6f * intensity);
    for (var i = 0; i < strokes; i++)
    {
      var start = new PointF(random.Next(0, canvas.Width), random.Next(0, canvas.Height));
      var end = new PointF(start.X + RasterOps.NextFloat(random, -25, 25), start.Y + RasterOps.NextFloat(random, -15, 15));
      var color = Pick(random, palette).WithAlpha((byte)(RasterOps.NextFloat(random, 0.15f, 0.5f) * intensity * 255));
      _ = canvas.DrawLine(start, end, color, RasterOps.NextFloat(random, 0.5f, 1.5f));
    }
  }

  private void DrawDecoys(FacadeImage scratch, FacadeImage canvas, Random random)
  {
    if (_options.DecoyCharacters == 0)
      return;

    var fonts = _options.Fonts is { Length: > 0 } configured ? configured : [FontRef.BuiltIn];
    var alphabet = _options.DecoyAlphabet is { Length: > 0 } custom ? custom : CaptchaAlphabets.Default;
    var opacity = Math.Clamp(_options.DecoyOpacity, 0f, 1f);
    var fontSize = Math.Max(1, (float)_options.FontSize);

    for (var i = 0; i < _options.DecoyCharacters; i++)
    {
      var size = fontSize * RasterOps.NextFloat(random, 0.5f, 1.1f);
      var mask = GlyphRenderer.Render(_engine, scratch, Pick(random, alphabet).ToString(), Pick(random, fonts), size, 0);
      if (mask.IsEmpty)
        continue;

      var x = random.Next(-5, Math.Max(1, canvas.Width - 5));
      var y = random.Next(-5, Math.Max(1, canvas.Height - 15));
      var pivot = mask.Pivot;
      var transform =
        Matrix3x2.CreateTranslation(-pivot.X, -pivot.Y) *
        Matrix3x2.CreateRotation(DegreesToRadians(RasterOps.SymmetricFloat(random, 45))) *
        Matrix3x2.CreateTranslation(pivot.X + x - mask.PenOffsetX, pivot.Y + y + size - mask.BaselineY);

      var color = Pick(random, _options.TextColor).WithAlpha((byte)(opacity * 255));
      GlyphRenderer.Draw(canvas, mask, transform, color);
    }
  }

  private static void DrawGlyphs(FacadeImage layer, LayoutResult layout)
  {
    foreach (var glyph in layout.Glyphs)
    {
      if (glyph.Mask.IsEmpty)
        continue;

      var pivot = glyph.Mask.Pivot;
      var transform =
        Matrix3x2.CreateTranslation(-pivot.X, -pivot.Y) *
        Matrix3x2.CreateSkew(DegreesToRadians(glyph.Skew), 0) *
        Matrix3x2.CreateRotation(DegreesToRadians(glyph.Rotation)) *
        Matrix3x2.CreateTranslation(
          pivot.X + glyph.X - glyph.Mask.PenOffsetX,
          pivot.Y + layout.Baseline + glyph.Jitter - glyph.Mask.BaselineY);

      GlyphRenderer.Draw(layer, glyph.Mask, transform, glyph.Color);
    }
  }

  private void DrawLegacyLines(FacadeImage canvas, Random random)
  {
    if (_options.DrawLines == 0)
      return;

    for (var i = 0; i < _options.DrawLines; i++)
    {
      var x0 = random.Next(0, Math.Max(1, random.Next(0, 30)));
      var y0 = random.Next(10, Math.Max(11, canvas.Height));
      var x1 = random.Next(Math.Max(0, canvas.Width - random.Next(0, (int)(canvas.Width * 0.25))), Math.Max(1, canvas.Width));
      var y1 = random.Next(0, Math.Max(1, canvas.Height));
      _ = canvas.DrawLine(
        new PointF(x0, y0),
        new PointF(x1, y1),
        Pick(random, _options.DrawLinesColor),
        RasterOps.NextFloat(random, _options.MinLineThickness, _options.MaxLineThickness));
    }
  }

  private void DrawInterferenceCurves(FacadeImage layer, Random random, RectF band)
  {
    if (_options.InterferenceCurves == 0)
      return;

    var palette = _options.InterferenceCurvesUseTextColor ? _options.TextColor : _options.DrawLinesColor;
    if (palette.Length == 0)
      palette = _options.TextColor;

    var top = band.Top + (band.Height * 0.15f);
    var bottom = band.Bottom - (band.Height * 0.15f);
    var points = new PointF[25];
    for (var i = 0; i < _options.InterferenceCurves; i++)
    {
      var start = new PointF(RasterOps.NextFloat(random, 0, layer.Width * 0.1f), RasterOps.NextFloat(random, top, bottom));
      var control1 = new PointF(RasterOps.NextFloat(random, layer.Width * 0.2f, layer.Width * 0.45f), RasterOps.NextFloat(random, band.Top - 10, band.Bottom + 10));
      var control2 = new PointF(RasterOps.NextFloat(random, layer.Width * 0.55f, layer.Width * 0.8f), RasterOps.NextFloat(random, band.Top - 10, band.Bottom + 10));
      var end = new PointF(RasterOps.NextFloat(random, layer.Width * 0.9f, layer.Width), RasterOps.NextFloat(random, top, bottom));

      for (var step = 0; step < points.Length; step++)
      {
        var t = step / (float)(points.Length - 1);
        points[step] = CubicBezier(start, control1, control2, end, t);
      }

      _ = layer.DrawPolyline(
        points,
        Pick(random, palette),
        RasterOps.NextFloat(random, _options.InterferenceCurveMinThickness, _options.InterferenceCurveMaxThickness));
    }
  }

  private void DrawOcclusion(FacadeImage layer, Random random, RectF band)
  {
    if (_options.OcclusionShapes == 0)
      return;

    var fontSize = Math.Max(1, (float)_options.FontSize);
    for (var i = 0; i < _options.OcclusionShapes; i++)
    {
      var center = new PointF(
        RasterOps.NextFloat(random, 0, layer.Width),
        RasterOps.NextFloat(random, band.Top, band.Bottom));

      if (random.Next(2) == 0)
      {
        var length = fontSize * RasterOps.NextFloat(random, 0.4f, 0.9f);
        var angle = random.NextDouble() * Math.PI;
        var deltaX = (float)Math.Cos(angle) * length / 2;
        var deltaY = (float)Math.Sin(angle) * length / 2;
        RasterOps.EraseLine(
          layer,
          new PointF(center.X - deltaX, center.Y - deltaY),
          new PointF(center.X + deltaX, center.Y + deltaY),
          RasterOps.NextFloat(random, 1.5f, 3f));
      }
      else
      {
        RasterOps.EraseCircle(layer, center, RasterOps.NextFloat(random, 1.5f, 3.5f));
      }
    }
  }

  private void DrawLegacyNoise(FacadeImage canvas, Random random)
  {
    if (_options.NoiseRate == 0)
      return;

    for (var i = 0; i < _options.NoiseRate; i++)
    {
      var point = new PointF(random.Next(0, canvas.Width), random.Next(0, canvas.Height));
      _ = canvas.DrawLine(point, point, Pick(random, _options.NoiseRateColor), RasterOps.NextFloat(random, 0.5f, 1.5f));
    }
  }

  private void ApplyCustomEffects(FacadeImage canvas, string text, Random random)
  {
    if (_options.CustomEffects is not { Count: > 0 } effects)
      return;

    var context = new CaptchaEffectContext(text, _options, random);
    foreach (var effect in effects)
      effect.Apply(canvas, context);
  }

  private int GetRotationDegrees(Random random)
    => _options.MaxRotationDegrees == 0 ? 0 : random.Next(0, _options.MaxRotationDegrees);

  private PointF GetRotationPivot(Random random, LayoutResult layout)
    => new(
      random.Next(10, Math.Max(11, layout.CanvasWidth)),
      random.Next(10, Math.Max(11, layout.CanvasHeight)));

  private (int X, int Y) PickDirection(Random random)
  {
    var allowed = Directions.Where(d => _options.MotionDirection.HasFlag(d.Direction)).ToArray();
    var (_, x, y) = allowed.Length == 0 ? Directions[0] : Pick(random, allowed);
    return (x, y);
  }

  private static PointF CubicBezier(PointF p0, PointF p1, PointF p2, PointF p3, float t)
  {
    var u = 1 - t;
    var tt = t * t;
    var uu = u * u;
    var uuu = uu * u;
    var ttt = tt * t;

    return new PointF(
      (uuu * p0.X) + (3 * uu * t * p1.X) + (3 * u * tt * p2.X) + (ttt * p3.X),
      (uuu * p0.Y) + (3 * uu * t * p1.Y) + (3 * u * tt * p2.Y) + (ttt * p3.Y));
  }

  private static int Mod(int value, int modulus) => ((value % modulus) + modulus) % modulus;

  private static float DegreesToRadians(float degrees) => degrees * MathF.PI / 180f;

  private static T Pick<T>(Random random, IReadOnlyList<T> items) => items.Count == 0
    ? throw new ArgumentException("The list must contain at least one item.", nameof(items))
    : items[random.Next(0, items.Count)];

  private static T Pick<T>(Random random, T[] items) => items.Length == 0
    ? throw new ArgumentException("The array must contain at least one item.", nameof(items))
    : items[random.Next(0, items.Length)];

  private sealed class PlacedGlyph(GlyphMask mask, Rgba32 color, float x, float rotation, float skew, float jitter)
  {
    public GlyphMask Mask { get; } = mask;
    public Rgba32 Color { get; } = color;
    public float X { get; } = x;
    public float Rotation { get; } = rotation;
    public float Skew { get; } = skew;
    public float Jitter { get; } = jitter;
  }

  private sealed class LayoutResult(List<PlacedGlyph> glyphs, int canvasWidth, int canvasHeight, RectF band, float baseline)
  {
    public List<PlacedGlyph> Glyphs { get; } = glyphs;
    public int CanvasWidth { get; } = canvasWidth;
    public int CanvasHeight { get; } = canvasHeight;
    public RectF Band { get; } = band;
    public float Baseline { get; } = baseline;
  }
}
