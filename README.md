# Image View

[![Release](https://img.shields.io/github/v/release/kreaton/ImageView)](https://github.com/kreaton/ImageView/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![WPF](https://img.shields.io/badge/UI-WPF-lightgrey)
[![GitHub stars](https://img.shields.io/github/stars/kreaton/ImageView?style=flat&logo=github&color=yellow)](https://github.com/kreaton/ImageView/stargazers)

⭐ If Image View earns a place on your machine, [star it on GitHub](https://github.com/kreaton/ImageView). It's free, made by one developer, and stars are how other people find it. I'd also be grateful if you <a href="https://www.buymeacoffee.com/phejndorf"><img src="https://img.shields.io/badge/buy%20me%20a%20coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=black" alt="buy me a coffee ☕" align="top"></a> to show your appreciation.

⬇️ **[Download the installer](https://github.com/kreaton/ImageView/releases/latest/download/ImageView-win-Setup.exe)** · [How to install](#install)

![Image View with a picture open, three files of the folder ticked for export on the left, and the drawing and photo tools beside them](images/screenshot.png)

**A small, fast image viewer and editor, for Windows.**

Open a picture and step through its folder, zoom and pan, crop, rotate and resize, draw arrows, shapes and text, and look up the camera data. Many shortcuts match IrfanView.

## Install

**[Download the installer](https://github.com/kreaton/ImageView/releases/latest/download/ImageView-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it.

The installer isn't code-signed and not many people have downloaded it yet, so expect warnings along the way.

The [illustrated install guide](https://kreaton.github.io/WindowsApps/#install) shows each step, and also covers [other blockers](https://kreaton.github.io/WindowsApps/#blocked) such as Smart App Control, antivirus and work PCs.

**You only need to install it once: the app updates itself.** It checks for a newer version each time it starts, downloads it in the background and installs it when you close the app.

**Coming from KreatonView?** That is what Image View was called up to version 1.0.7. An installed KreatonView updates itself to Image View, and keeps its settings and the formats it opens. Old links to `github.com/kreaton/KreatonView` lead here.

## What it does

- Browse a folder with the arrow keys, sorted as in Explorer, and move, copy, rename or delete files as you go
- Drag a file from the list to Explorer, a mail or another program to copy it there
- **Export many files at once:** tick them in the list, select several with Ctrl or Shift as in Explorer, or take all of them, and write copies to another folder. They can be resized by a percentage, adjusted automatically, freed from red eyes, renamed and numbered on the way. The originals are only read, a changed HEIC or AVIF becomes a JPEG, and files with several pages are copied as they are
- Crop, rotate by a quarter turn or any angle, flip and resize
- **Adjust** light and colour: **Auto improve** sets the sliders to what suits the photo, and you can change them afterwards. Brightness, contrast, highlights, shadows, whites, blacks, warmth, tint, saturation, sharpness, and black and white
- **Remove red eyes** from a flash: it finds the faces itself, and you can click an eye it missed or right-click one to put it back
- **Remove the background:** click what you want to keep, or drag a box around it. Click more things to add them, and right-click a part to take it away again
- Draw rectangles, ellipses, straight or curved lines and arrows, pen and highlighter strokes, text and emoji. Rectangles, ellipses and block arrows can have a fill in another colour than the border. All of it stays movable on a layer of its own until you go to another file; saving writes it into the picture
- Undo and redo
- Image info from EXIF, with a link to the place on a map and a button that sets the date of the file to the date the picture was taken
- Copy a picture, and paste one from the clipboard as a new image or into the open one, where you can move and resize it
- Dark and light theme, full screen
- Make it the default app for the image formats you pick

| | Formats |
|---|---|
| View | JPEG (.jpg, .jpeg, .jpe, .jfif), PNG, TIFF (all pages), WebP, HEIC/HEIF, AVIF, GIF, BMP, ICO |
| Save | PNG, JPEG, WebP, TIFF, BMP, GIF |

## Keyboard shortcuts

F1 lists every shortcut. The most used:

| Key | Action |
| --- | --- |
| ←, → | Previous, next file |
| Home, End | First, last file |
| Page Up, Page Down | Previous, next page of a TIFF |
| +, -, F, 1 | Zoom in, zoom out, fit to the window, actual size |
| Enter or F11 | Full screen |
| I | Image info |
| F2, F7, F8, Del | Rename, move, copy, delete the file |
| X, Ctrl+A | Select the file, or all files, for export |
| Shift+↑, Shift+↓ | Select the files you move over |
| Ctrl+click, Shift+click | In the list: select one more file, or all files up to this one. Keep the button down and drag to take more |
| Ctrl+Shift+E | Export the selected files |
| L, R | Rotate left, right |
| H, V | Flip horizontally, vertically |
| Ctrl+R, Ctrl+U | Resize, rotate by an angle |
| C | Crop |
| Y, K, G | Remove red eyes, remove the background, adjust |
| Q, B, O, N, A, P, M, T, J | Select, rectangle, ellipse, line, arrow, pen, highlighter, text, emoji |
| Shift+A | Block arrow |
| Ctrl+S, Ctrl+Shift+S | Save, save as |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+C, Ctrl+V | Copy the image, paste as a new image |
| Ctrl+Shift+V | Paste into the open picture |

The mouse wheel zooms, dragging pans, and a double-click switches between fit and 100%. Hold Shift while drawing for squares, circles and 45° lines. Click to place an emoji, or drag to choose its size.

What you draw is selected right away: drag it to move it, drag a corner to resize it, and drag the round handle to turn it (with Shift in steps of 15°). Lines and arrows turn by their ends, and the round handle in the middle bends them into a curve; drag it back to the middle to make them straight again. To select something else, press Q and click it.

## Good to know

- The app takes a file or folder as its argument, so it works with **Open with** in Explorer.
- It doesn't change which program opens your pictures unless you ask it to. **File > Default Image Formats…** lists the formats, with the app that opens each one now. Tick the ones you want and click Apply. If another app already opens a format, Windows wants you to confirm: its Settings page opens, where you click each file type and choose Image View. Unticking a format takes Image View off the list again, and Windows then asks which app to use.
- Editing uses 8 bits per colour. Ctrl+S opens Save As instead of overwriting when that would lose something: 16-bit files, multi-page files, TIFFs with camera data or a description, and formats that cannot be written. It also asks first when another program has changed the file since you opened it.
- Adjust, red eye and background removal change the picture when you click **Apply** or press Enter; Esc cancels. Everything happens on your PC.
- The first **Remove Background** on a picture takes a moment, while the model looks at all of it. Each click after that is quick. Save the result as PNG or WebP: a JPEG can't be transparent, so Ctrl+S on one opens Save As.
- Red eyes are found in faces that look more or less at the camera. Click the eyes in other faces, and zoom in first if they are small.
- EXIF, IPTC and XMP are kept when saving JPEG, PNG and WebP. TIFF, BMP and GIF are saved without them.
- Settings are in `%AppData%\ImageView\settings.json`. Until Image View has saved its own, it reads those of KreatonView.
- The only network traffic is the update check against this repository's releases. The map opens in your browser, and only when you click it.
- The **ⓘ** button in the title bar, or **Help > About Image View**, shows the version with its build time and commit, and has a button to check for updates.

## Credits

Made by Per Hejndorf, with Claude (Anthropic). **About** lists the libraries too.

- [Magick.NET](https://github.com/dlemstra/Magick.NET) by Dirk Lemstra (Apache-2.0), with [ImageMagick](https://imagemagick.org), for reading and writing the image formats
- [MobileSAM](https://github.com/ChaoningZhang/MobileSAM) (Apache-2.0), the model that finds what you click, as [exported to ONNX by Acly](https://huggingface.co/Acly/MobileSAM)
- [ONNX Runtime](https://github.com/microsoft/onnxruntime) (MIT), which runs it
- [Velopack](https://velopack.io) (MIT), for installs and updates

© 2026 Per Hejndorf

---

## For developers

The app is built with WPF on .NET 10. Installs and updates use Velopack.

| Folder | What's there |
|---|---|
| `ImageView/Core` | Decoding, saving, EXIF, folder browsing, file operations, settings; the calculations behind adjust, red eye and background removal |
| `ImageView/Drawing` | The open document, undo history, drawing objects |
| `ImageView/Controls` | The image canvas (zoom, pan, crop, draw), the adjust sliders and the icons |
| `ImageView/Models` | The MobileSAM model for background removal |
| `ImageView/Dialogs`, `Themes` | Windows and the dark and light styles |
| `ImageView/MainWindow.xaml.cs` | All actions, with their shortcuts, are defined once in `CreateActions` |
| `ImageView/BuildInfo`, `Updater`, `Program` | Version stamping, background updates and Velopack's start-up hook |
| `ImageView.Tests` | xUnit tests: reading and saving, orientation, turning and cropping, undo, the picture cache, and browsing, moving, deleting, drawing, the clipboard, full screen, the themes, the default formats, the photo tools and updating in the real window |

### Build and run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). You can also open `ImageView.slnx` in a Visual Studio version that supports .NET 10, or in Rider.

```powershell
dotnet build ImageView.slnx
```

```powershell
dotnet run --project ImageView
```

### Test

```powershell
dotnet test ImageView.Tests
```

### Releases

Every push to `main` runs the tests and, if they pass, builds and publishes the next version as a GitHub release (`.github/workflows/release.yml`, which runs `ImageView/BuildRelease.ps1` with [Velopack](https://velopack.io)). To push without releasing, add `[skip ci]` to the commit message. To build an installer locally without publishing, run `ImageView\BuildRelease.ps1 -LocalOnly`. It needs the vpk tool at the same version as the Velopack package:

```powershell
dotnet tool install -g vpk --version 1.3.39-g8d2844f
```

The repository must stay public, because the update check reads its releases without logging in.

### Versioning

Major.Minor is set by hand in [`Directory.Build.props`](Directory.Build.props). `BuildRelease.ps1` continues the patch number from the latest GitHub release with that Major.Minor; local builds are x.y.0. The .NET SDK adds the git commit, and `Directory.Build.props` stamps the build time.

## Changelog

See [CHANGELOG.md](https://github.com/kreaton/ImageView/blob/changelog/CHANGELOG.md) for what changed in each release. It is rebuilt from the commit history after every release (`.github/workflows/changelog.yml`).

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

Image View is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by IrfanView, ImageMagick, Microsoft or any other rights holder. Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library the project uses, with version, licence, source and whether it was modified. It also records where the icon and images came from and how they are licensed.
<!-- notices:end -->
