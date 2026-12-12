namespace CaptchaSharp.Tests;

public class ExtensionsTests
{
  [Fact]
  public void GetSaveOptions_WithPng_ReturnsPngFormat()
  {
    Assert.Equal(ImageFormat.Png, Extensions.GetSaveOptions(EncoderTypes.Png).Format);
  }

  [Fact]
  public void GetSaveOptions_WithJpeg_ReturnsJpegFormat()
  {
    Assert.Equal(ImageFormat.Jpeg, Extensions.GetSaveOptions(EncoderTypes.Jpeg).Format);
  }

  [Fact]
  public void GetSaveOptions_WithInvalidEncoderType_ThrowsArgumentException()
  {
    var invalidType = (EncoderTypes)255;
    _ = Assert.Throws<ArgumentException>(() => Extensions.GetSaveOptions(invalidType));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  [InlineData(6)]
  [InlineData(12)]
  public void GetUniqueKey_ReturnsStringWithExpectedLength(int size)
  {
    var key = Extensions.GetUniqueKey(size);
    Assert.Equal(size, key.Length);
  }

  [Fact]
  public void GetUniqueKey_WithCustomChars_UsesOnlyProvidedCharacters()
  {
    var allowedChars = new[] { 'A', 'B', '1', '2' };
    var key = Extensions.GetUniqueKey(32, allowedChars);

    Assert.Equal(32, key.Length);
    Assert.All(key, c => Assert.Contains(c, allowedChars));
  }

  [Fact]
  public void GenerateNextFloat_ReturnsValueWithinRequestedRange()
  {
    var min = 0.5;
    var max = 2.0;

    foreach (var _ in Enumerable.Range(0, 50))
    {
      var value = Extensions.GenerateNextFloat(min, max);
      Assert.InRange(value, (float)min, (float)max);
    }
  }

  [Fact]
  public void GetUniqueKey_WithLengthRange_ReturnsKeysWithinRangeFromAlphabet()
  {
    var alphabet = CaptchaAlphabets.ConfusableFree;
    var keys = Enumerable.Range(0, 300).Select(_ => Extensions.GetUniqueKey(4, 7, alphabet)).ToList();

    Assert.All(keys, key =>
    {
      Assert.InRange(key.Length, 4, 7);
      Assert.All(key, c => Assert.Contains(c, alphabet));
    });
    Assert.Equal([4, 5, 6, 7], keys.Select(k => k.Length).Distinct().Order());
  }

  [Fact]
  public void GetUniqueKey_WithMaxSizeBelowMinSize_Throws()
    => Assert.Throws<ArgumentOutOfRangeException>(() => Extensions.GetUniqueKey(6, 5));

  [Fact]
  public void GetUniqueKey_WithEmptyAlphabet_Throws()
    => Assert.Throws<ArgumentException>(() => Extensions.GetUniqueKey(6, []));

  [Theory]
  [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
  [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
  [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, "image/gif")]
  [InlineData(new byte[] { 0x42, 0x4D }, "image/bmp")]
  public void DetectContentType_ReadsMagicBytes(byte[] bytes, string expected)
    => Assert.Equal(expected, Extensions.DetectContentType(bytes));

  [Fact]
  public void DetectContentType_WithUnknownData_ReturnsOctetStream()
    => Assert.Equal("application/octet-stream", Extensions.DetectContentType([1, 2, 3]));
}
