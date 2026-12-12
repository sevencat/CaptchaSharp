namespace CaptchaSharp.Tests;

/// <summary>
/// Minimal GIF89a reader used to verify the motion captcha output without pulling a decoder dependency into the tests.
/// Supports the subset written by the library: global color table, full-canvas non-interlaced frames, GIF LZW.
/// </summary>
internal static class GifReader
{
  public static GifDocument Read(byte[] data)
  {
    if (data.Length < 13 || data[0] != 'G' || data[1] != 'I' || data[2] != 'F' || data[3] != '8')
      throw new InvalidDataException("Not a GIF file.");

    var position = 6;
    var width = ReadUInt16(data, ref position);
    var height = ReadUInt16(data, ref position);
    var packed = data[position++];
    _ = data[position++]; // background index
    _ = data[position++]; // pixel aspect ratio

    var globalTableSize = (packed & 0x80) != 0 ? 2 << (packed & 0x07) : 0;
    var palette = new byte[globalTableSize * 3];
    Array.Copy(data, position, palette, 0, palette.Length);
    position += palette.Length;

    var frames = new List<GifFrame>();
    var loopCount = 0;
    var delay = 0;

    while (position < data.Length)
    {
      var block = data[position++];
      if (block == 0x3B)
        break;

      if (block == 0x21)
      {
        var label = data[position++];
        var size = data[position++];
        var blockStart = position;
        position += size;

        if (label == 0xF9 && size >= 4)
          delay = data[blockStart + 1] | (data[blockStart + 2] << 8);
        else if (label == 0xFF && size >= 11)
        {
          var identifier = System.Text.Encoding.ASCII.GetString(data, blockStart, size);
          if (identifier == "NETSCAPE2.0")
          {
            var subSize = data[position++];
            if (subSize >= 3)
              loopCount = data[position + 1] | (data[position + 2] << 8);

            position += subSize;
          }
        }

        SkipSubBlocks(data, ref position);
        continue;
      }

      if (block != 0x2C)
        throw new InvalidDataException($"Unexpected GIF block 0x{block:X2} at offset {position - 1}.");

      var frameX = ReadUInt16(data, ref position);
      var frameY = ReadUInt16(data, ref position);
      var frameWidth = ReadUInt16(data, ref position);
      var frameHeight = ReadUInt16(data, ref position);
      var imagePacked = data[position++];
      if ((imagePacked & 0x40) != 0)
        throw new InvalidDataException("Interlaced GIF frames are not supported by the test reader.");
      if ((imagePacked & 0x80) != 0)
        throw new InvalidDataException("Local color tables are not supported by the test reader.");

      var minimumCodeSize = data[position++];
      var compressed = ReadSubBlocks(data, ref position);
      var indices = DecodeLzw(compressed, minimumCodeSize, frameWidth * frameHeight);

      frames.Add(new GifFrame(frameX, frameY, frameWidth, frameHeight, indices, delay));
    }

    return new GifDocument(width, height, palette, frames, loopCount);
  }

  private static byte[] ReadSubBlocks(byte[] data, ref int position)
  {
    using var stream = new MemoryStream();
    while (true)
    {
      var size = data[position++];
      if (size == 0)
        break;

      stream.Write(data, position, size);
      position += size;
    }

    return stream.ToArray();
  }

  private static void SkipSubBlocks(byte[] data, ref int position)
  {
    while (true)
    {
      var size = data[position++];
      if (size == 0)
        break;

      position += size;
    }
  }

  private static ushort ReadUInt16(byte[] data, ref int position)
  {
    var value = (ushort)(data[position] | (data[position + 1] << 8));
    position += 2;
    return value;
  }

  private static byte[] DecodeLzw(byte[] data, int minimumCodeSize, int expectedLength)
  {
    var clearCode = 1 << minimumCodeSize;
    var endCode = clearCode + 1;
    var prefix = new int[4096];
    var suffix = new byte[4096];
    var first = new byte[4096];
    for (var i = 0; i < clearCode; i++)
    {
      suffix[i] = (byte)i;
      first[i] = (byte)i;
    }

    var nextCode = endCode + 1;
    var codeSize = minimumCodeSize + 1;
    var output = new List<byte>(expectedLength);
    var stack = new byte[4096];
    var reader = new BitReader(data);
    var oldCode = -1;

    while (reader.HasBits)
    {
      var code = reader.Read(codeSize);
      if (code == clearCode)
      {
        nextCode = endCode + 1;
        codeSize = minimumCodeSize + 1;
        oldCode = -1;
        continue;
      }

      if (code == endCode)
        break;

      if (oldCode == -1)
      {
        output.Add(suffix[code]);
        oldCode = code;
        continue;
      }

      var current = code;
      var depth = 0;
      if (code >= nextCode)
      {
        stack[depth++] = first[oldCode];
        current = oldCode;
      }

      while (current >= clearCode)
      {
        stack[depth++] = suffix[current];
        current = prefix[current];
      }

      stack[depth++] = suffix[current];
      for (var i = depth - 1; i >= 0; i--)
        output.Add(stack[i]);

      if (nextCode < 4096)
      {
        prefix[nextCode] = oldCode;
        suffix[nextCode] = stack[depth - 1];
        first[nextCode] = first[oldCode];
        nextCode++;
        if (nextCode == (1 << codeSize) && codeSize < 12)
          codeSize++;
      }

      oldCode = code;
    }

    if (output.Count != expectedLength)
      throw new InvalidDataException($"GIF LZW produced {output.Count} pixels, expected {expectedLength}.");

    return output.ToArray();
  }

  private sealed class BitReader(byte[] data)
  {
    private int _bitPosition;

    public bool HasBits => _bitPosition < data.Length * 8;

    public int Read(int count)
    {
      var value = 0;
      for (var i = 0; i < count; i++)
      {
        var bit = (data[_bitPosition >> 3] >> (_bitPosition & 7)) & 1;
        value |= bit << i;
        _bitPosition++;
      }

      return value;
    }
  }
}

internal sealed record GifFrame(int X, int Y, int Width, int Height, byte[] Indices, int DelayHundredths);

internal sealed record GifDocument(int Width, int Height, byte[] Palette, List<GifFrame> Frames, int LoopCount)
{
  public bool IsDark(int frame, int x, int y) => Frames[frame].Indices[(y * Frames[frame].Width) + x] == 1;
}
