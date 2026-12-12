namespace CaptchaSharp;

/// <summary>
/// Renders captcha images. Implementations must be thread-safe.
/// </summary>
public interface ICaptchaRenderer
{
  /// <summary>
  /// Renders <paramref name="stringText"/> as a captcha image (PNG/JPEG/GIF, or an animated GIF in motion mode)
  /// and returns the encoded bytes.
  /// </summary>
  byte[] Generate(string stringText);
}
