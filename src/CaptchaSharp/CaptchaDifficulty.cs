namespace CaptchaSharp;

/// <summary>
/// Predefined combinations of anti-OCR / anti-AI distortion settings.
/// Apply one with <see cref="CaptchaOptions.ApplyPreset(CaptchaDifficulty)"/> and then override any individual option.
/// </summary>
public enum CaptchaDifficulty
{
  /// <summary>Original rendering (lines + dots + small global rotation). All anti-AI techniques disabled.</summary>
  Legacy = 0,

  /// <summary>Light per-character distortion, mild warp and noise. Very readable for humans.</summary>
  Easy = 1,

  /// <summary>Balanced: all techniques enabled at moderate strength.</summary>
  Medium = 2,

  /// <summary>Aggressive distortion. Strongest against OCR and vision models, harder for humans too.</summary>
  Hard = 3,
}
