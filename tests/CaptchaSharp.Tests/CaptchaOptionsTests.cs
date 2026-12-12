namespace CaptchaSharp.Tests;

public class CaptchaOptionsTests
{
  [Fact]
  public void DefaultOptions_HaveExpectedValues()
  {
    var options = new CaptchaOptions();

    Assert.Equal((ushort)180, options.Width);
    Assert.Equal((ushort)50, options.Height);
    Assert.Equal((byte)29, options.FontSize);
    Assert.Equal(EncoderTypes.Png, options.EncoderType);
    Assert.Equal(ImageFormat.Png, options.ToSaveOptions().Format);
    Assert.Equal((byte)5, options.DrawLines);
    Assert.Equal((ushort)800, options.NoiseRate);
    Assert.Equal((byte)5, options.MaxRotationDegrees);
    Assert.Equal(0.7f, options.MinLineThickness);
    Assert.Equal(2.0f, options.MaxLineThickness);
    Assert.NotEmpty(options.Fonts);
    Assert.NotEmpty(options.TextColor);
    Assert.NotEmpty(options.DrawLinesColor);
    Assert.NotEmpty(options.NoiseRateColor);
    Assert.NotEmpty(options.BackgroundColor);
    Assert.NotEmpty(options.BackgroundGradientColors);
  }

  [Fact]
  public void ApplyPreset_Legacy_ResetsAntiAiSettingsButKeepsAppearance()
  {
    var defaults = new CaptchaOptions();
    var options = new CaptchaOptions { Width = 300 }.ApplyPreset(CaptchaDifficulty.Hard);

    _ = options.ApplyPreset(CaptchaDifficulty.Legacy);

    Assert.Equal((ushort)300, options.Width);
    Assert.Equal(defaults.DrawLines, options.DrawLines);
    Assert.Equal(defaults.NoiseRate, options.NoiseRate);
    Assert.False(options.RandomFontPerCharacter);
    Assert.Equal(0, options.MaxCharacterRotationDegrees);
    Assert.Equal(0, options.CharacterOverlap);
    Assert.Equal(0, options.WarpAmplitude);
    Assert.Equal(0, options.InterferenceCurves);
    Assert.Equal(0, options.DecoyCharacters);
    Assert.Equal(0, options.GaussianNoiseSigma);
    Assert.Equal(0, options.HollowCharacterProbability);
    Assert.Equal(0, options.OcclusionShapes);
  }

  [Fact]
  public void ApplyPreset_AllowsOverridingIndividualSettings()
  {
    var options = new CaptchaOptions().ApplyPreset(CaptchaDifficulty.Hard);
    options.DecoyCharacters = 0;

    Assert.Equal(0, options.DecoyCharacters);
    Assert.True(options.InterferenceCurves > 0);
  }

  [Fact]
  public void ApplyPreset_WithUnknownDifficulty_Throws()
    => Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaOptions().ApplyPreset((CaptchaDifficulty)99));

  [Fact]
  public void ApplyMotionPreset_SetsMotionConfigurationAndKeepsFonts()
  {
    var fonts = new[] { FontRef.BuiltIn, FontRef.Family("Arial") };
    var options = new CaptchaOptions { Fonts = fonts }.ApplyMotionPreset();

    Assert.Equal(fonts, options.Fonts);
    Assert.Equal((ushort)240, options.Width);
    Assert.Equal((ushort)80, options.Height);
    Assert.Equal(0, options.CharacterOverlap);
    Assert.True(options.AnimationFrames > 0);
    Assert.Equal(MotionStyle.StaticBackground, options.MotionStyle);
    Assert.Equal(MotionDirection.Any, options.MotionDirection);
  }
}
