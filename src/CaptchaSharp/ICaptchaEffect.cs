namespace CaptchaSharp;

/// <summary>
/// A custom post-processing stage executed on the final-size captcha image right before encoding.
/// Register implementations through <see cref="CaptchaOptions.CustomEffects"/>.
/// </summary>
public interface ICaptchaEffect
{
  /// <summary>Modifies <paramref name="image"/> in place.</summary>
  void Apply(FacadeImage image, CaptchaEffectContext context);
}

/// <summary>
/// Per-generation information passed to <see cref="ICaptchaEffect"/> implementations.
/// </summary>
/// <param name="Text">The captcha answer being rendered.</param>
/// <param name="Options">The options used for this captcha.</param>
/// <param name="Random">The random source for this generation (honours <see cref="CaptchaOptions.Seed"/>).</param>
public sealed record CaptchaEffectContext(string Text, CaptchaOptions Options, Random Random);
