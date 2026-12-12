namespace CaptchaSharp;

/// <summary>
/// Helpers for encoder options, content types, random answers and random numbers.
/// </summary>
public static class Extensions
{
  private static readonly char[] Chars = CaptchaAlphabets.Default;

  /// <summary>Returns the <see cref="SaveOptions"/> matching <paramref name="encoderType"/>.</summary>
  /// <exception cref="ArgumentException">The encoder type is unknown.</exception>
  public static SaveOptions GetSaveOptions(EncoderTypes encoderType)
  {
    ImageFormat format = encoderType switch
    {
      EncoderTypes.Png => ImageFormat.Png,
      EncoderTypes.Jpeg => ImageFormat.Jpeg,
      EncoderTypes.Gif => ImageFormat.Gif,
      _ => throw new ArgumentException($"Encoder '{encoderType}' not found!", nameof(encoderType)),
    };

    return new SaveOptions
    {
      Format = format,
      Quality = 90,
      CompressionLevel = encoderType == EncoderTypes.Png ? 6 : 0,
    };
  }

  /// <summary>Returns the MIME type of a static captcha image in <paramref name="encoderType"/> format.</summary>
  public static string GetContentType(EncoderTypes encoderType) => encoderType switch
  {
    EncoderTypes.Png => "image/png",
    EncoderTypes.Jpeg => "image/jpeg",
    EncoderTypes.Gif => "image/gif",
    _ => "application/octet-stream",
  };

  /// <summary>
  /// Detects the MIME type of an encoded image from its magic bytes.
  /// Returns <c>application/octet-stream</c> for unknown data.
  /// </summary>
  public static string DetectContentType(ReadOnlySpan<byte> image)
  {
    if (image.Length >= 8 &&
        image[0] == 0x89 && image[1] == 0x50 && image[2] == 0x4E && image[3] == 0x47 &&
        image[4] == 0x0D && image[5] == 0x0A && image[6] == 0x1A && image[7] == 0x0A)
      return "image/png";

    if (image.Length >= 3 && image[0] == 0xFF && image[1] == 0xD8 && image[2] == 0xFF)
      return "image/jpeg";

    if (image.Length >= 6 &&
        image[0] == (byte)'G' && image[1] == (byte)'I' && image[2] == (byte)'F' &&
        image[3] == (byte)'8' && (image[4] == (byte)'7' || image[4] == (byte)'9') && image[5] == (byte)'a')
      return "image/gif";

    if (image.Length >= 2 && image[0] == (byte)'B' && image[1] == (byte)'M')
      return "image/bmp";

    if (image.Length >= 12 &&
        image[0] == (byte)'R' && image[1] == (byte)'I' && image[2] == (byte)'F' && image[3] == (byte)'F' &&
        image[8] == (byte)'W' && image[9] == (byte)'E' && image[10] == (byte)'B' && image[11] == (byte)'P')
      return "image/webp";

    return "application/octet-stream";
  }

  /// <summary>
  /// Generates a cryptographically random answer of <paramref name="size"/> characters from <see cref="CaptchaAlphabets.Default"/>.
  /// </summary>
  public static string GetUniqueKey(int size) => GetUniqueKey(size, Chars);

  /// <summary>
  /// Generates a cryptographically random answer of <paramref name="size"/> characters from <paramref name="chars"/>
  /// (uniform, no modulo bias).
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="chars"/> is empty.</exception>
  public static string GetUniqueKey(int size, char[] chars)
  {
    ArgumentNullException.ThrowIfNull(chars);
    ArgumentOutOfRangeException.ThrowIfNegative(size);
    if (chars.Length == 0)
      throw new ArgumentException("The alphabet must contain at least one character.", nameof(chars));

    var result = new StringBuilder(size);
    for (var i = 0; i < size; i++)
      _ = result.Append(chars[RandomNumberGenerator.GetInt32(chars.Length)]);

    return result.ToString();
  }

  /// <summary>
  /// Generates a cryptographically random key whose length is chosen uniformly in [<paramref name="minSize"/>, <paramref name="maxSize"/>].
  /// A variable length prevents solvers from relying on a fixed character count.
  /// </summary>
  public static string GetUniqueKey(int minSize, int maxSize) => GetUniqueKey(minSize, maxSize, Chars);

  /// <inheritdoc cref="GetUniqueKey(int, int)"/>
  public static string GetUniqueKey(int minSize, int maxSize, char[] chars)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(minSize);
    ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, minSize);
    return GetUniqueKey(RandomNumberGenerator.GetInt32(minSize, maxSize + 1), chars);
  }

  /// <summary>Returns a random float in [<paramref name="min"/>, <paramref name="max"/>). Not cryptographically secure.</summary>
  public static float GenerateNextFloat(double min = -3.40282347E+38, double max = 3.40282347E+38)
  {
    var random = new Random();
    var range = max - min;
    var sample = random.NextDouble();
    var scaled = (sample * range) + min;
    return (float)scaled;
  }
}
