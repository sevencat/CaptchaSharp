namespace CaptchaSharp.Tests;

/// <summary>
/// Creates the backend used by the tests. .NET 10 tests run on the pure managed SdcbSimdCodecsAio backend
/// (no native dependency); .NET 8 tests use SkiaSharp because SdcbSimdCodecsAio only ships a net10.0 asset.
/// </summary>
internal static class TestEngine
{
  public static ImageEngine Create()
  {
#if NET10_0
    return new ImageEngine(new ImageFacade.SdcbSimdCodecs.SoftwareBackend(), ownsBackend: true);
#else
    return new ImageEngine(new ImageFacade.SkiaSharp.SkiaBackend(), ownsBackend: true);
#endif
  }
}
