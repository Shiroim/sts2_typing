using System.Reflection;
using Godot;
using Typing;

public partial class Checks : Node
{
    const int FontSize = 26;
    static TextServer Server => TextServerManager.GetPrimaryInterface();

    public override void _Ready()
    {
        try
        {
            VerifyLocaleOrder();
            VerifyRegionalGlyphs();
            GD.Print("TYPING_FONTS_PASS");
            GetTree().Quit(0);
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex);
            GetTree().Quit(1);
        }
    }

    static void VerifyLocaleOrder()
    {
        const BindingFlags privateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        var order = typeof(ChatPanel).GetMethod("GetLinuxFontFamilies", privateStatic)!;
        foreach (var (locale, expectedRegion, sourceHan) in new[]
        {
            ("zh-Hans-CN", "SC", "Source Han Sans SC"),
            ("zh_Hant_TW", "TC", "Source Han Sans TC"),
            ("zh-Hant-HK", "HK", "Source Han Sans HC"),
            ("zh_Hant_MO", "HK", "Source Han Sans HC"),
            ("ja-JP", "JP", "Source Han Sans"),
            ("ko_KR", "KR", "Source Han Sans K")
        })
        {
            var families = (string[])order.Invoke(null, [locale])!;
            string noto = "Noto Sans CJK " + expectedRegion;
            int firstCjk = Array.FindIndex(families, family => family.StartsWith("Noto Sans CJK ", StringComparison.Ordinal));
            Require(firstCjk >= 0 && firstCjk + 1 < families.Length && families[firstCjk] == noto && families[firstCjk + 1] == sourceHan && families[^1] == "Microsoft YaHei",
                $"Regional preference for {locale}: {noto}, {sourceHan}");
        }
    }

    static void VerifyRegionalGlyphs()
    {
        string fixtures = System.Environment.GetEnvironmentVariable("TYPING_FONT_FIXTURES")
            ?? throw new InvalidOperationException("TYPING_FONT_FIXTURES must point to the two Noto CJK fixture fonts.");
        using var sc = Load(Path.Combine(fixtures, "NotoSansCJKsc-Regular.otf"));
        using var jp = Load(Path.Combine(fixtures, "NotoSansCJKjp-Regular.otf"));
        var scGlyph = Shape(sc, "骨", "zh_Hans");
        var jpGlyph = Shape(jp, "骨", "ja_JP");
        var scPoints = Outline(scGlyph);
        var jpPoints = Outline(jpGlyph);
        Require(scPoints.Length > 0 && jpPoints.Length > 0 && !scPoints.SequenceEqual(jpPoints),
            $"U+9AA8 real outlines differ between Noto CJK SC ({scGlyph.Index}) and JP ({jpGlyph.Index})");

        var plain = Shape(jp, "侮", "ja_JP");
        var alternate = Shape(jp, "侮\uFE00", "ja_JP");
        long expected = Server.FontGetGlyphIndex(plain.Font, FontSize, 0x4FAE, 0xFE00);
        Require(expected > 0 && plain.Index != alternate.Index && alternate.Index == expected,
            $"U+4FAE + U+FE00 shapes to the alternate Noto CJK JP glyph ({plain.Index} → {alternate.Index})");
    }

    static FontFile Load(string path)
    {
        var font = new FontFile { AllowSystemFallback = false, MultichannelSignedDistanceField = true };
        if (font.LoadDynamicFont(path) == Error.Ok) return font;

        font.Dispose();
        throw new InvalidOperationException($"Could not load {path}");
    }

    static (Rid Font, int Index) Shape(Font font, string text, string locale)
    {
        using var line = new TextLine();
        if (!line.AddString(text, font, FontSize, locale)) throw new InvalidOperationException($"Could not add text {text}");
        using var glyph = Server.ShapedTextGetGlyphs(line.GetRid()).Single();
        var rid = glyph["font_rid"].AsRid();
        int index = glyph["index"].AsInt32();
        if (!rid.IsValid || index == 0) throw new InvalidOperationException($"Missing glyph for {locale} {text}");
        return (rid, index);
    }

    static Vector3[] Outline((Rid Font, int Index) glyph)
    {
        using var contours = Server.FontGetGlyphContours(glyph.Font, FontSize, glyph.Index);
        return contours["points"].AsVector3Array();
    }

    static void Require(bool passed, string check)
    {
        if (!passed) throw new InvalidOperationException(check);
        GD.Print($"PASS {check}");
    }
}
