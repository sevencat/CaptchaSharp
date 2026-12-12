namespace CaptchaSharp.Tests;

public class CaptchaRendererTests
{
  [Fact]
  public void Generate_WithPngEncoder_ReturnsPngWithConfiguredDimensions()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions { EncoderType = EncoderTypes.Png };
    using var renderer = new CaptchaRenderer(options, engine);

    var bytes = renderer.Generate("AB12CD");

    Assert.NotEmpty(bytes);
    using var image = engine.Load(bytes);
    Assert.Equal(ImageFormat.Png, image.SourceFormat);
    Assert.Equal(options.Width, image.Width);
    Assert.Equal(options.Height, image.Height);
  }

  [Fact]
  public void Generate_WithJpegEncoder_ReturnsJpegWithConfiguredDimensions()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions { EncoderType = EncoderTypes.Jpeg };
    using var renderer = new CaptchaRenderer(options, engine);

    var bytes = renderer.Generate("XY98ZW");

    using var image = engine.Load(bytes);
    Assert.Equal(ImageFormat.Jpeg, image.SourceFormat);
    Assert.Equal(options.Width, image.Width);
    Assert.Equal(options.Height, image.Height);
  }

  [Fact]
  public void Generate_WithStaticGifEncoder_ReturnsGif()
  {
    using var engine = TestEngine.Create();
    if (!engine.CanEncode(ImageFormat.Gif))
      return; // Encoder support comes from the backend; SkiaSharp builds without GIF encoding skip this check.

    var options = new CaptchaOptions { EncoderType = EncoderTypes.Gif };
    using var renderer = new CaptchaRenderer(options, engine);

    var bytes = renderer.Generate("GIF42");

    using var image = engine.Load(bytes);
    Assert.Equal(ImageFormat.Gif, image.SourceFormat);
    Assert.Equal(options.Width, image.Width);
    Assert.Equal(options.Height, image.Height);
  }

  [Fact]
  public void Generate_WithCustomOptions_ReturnsImageWithCustomDimensions()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions
    {
      Width = 220,
      Height = 70,
      DrawLines = 3,
      NoiseRate = 100,
      MaxRotationDegrees = 8,
      TextColor = [Rgba32.FromHex(0x00008B), Rgba32.FromHex(0x8B0000)],
      BackgroundColor = [Rgba32.FromHex(0xD3D3D3)],
    };
    using var renderer = new CaptchaRenderer(options, engine);

    using var image = engine.Load(renderer.Generate(Extensions.GetUniqueKey(6)));
    Assert.Equal(220, image.Width);
    Assert.Equal(70, image.Height);
  }

  [Theory]
  [InlineData(CaptchaDifficulty.Legacy)]
  [InlineData(CaptchaDifficulty.Easy)]
  [InlineData(CaptchaDifficulty.Medium)]
  [InlineData(CaptchaDifficulty.Hard)]
  public void Generate_WithPreset_ReturnsImageWithConfiguredDimensions(CaptchaDifficulty difficulty)
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions().ApplyPreset(difficulty);
    using var renderer = new CaptchaRenderer(options, engine);

    foreach (var length in new[] { 4, 6, 8 })
    {
      using var image = engine.Load(renderer.Generate(Extensions.GetUniqueKey(length, CaptchaAlphabets.ConfusableFree)));
      Assert.Equal(options.Width, image.Width);
      Assert.Equal(options.Height, image.Height);
    }
  }

  public static TheoryData<string> Techniques =>
  [
    "per-character", "overlap", "warp", "curves", "background", "decoys", "pixel-noise", "hollow", "occlusion",
  ];

  [Theory]
  [MemberData(nameof(Techniques))]
  public void Generate_WithSingleTechniqueEnabled_ChangesOutputAndKeepsDimensions(string technique)
  {
    using var engine = TestEngine.Create();
    var baseline = new CaptchaOptions { Seed = 42 };
    var options = new CaptchaOptions { Seed = 42 };
    switch (technique)
    {
      case "per-character":
        options.MaxCharacterRotationDegrees = 30;
        options.MinCharacterScale = 0.8f;
        options.MaxCharacterScale = 1.2f;
        options.MaxCharacterSkewDegrees = 15;
        options.MaxBaselineJitter = 5;
        break;
      case "overlap":
        options.CharacterOverlap = 0.3f;
        break;
      case "warp":
        options.WarpAmplitude = 3;
        options.RippleAmplitude = 2;
        break;
      case "curves":
        options.InterferenceCurves = 3;
        break;
      case "background":
        options.BackgroundGradient = true;
        options.BackgroundTextureIntensity = 0.5f;
        break;
      case "decoys":
        options.DecoyCharacters = 4;
        break;
      case "pixel-noise":
        options.GaussianNoiseSigma = 15;
        options.SaltPepperRate = 0.02f;
        break;
      case "hollow":
        options.HollowCharacterProbability = 1;
        break;
      case "occlusion":
        options.OcclusionShapes = 5;
        break;
      default:
        throw new ArgumentOutOfRangeException(nameof(technique));
    }

    using var baselineRenderer = new CaptchaRenderer(baseline, engine);
    using var renderer = new CaptchaRenderer(options, engine);
    var expected = baselineRenderer.Generate("AB3CD7");
    var actual = renderer.Generate("AB3CD7");

    Assert.NotEqual(expected, actual);
    using var image = engine.Load(actual);
    Assert.Equal(options.Width, image.Width);
    Assert.Equal(options.Height, image.Height);
  }

  [Fact]
  public void Generate_WithSeed_IsDeterministic()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions { Seed = 1234 }.ApplyPreset(CaptchaDifficulty.Hard);
    using var renderer = new CaptchaRenderer(options, engine);

    Assert.Equal(renderer.Generate("HARD42"), renderer.Generate("HARD42"));
  }

  [Fact]
  public void Generate_WithoutSeed_ProducesDifferentImagesForSameText()
  {
    using var engine = TestEngine.Create();
    using var renderer = new CaptchaRenderer(new CaptchaOptions().ApplyPreset(CaptchaDifficulty.Medium), engine);

    Assert.NotEqual(renderer.Generate("SAME12"), renderer.Generate("SAME12"));
  }

  [Fact]
  public void Generate_CalledConcurrently_DoesNotThrow()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions().ApplyPreset(CaptchaDifficulty.Hard);
    using var renderer = new CaptchaRenderer(options, engine);
    var results = new byte[16][];

    _ = Parallel.For(0, results.Length, i => results[i] = renderer.Generate(Extensions.GetUniqueKey(6)));

    Assert.All(results, bytes =>
    {
      using var image = engine.Load(bytes);
      Assert.Equal(options.Width, image.Width);
    });
  }

  [Fact]
  public void Generate_WithCustomEffect_InvokesEffectOnFinalImage()
  {
    using var engine = TestEngine.Create();
    var effect = new RecordingEffect();
    var options = new CaptchaOptions { CustomEffects = [effect] };
    using var renderer = new CaptchaRenderer(options, engine);

    var bytes = renderer.Generate("FX42");

    Assert.Equal("FX42", effect.Text);
    Assert.Equal((options.Width, options.Height), effect.Size);
    using var image = engine.Load(bytes);
    var pixel = image.GetPixel(0, 0);
    Assert.Equal(new Rgba32(255, 0, 0, 255), pixel);
  }

  [Fact]
  public void Generate_WithDrawingOnlyEngine_Throws()
  {
    using var engine = new ImageEngine();
    using var renderer = new CaptchaRenderer(new CaptchaOptions(), engine);

    _ = Assert.Throws<InvalidOperationException>(() => renderer.Generate("TEST"));
  }

  [Fact]
  public void Generate_WithCharacterSpacing_SeparatesCharacters()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions
    {
      TextColor = [Rgba32.Black],
      BackgroundColor = [Rgba32.White],
      DrawLines = 0,
      NoiseRate = 0,
      MaxRotationDegrees = 0,
      CharacterSpacing = 14,
      Seed = 1,
    };
    using var renderer = new CaptchaRenderer(options, engine);

    using var image = engine.Load(renderer.Generate("HHHH"));
    Assert.Equal(4, CountInkGroups(image));
  }

  [Fact]
  public void Generate_WithMotionPreset_ReturnsAnimatedGif()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions { Seed = 7 }.ApplyMotionPreset();
    options.AnimationFrames = 4;
    using var renderer = new CaptchaRenderer(options, engine);

    var document = GifReader.Read(renderer.Generate("K7MP"));

    Assert.Equal(options.AnimationFrames, document.Frames.Count);
    Assert.Equal(0, document.LoopCount);
    Assert.Equal((options.Width, options.Height), (document.Width, document.Height));
    Assert.All(document.Frames, frame => Assert.Equal(Math.Max(2, options.AnimationFrameDelayMilliseconds / 10), frame.DelayHundredths));
  }

  [Fact]
  public void Generate_WithAnimationFrames_FramesAreUniformNoise()
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions
    {
      TextColor = [Rgba32.Black],
      BackgroundColor = [Rgba32.White],
      AnimationFrames = 12,
      Seed = 5,
    };
    using var renderer = new CaptchaRenderer(options, engine);

    var document = GifReader.Read(renderer.Generate("MOTION"));

    Assert.Equal(12, document.Frames.Count);
    for (var f = 0; f < document.Frames.Count; f++)
    {
      for (var y = 0; y < document.Height; y++)
      {
        var dark = 0;
        for (var x = 0; x < document.Width; x++)
        {
          if (document.IsDark(f, x, y))
            dark++;
        }

        Assert.InRange(dark / (double)document.Width, 0.25, 0.75);
      }
    }
  }

  [Theory]
  [InlineData(MotionStyle.StaticBackground, false)]
  [InlineData(MotionStyle.OppositeScroll, true)]
  public void Generate_WithMotionStyle_MovesBackgroundOnlyForOppositeScroll(MotionStyle style, bool backgroundMoves)
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions
    {
      TextColor = [Rgba32.Black],
      BackgroundColor = [Rgba32.White],
      AnimationFrames = 4,
      MotionStyle = style,
      Seed = 3,
    };
    using var renderer = new CaptchaRenderer(options, engine);

    // No text: every pixel belongs to the background.
    var document = GifReader.Read(renderer.Generate(""));
    var changed = false;
    for (var y = 0; y < document.Height && !changed; y++)
    {
      for (var x = 0; x < document.Width; x++)
      {
        if (document.IsDark(0, x, y) != document.IsDark(3, x, y))
        {
          changed = true;
          break;
        }
      }
    }

    Assert.Equal(backgroundMoves, changed);
  }

  [Theory]
  [InlineData(MotionDirection.Down, CaptchaDifficulty.Legacy)]
  [InlineData(MotionDirection.Up, CaptchaDifficulty.Legacy)]
  [InlineData(MotionDirection.Left, CaptchaDifficulty.Legacy)]
  [InlineData(MotionDirection.Right, CaptchaDifficulty.Easy)]
  public void Generate_WithMotionDirection_MovesTextThatWayAndLoopsSeamlessly(MotionDirection direction, CaptchaDifficulty distortion)
  {
    using var engine = TestEngine.Create();
    var options = new CaptchaOptions { Seed = 4 }.ApplyMotionPreset(distortion);
    options.MotionDirection = direction;
    options.MotionDotSize = 1;
    var (dx, dy) = Step(direction);
    using var renderer = new CaptchaRenderer(options, engine);

    var document = GifReader.Read(renderer.Generate("K7MP"));
    var last = document.Frames.Count - 1;

    var forward = MotionCoherence(document, 0, 1, dx, dy);
    var backward = MotionCoherence(document, 0, 1, -dx, -dy);
    Assert.True(forward > backward + 0.02, $"forward {forward:F3} vs backward {backward:F3}");

    // The jump from the last frame back to the first must look like any other step of the animation.
    Assert.InRange(Math.Abs(forward - MotionCoherence(document, last, 0, dx, dy)), 0, 0.02);
  }

  [Fact]
  public void Generate_WithAnyMotionDirection_VariesDirectionBetweenCaptchas()
  {
    using var engine = TestEngine.Create();
    MotionDirection[] candidates = [MotionDirection.Down, MotionDirection.Up, MotionDirection.Left, MotionDirection.Right];
    var seen = new HashSet<MotionDirection>();
    for (var seed = 0; seed < 12; seed++)
    {
      var options = new CaptchaOptions { Seed = seed }.ApplyMotionPreset();
      options.AnimationFrames = 8;
      using var renderer = new CaptchaRenderer(options, engine);
      var document = GifReader.Read(renderer.Generate("K7MP"));
      _ = seen.Add(candidates.MaxBy(d => MotionCoherence(document, 0, 1, Step(d).X, Step(d).Y)));
    }

    Assert.True(seen.Count >= 2, $"only saw {string.Join(", ", seen)}");
  }

  private static (int X, int Y) Step(MotionDirection direction) => direction switch
  {
    MotionDirection.Down => (0, 1),
    MotionDirection.Up => (0, -1),
    MotionDirection.Left => (-1, 0),
    MotionDirection.Right => (1, 0),
    _ => throw new ArgumentOutOfRangeException(nameof(direction)),
  };

  private static double MotionCoherence(GifDocument document, int from, int to, int dx, int dy)
  {
    var same = 0;
    for (var y = 0; y < document.Height; y++)
    {
      for (var x = 0; x < document.Width; x++)
      {
        var shiftedX = (x + dx + document.Width) % document.Width;
        var shiftedY = (y + dy + document.Height) % document.Height;
        if (document.IsDark(from, x, y) == document.IsDark(to, shiftedX, shiftedY))
          same++;
      }
    }

    return same / (double)(document.Width * document.Height);
  }

  private static int CountInkGroups(FacadeImage image)
  {
    var inked = new bool[image.Width];
    for (var x = 0; x < image.Width; x++)
    {
      for (var y = 0; y < image.Height; y++)
      {
        if (image.GetPixel(x, y).R < 160)
        {
          inked[x] = true;
          break;
        }
      }
    }

    var groups = 0;
    for (var x = 0; x < inked.Length; x++)
    {
      if (inked[x] && (x == 0 || !inked[x - 1]))
        groups++;
    }

    return groups;
  }

  private sealed class RecordingEffect : ICaptchaEffect
  {
    public string? Text { get; private set; }

    public (int Width, int Height) Size { get; private set; }

    public void Apply(FacadeImage image, CaptchaEffectContext context)
    {
      Text = context.Text;
      Size = (image.Width, image.Height);
      _ = image.FillRectangle(new RectF(0, 0, 1, 1), Rgba32.Red);
    }
  }
}
