# Third-party notices

**KreatonView** is © 2026 Per Hejndorf and is licensed under the [MIT License](LICENSE), except where stated below. This file lists the third-party components and assets it uses, each under its own licence. Licence texts and copyright notices are kept by the upstream projects at the *Source* links; where a licence requires its notice to travel with binaries, the upstream package already carries it.

_Last reviewed: 2026-12-30. Versions are the ones resolved in this repository at that date; Dependabot keeps them current, so check the project files for the exact version of a given release._

## Libraries included in the application

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| Magick.NET-Q8-AnyCPU, with Magick.NET.Core | 15.1.2 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/Magick.NET-Q8-AnyCPU/15.1.2) · [source](https://github.com/dlemstra/Magick.NET) | No |
| ImageMagick and the image libraries built into Magick.NET (libheif, libjpeg-turbo, libpng, libtiff, libwebp and others) | as resolved | ImageMagick License; each library under its own licence | [source](https://github.com/ImageMagick/ImageMagick) | No |
| Velopack | 1.3.39-g8d2844f | MIT | [NuGet](https://www.nuget.org/packages/Velopack/1.3.39-g8d2844f) · [source](https://github.com/velopack/velopack) | No |

The licence texts of ImageMagick and every library inside Magick.NET are in `Magick.NET-Notice.txt`, which is installed with the app.

## Assets

| Asset | Licence | Notes |
|---|---|---|
| App icon (`KreatonView/Assets/KreatonView.ico`) | MIT, as this repository | Made for this project |
| Toolbar icons (`KreatonView/Controls/Icon.cs`) | MIT, as this repository | Drawn for this project |
| Buy Me a Coffee button (`KreatonView/Assets/bmc-button.png`) | Buy Me a Coffee brand asset | Used as a link to the author's page |
| Screenshot (`images/screenshot.png`) | MIT, as this repository | Taken of the app itself |

## Runtime requirements, not included

| Component | Licence | Source |
|---|---|---|
| .NET 10 Desktop Runtime | MIT | [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0); the installer adds it when missing |

## Development tools, not included

| Tool | Licence | Used for |
|---|---|---|
| xUnit, Microsoft.NET.Test.Sdk | Apache-2.0 / MIT | The test project |
| vpk (Velopack CLI) | MIT | Packing releases |
