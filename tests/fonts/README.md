# Font fallback regression

Use Godot 4.5.1 .NET with its advanced text server. Set `TYPING_FONT_FIXTURES` to a directory containing the official Noto CJK Sans 2.004 [Simplified Chinese](https://github.com/notofonts/noto-cjk/blob/Sans2.004/Sans/OTF/SimplifiedChinese/NotoSansCJKsc-Regular.otf) and [Japanese](https://github.com/notofonts/noto-cjk/blob/Sans2.004/Sans/OTF/Japanese/NotoSansCJKjp-Regular.otf) regular OTF files. The runner loads these files without installing them.

From the mod repository root, run the following with `Sts2Dir` set to the game installation and `TypingDll` set to the built DLL.

```powershell
dotnet build tests/fonts/FontChecks.csproj "-p:Sts2Dir=$gamePath" "-p:TypingDll=$typingDll"
& $godotConsole --headless --path tests/fonts --quit-after 360
```

Success produces `TYPING_FONTS_PASS`. The checks exercise the compiled mod's regional preference order and Godot's real font glyph outlines and variation selector handling. They do not require a Linux game installation.
