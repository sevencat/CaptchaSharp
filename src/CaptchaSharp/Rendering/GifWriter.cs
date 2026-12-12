namespace CaptchaSharp.Rendering;

/// <summary>
/// Minimal GIF89a writer for motion captchas. Every frame uses the same two-color palette and covers the whole canvas,
/// so the encoder only has to emit 1-bit indices, a loop extension and per-frame delays.
/// </summary>
internal static class GifWriter
{
  private const byte BackgroundIndex = 0;
  private const byte ForegroundIndex = 1;

  public static byte[] Encode(int width, int height, Rgba32 background, Rgba32 foreground, IReadOnlyList<byte[]> frames, int delayHundredths)
  {
    using var stream = new MemoryStream();
    stream.Write("GIF89a"u8);

    WriteUInt16(stream, (ushort)width);
    WriteUInt16(stream, (ushort)height);

    // Global color table, 2 entries, no interlace, no sort, background index 0, square pixels.
    stream.WriteByte(0x80);
    stream.WriteByte(BackgroundIndex);
    stream.WriteByte(0);

    stream.WriteByte(background.R);
    stream.WriteByte(background.G);
    stream.WriteByte(background.B);
    stream.WriteByte(foreground.R);
    stream.WriteByte(foreground.G);
    stream.WriteByte(foreground.B);

    // NETSCAPE2.0: loop forever.
    stream.WriteByte(0x21);
    stream.WriteByte(0xFF);
    stream.WriteByte(0x0B);
    stream.Write("NETSCAPE2.0"u8);
    stream.WriteByte(0x03);
    stream.WriteByte(0x01);
    WriteUInt16(stream, 0);
    stream.WriteByte(0x00);

    foreach (var frame in frames)
    {
      // Graphic control extension: disposal = do not dispose, no transparency, delay in 1/100 s.
      stream.WriteByte(0x21);
      stream.WriteByte(0xF9);
      stream.WriteByte(0x04);
      stream.WriteByte(0x04);
      WriteUInt16(stream, (ushort)Math.Max(0, delayHundredths));
      stream.WriteByte(0x00);
      stream.WriteByte(0x00);

      // Image descriptor: full canvas, no local color table, not interlaced.
      stream.WriteByte(0x2C);
      WriteUInt16(stream, 0);
      WriteUInt16(stream, 0);
      WriteUInt16(stream, (ushort)width);
      WriteUInt16(stream, (ushort)height);
      stream.WriteByte(0x00);

      WriteImageData(stream, frame);
    }

    stream.WriteByte(0x3B);
    return stream.ToArray();
  }

  private static void WriteImageData(Stream stream, byte[] indices)
  {
    const int minimumCodeSize = 2;
    stream.WriteByte(minimumCodeSize);

    var data = Compress(indices, minimumCodeSize);
    for (var offset = 0; offset < data.Count; offset += 255)
    {
      var count = Math.Min(255, data.Count - offset);
      stream.WriteByte((byte)count);
      for (var i = 0; i < count; i++)
        stream.WriteByte(data[offset + i]);
    }

    stream.WriteByte(0x00);
  }

  private static List<byte> Compress(byte[] indices, int minimumCodeSize)
  {
    var output = new List<byte>(indices.Length / 2);
    var clearCode = 1 << minimumCodeSize;
    var endCode = clearCode + 1;
    var nextCode = endCode + 1;
    var codeSize = minimumCodeSize + 1;
    var table = new Dictionary<int, int>(4096);
    var bits = 0u;
    var bitCount = 0;

    void Emit(int code)
    {
      bits |= (uint)code << bitCount;
      bitCount += codeSize;
      while (bitCount >= 8)
      {
        output.Add((byte)(bits & 0xFF));
        bits >>= 8;
        bitCount -= 8;
      }
    }

    Emit(clearCode);

    if (indices.Length == 0)
    {
      Emit(endCode);
      if (bitCount > 0)
        output.Add((byte)(bits & 0xFF));
      return output;
    }

    var prefix = (int)indices[0];
    for (var i = 1; i < indices.Length; i++)
    {
      var value = indices[i];
      var key = (prefix << 8) | value;
      if (table.TryGetValue(key, out var code))
      {
        prefix = code;
        continue;
      }

      Emit(prefix);
      if (nextCode < 4096)
      {
        table[key] = nextCode;
        if (nextCode == (1 << codeSize) && codeSize < 12)
          codeSize++;

        nextCode++;
      }
      else
      {
        Emit(clearCode);
        table.Clear();
        nextCode = endCode + 1;
        codeSize = minimumCodeSize + 1;
      }

      prefix = value;
    }

    Emit(prefix);
    Emit(endCode);
    if (bitCount > 0)
      output.Add((byte)(bits & 0xFF));

    return output;
  }

  private static void WriteUInt16(Stream stream, ushort value)
  {
    stream.WriteByte((byte)(value & 0xFF));
    stream.WriteByte((byte)(value >> 8));
  }
}
