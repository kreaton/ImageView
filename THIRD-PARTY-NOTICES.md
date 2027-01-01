# Third-party notices

**Image View** is © 2026 Per Hejndorf and is licensed under the [MIT License](LICENSE), except where stated below. This file lists the third-party components and assets it uses, each under its own licence. Licence texts and copyright notices are kept by the upstream projects at the *Source* links; where a licence requires its notice to travel with binaries, the upstream package already carries it.

_Last reviewed: 2027-01-01. Versions are the ones resolved in this repository at that date; Dependabot keeps them current, so check the project files for the exact version of a given release._

## Libraries included in the application

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| Magick.NET-Q8-AnyCPU, with Magick.NET.Core | 15.1.2 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/Magick.NET-Q8-AnyCPU/15.1.2) · [source](https://github.com/dlemstra/Magick.NET) | No |
| ImageMagick and the image libraries built into Magick.NET (libheif, libjpeg-turbo, libpng, libtiff, libwebp and others) | as resolved | ImageMagick License; each library under its own licence | [source](https://github.com/ImageMagick/ImageMagick) | No |
| Microsoft.ML.OnnxRuntime (with the native ONNX Runtime) | 1.32.0 | MIT | [NuGet](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime/1.32.0) · [source](https://github.com/microsoft/onnxruntime) | No |
| System.Numerics.Tensors | as ONNX Runtime requires | MIT | [NuGet](https://www.nuget.org/packages/System.Numerics.Tensors) · [source](https://github.com/dotnet/runtime) | No |
| Windows SDK projection for .NET (Microsoft.Windows.SDK.NET, WinRT.Runtime) | as the .NET SDK supplies | MIT (C#/WinRT); Windows SDK licence | [NuGet](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref) · [source](https://github.com/microsoft/CsWinRT) | No |
| Velopack | 1.3.39-g8d2844f | MIT | [NuGet](https://www.nuget.org/packages/Velopack/1.3.39-g8d2844f) · [source](https://github.com/velopack/velopack) | No |

The licence texts of ImageMagick and every library inside Magick.NET are in `Magick.NET-Notice.txt`, which is installed with the app.

## Model included in the application

| File | Licence | Source | Modified |
|---|---|---|---|
| `mobile_sam_image_encoder.onnx`, `sam_mask_decoder_multi.onnx` | MobileSAM: Apache License 2.0, included as `Models/LICENSE-MobileSAM.txt`. The ONNX export is published under MIT | [ONNX export by Acly](https://huggingface.co/Acly/MobileSAM) · [MobileSAM](https://github.com/ChaoningZhang/MobileSAM), based on [Segment Anything](https://github.com/facebookresearch/segment-anything) by Meta (Apache License 2.0) | No |

## Assets

| Asset | Licence | Notes |
|---|---|---|
| App icon (`ImageView/Assets/ImageView.ico`) | MIT, as this repository | Made for this project |
| Toolbar icons (`ImageView/Controls/Icon.cs`) | MIT, as this repository | Drawn for this project |
| Buy Me a Coffee button (`ImageView/Assets/bmc-button.png`) | Buy Me a Coffee brand asset | Used as a link to the author's page |
| Screenshot (`images/screenshot.png`) | MIT, as this repository | Taken of the app itself |

## Used only for tests, not included in the application

| Picture (`ImageView.Tests/TestImages`, from [scikit-image](https://github.com/scikit-image/scikit-image)) | Licence |
|---|---|
| `astronaut.png` | NASA, public domain |
| `cat.png` | Stefan van der Walt, CC0 |
| `coffee.png` | Rachel Michetti, CC0 |
| `rocket.png` | SpaceX, public domain |

## Used from Windows, not included

| Component | Notes |
|---|---|
| Face detector (Windows.Media.FaceAnalysis) | Finds the faces for red eye removal |

## Runtime requirements, not included

| Component | Licence | Source |
|---|---|---|
| .NET 10 Desktop Runtime | MIT | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0); the installer adds it when missing |

## Development tools, not included

| Tool | Licence | Used for |
|---|---|---|
| xUnit, Microsoft.NET.Test.Sdk | Apache-2.0 / MIT | The test project |
| vpk (Velopack CLI) | MIT | Packing releases |
