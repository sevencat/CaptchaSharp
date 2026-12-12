using CaptchaSharp;
using ImageFacade;
using ImageFacade.SdcbSimdCodecs;

// Output goes to the directory passed as the first argument, else alongside the binaries.
var outputDirectory = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "captchas"));
Directory.CreateDirectory(outputDirectory);

using var engine = new ImageEngine(new SoftwareBackend(), ownsBackend: true);

Generate("legacy", new CaptchaOptions { Seed = 1 });
Generate("easy", new CaptchaOptions { Seed = 1 }.ApplyPreset(CaptchaDifficulty.Easy));
Generate("medium", new CaptchaOptions { Seed = 1 }.ApplyPreset(CaptchaDifficulty.Medium));
Generate("hard", new CaptchaOptions { Seed = 1 }.ApplyPreset(CaptchaDifficulty.Hard));
GeneratePreview();
GenerateMotion();
GenerateMotionStatic();

Console.WriteLine($"Images written to {outputDirectory}");

void Generate(string name, CaptchaOptions options)
{
  using var renderer = new CaptchaRenderer(options, engine);
  File.WriteAllBytes(Path.Combine(outputDirectory, $"{name}.png"), renderer.Generate("AB12CD"));
}

// Larger preview: font size and character spacing are scaled with the canvas so the glyphs keep
// roughly their natural proportions instead of being stretched by the final resize.
void GeneratePreview()
{
  var options = new CaptchaOptions
  {
    Width = 320,
    Height = 100,
    FontSize = 58,
    CharacterSpacing = 14,
    Seed = 2026,
  }.ApplyPreset(CaptchaDifficulty.Medium);

  using var renderer = new CaptchaRenderer(options, engine);
  File.WriteAllBytes(Path.Combine(outputDirectory, "preview.png"), renderer.Generate("H7K3M"));
}

void GenerateMotion()
{
  var options = new CaptchaOptions { Seed = 1 }.ApplyMotionPreset();
  options.AnimationFrames = 40;
  using var renderer = new CaptchaRenderer(options, engine);
  File.WriteAllBytes(Path.Combine(outputDirectory, "motion.gif"), renderer.Generate("K7MP"));
}

// Same layout as the motion preset, but rendered as a static image so the glyph band can be inspected.
void GenerateMotionStatic()
{
  var options = new CaptchaOptions { Seed = 1 }.ApplyMotionPreset();
  options.AnimationFrames = 0;
  using var renderer = new CaptchaRenderer(options, engine);
  File.WriteAllBytes(Path.Combine(outputDirectory, "motion-static.png"), renderer.Generate("K7MP"));
}
