# CaptchaSharp

[![NuGet](https://img.shields.io/nuget/v/Sevencat.Captcha.svg?label=Sevencat.Captcha)](https://www.nuget.org/packages/Sevencat.Captcha)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**CaptchaSharp** 是一个跨平台的 .NET 验证码生成库，图像层完全构建在
[Sevencat.ImageFacade](https://www.nuget.org/packages/Sevencat.ImageFacade) 之上：换一个后端构造参数，
就能在纯托管软渲染、SkiaSharp、OpenCV、ImageSharp 之间切换，业务代码一行不改。

- 支持 **.NET 8**（`net8.0`）与 **.NET 10**（`net10.0`）
- 输出 **PNG / JPEG / GIF**，另有**运动型动画 GIF**（每一帧都是纯噪声，文字只在播放时可见）
- **抗 AI / 抗 OCR**：难度预设（`Legacy` / `Easy` / `Medium` / `Hard`）由可自由组合的技术拼成
- **服务端挑战协议**：单次有效、可过期、限次数，答案只以 HMAC 形式落库
- 默认使用 ImageFacade 内置的文泉驿微米黑字体，**无需安装系统字体**，Docker / CI 开箱可用

---

## 安装

```bash
dotnet add package Sevencat.Captcha
```

库本身只依赖核心包 `Sevencat.ImageFacade`（纯契约 + 软光栅，不含任何编解码）。实际写图需要一个带编解码的后端，例如：

| 后端包 | 后端类型 | 目标框架 | 说明 |
| :--- | :--- | :--- | :--- |
| `Sevencat.ImageFacade.SdcbSimdCodecsAio` | `SoftwareBackend` | `net10.0` | **推荐**。纯托管、无原生依赖、AOT 友好；PNG/JPEG/BMP/GIF/WebP/TIFF/ICO/QOI/PNM 开箱即用，无需 `RegisterCodec` |
| `Sevencat.ImageFacade.SkiaSharp` | `SkiaBackend` | `net8.0`、`net10.0` | 原生 SkiaSharp，`net8.0` 下的首选 |
| `Sevencat.ImageFacade.ImageSharp` | `ImageSharpBackend` | `net8.0`、`net10.0` | 纯托管、格式全（需自行确认 Six Labors Split License） |
| `Sevencat.ImageFacade.OpenCvSharp` | `OpenCvBackend` | `net8.0`、`net10.0` | 已有 OpenCV 依赖时复用 |

---

## 快速开始

```csharp
using CaptchaSharp;
using ImageFacade;
using ImageFacade.SdcbSimdCodecs;   // .NET 8 可换成 ImageFacade.SkiaSharp

// 引擎只建一次，进程内共享（ImageEngine 是线程安全的）。
using var engine = new ImageEngine(new SoftwareBackend(), ownsBackend: true);

var options = new CaptchaOptions().ApplyPreset(CaptchaDifficulty.Medium);
using var renderer = new CaptchaRenderer(options, engine);

var answer = Extensions.GetUniqueKey(5, CaptchaAlphabets.ConfusableFree);
byte[] png = renderer.Generate(answer);
File.WriteAllBytes("captcha.png", png);
```

`CaptchaRenderer` 与参考实现一样是**线程安全的**（配置了 `Seed` 时同一答案生成同一张图，仅用于测试），
可注册为单例。

### 运动验证码（最强抗 AI 截图）

```csharp
var options = new CaptchaOptions().ApplyMotionPreset();   // 240×80、粗体 52px、80 帧 × 40ms
options.MotionDirection = MotionDirection.Any;            // 每张随机方向
using var renderer = new CaptchaRenderer(options, engine);

var gif = renderer.Generate("K7MP");                      // 输出恒为 GIF
```

每一帧都是均匀噪声，只有文字内部的噪点在移动，截图 / 单帧预览里看不到文字。
`MotionStyle.OppositeScroll` 让背景噪声反向滚动，对帧差分析更不友好，但人眼更难读。
GIF 由库内置的编码器写出（全局两色调色板 + GIF LZW），不依赖后端是否支持 GIF 编码。

---

## 服务端挑战协议

图像混淆只是一层，真正限制攻击者的是「一张图只能猜一次」：

```csharp
var captcha = new CaptchaService(
    renderer,
    new InMemoryCaptchaStore(),
    new CaptchaServiceOptions
    {
        Expiration = TimeSpan.FromMinutes(2),   // 默认 2 分钟
        MaxAttempts = 1,                        // 默认 1 次，答错必须换图
        MinLength = 5,
        MaxLength = 7,                          // 变长答案，避免固定字数
        Alphabet = CaptchaAlphabets.ConfusableFree,
        // HmacKey = ...                        // 多节点部署时从密钥库读同一把 32 字节密钥
    });

var challenge = await captcha.CreateChallengeAsync();
// 只把 Id + Image 发给客户端，答案永远不出服务端：
return Ok(new { challenge.Id, Image = challenge.ToDataUrl(), challenge.ExpiresAt });

var result = await captcha.ValidateAsync(challengeId, userAnswer);
if (!result.IsValid) { /* result.RequiresNewChallenge */ }
```

- 答案只存 `HMAC-SHA256(id:answer)`，比较使用固定时间比较
- 命中后只有真正删除成功的那一次请求算通过，并发重放拿不到第二次成功
- 实现了 `ICaptchaStore` 即可换成 Redis / 数据库（单次有效性需要存储侧提供原子 get-and-delete）

---

## 关键配置

| 属性 | 类型 | 默认值 | 说明 |
| :--- | :--- | :--- | :--- |
| `Fonts` | `FontRef[]` | `[FontRef.BuiltIn]` | 字体列表，可混入 `FontRef.Family("Arial")` / `FontRef.FromFile(...)` |
| `Width` / `Height` | `ushort` | 180 / 50 | 输出尺寸 |
| `FontSize` | `byte` | 29 | 字号（`ApplyMotionPreset` 会改成 52） |
| `EncoderType` | `EncoderTypes` | `Png` | 静态图格式（`Png` / `Jpeg` / `Gif`） |
| `TextColor` / `BackgroundColor` / `DrawLinesColor` / `NoiseRateColor` | `Rgba32[]` | 见源码 | 候选颜色，每张图随机取 |
| `DrawLines` / `NoiseRate` | `byte` / `ushort` | 5 / 800 | 经典干扰线与噪点数量 |
| `MaxRotationDegrees` | `byte` | 5 | 整段文字的最大旋转角 |
| `Seed` | `int?` | `null` | 复现用，**生产环境不要设置** |
| `CustomEffects` | `IList<ICaptchaEffect>` | 空 | 编码前对最终图执行的自定义后处理 |

抗 AI 选项（默认全关，即 `Legacy`；用 `ApplyPreset` 一次性打开，之后可逐项覆盖）：

| 属性 | 默认值 | 作用 |
| :--- | :--- | :--- |
| `RandomFontPerCharacter` | `false` | 每个字符独立随机字体 |
| `MaxCharacterRotationDegrees` / `MaxCharacterSkewDegrees` / `MaxBaselineJitter` | 0 | 单字符旋转 / 错切 / 基线抖动 |
| `MinCharacterScale` / `MaxCharacterScale` | 1 / 1 | 单字符缩放范围 |
| `CharacterOverlap` / `CharacterSpacing` | 0 / 0 | 字符重叠比例 / 额外字距 |
| `WarpAmplitude` / `WarpWavelength` / `RippleAmplitude` | 0 / 40 / 0 | 正弦波扭曲与横向涟漪 |
| `InterferenceCurves` | 0 | 穿过文字的贝塞尔曲线数量 |
| `BackgroundGradient` / `BackgroundGradientColors` / `BackgroundTextureIntensity` | `false` / 浅色 / 0 | 渐变背景与半透明涂鸦 |
| `DecoyCharacters` / `DecoyOpacity` / `DecoyAlphabet` | 0 / 0.25 / 默认字母表 | 背景里极淡的假字符，诱导「全读出来」的模型 |
| `GaussianNoiseSigma` / `SaltPepperRate` / `ColorJitter` | 0 | 高斯噪声 / 椒盐噪声 / 单字符偏色 |
| `HollowCharacterProbability` / `HollowOutlineThickness` | 0 / 2 | 空心字概率与描边粗细 |
| `OcclusionShapes` | 0 | 擦除文字局部的笔划 / 圆点 |
| `AnimationFrames` | 0 | 大于 0 切换为运动 GIF |

挑战选项（`CaptchaServiceOptions`）：`Expiration`（2 分钟）、`MaxAttempts`（1）、`CaseSensitive`（`false`，空白总是忽略）、
`MinLength` / `MaxLength`（5 / 7）、`Alphabet`（`ConfusableFree`）、`HmacKey`、`InMemoryStoreCapacity`（100000）。

---

## 后端与自定义效果

`ICaptchaEffect` 在**最终尺寸**的图上按顺序执行，可以直接用 ImageFacade 的绘制 API：

```csharp
sealed class Watermark : ICaptchaEffect
{
  public void Apply(FacadeImage image, CaptchaEffectContext context)
  {
    image.DrawRectangle(
      RectF.FromLTRB(0, 0, image.Width, image.Height),
      Rgba32.Gray,
      width: 1);
  }
}

var options = new CaptchaOptions { CustomEffects = [new Watermark()] };
```

渲染全程只依赖 `ImageEngine` / `FacadeImage` 的公共 API（`Create` / `DrawText` / `DrawLine` / `Resize` /
`AcquirePixels` / `Encode`），所以换后端就是换 `ImageEngine` 的构造参数。若后端不支持当前
`EncoderType`，`Generate` 会抛 `InvalidOperationException` 并提示换成带编解码的后端；`ImageEngine.CanEncode` 可提前判断。

---

## 构建与测试

```bash
dotnet build CaptchaSharp.sln -c Release
dotnet test  CaptchaSharp.sln -c Release
```

测试项目按目标框架选择后端：`net10.0` 跑 `Sevencat.ImageFacade.SdcbSimdCodecsAio`（纯托管，无原生依赖），
`net8.0` 跑该包不提供的资产对应的 `Sevencat.ImageFacade.SkiaSharp`。

生成一组样图（PNG 各难度 + 运动 GIF）：

```bash
dotnet run --project samples/CaptchaSharp.Sample -c Release
# 输出到 samples/CaptchaSharp.Sample/bin/Release/net10.0/captchas/
```

---

## 许可

[Apache License 2.0](LICENSE)。内置字体为文泉驿微米黑（Apache-2.0 / GPLv3 + 字体嵌入例外，走 Apache-2.0 分支）。
