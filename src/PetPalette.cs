using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VPetCompanion;

internal sealed record BubbleColors(string Background, string Outline, string Text, string Accent)
{
    public bool IsValid() => PetPalette.Valid(Background) && PetPalette.Valid(Outline) &&
        PetPalette.Valid(Text) && PetPalette.Valid(Accent);
}

internal sealed record BalloonStatus(Phase Phase, string Text, BubbleColors Bubble);

internal sealed record PetPalette(string Hair, string Eyes, string Fabric, string Trim, BubbleColors Bubble)
{
    public static readonly PetPalette Purple = new("#EAE6F6", "#A28ACA", "#FBF9FF", "#B4A3D8",
        new("#F7F2FF", "#85709F", "#483958", "#D7C9EF"));
    public static readonly PetPalette Green = new("#85D6BC", "#198878", "#F0FCF6", "#287664",
        new("#EEFBF5", "#487A68", "#274C42", "#B3E1CD"));
    public static readonly PetPalette Orange = new("#F49042", "#D8551F", "#FFF0D6", "#725041",
        new("#FFF4E7", "#99613F", "#593C30", "#F7C49A"));
    public static readonly PetPalette Original = new("#C4C2C3", "#FFCB68", "#FFFFFF", "#CB7070",
        new("#FFF6E9", "#865766", "#503641", "#F7C7C8"));

    public static bool Valid(string? s) => s is { Length: 7 } && s[0] == '#' &&
        int.TryParse(s.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
    public static Color ColorOf(string s) => (Color)ColorConverter.ConvertFromString(s);
    public bool SameSprite(PetPalette? other) => other != null && Hair == other.Hair && Eyes == other.Eyes &&
        Fabric == other.Fabric && Trim == other.Trim;
    public bool IsValid() => Valid(Hair) && Valid(Eyes) && Valid(Fabric) && Valid(Trim);
}

internal sealed record PaletteSettings(string Selected,
    [property: JsonPropertyName("ChatGPT")] PetPalette Purple,
    [property: JsonPropertyName("Claude")] PetPalette Orange,
    PetPalette Green, BubbleColors OriginalBubble)
{
    public static readonly PaletteSettings Default = new("Purple", PetPalette.Purple, PetPalette.Orange,
        PetPalette.Green, PetPalette.Original.Bubble);

    [JsonIgnore]
    public PetPalette Current => Selected switch
    {
        "Green" => Green,
        "Orange" => Orange,
        "Original" => PetPalette.Original with { Bubble = OriginalBubble },
        _ => Purple
    };

    public PaletteSettings WithCurrent(PetPalette p) => Selected switch
    {
        "Green" => this with { Green = p },
        "Orange" => this with { Orange = p },
        "Original" => this with { OriginalBubble = p.Bubble },
        _ => this with { Purple = p }
    };

    public static PaletteSettings Load(string path)
    {
        PaletteSettings? saved;
        try { saved = JsonSerializer.Deserialize<PaletteSettings>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Default; }
        if (saved == null) return Default;

        static PetPalette Restore(PetPalette? p, PetPalette fallback)
        {
            if (p?.IsValid() != true) return fallback;
            return p.Bubble?.IsValid() == true ? p : p with { Bubble = fallback.Bubble };
        }
        // Before Green had its own slot, the editable Purple palette held the mint design.
        bool legacy = saved.Green == null;
        var result = new PaletteSettings(
            saved.Selected switch { "Claude" => "Orange", "Green" or "Orange" or "Original" => saved.Selected, _ => "Purple" },
            legacy ? PetPalette.Purple : Restore(saved.Purple, PetPalette.Purple),
            Restore(saved.Orange, PetPalette.Orange),
            Restore(legacy ? saved.Purple : saved.Green, PetPalette.Green),
            saved.OriginalBubble?.IsValid() == true ? saved.OriginalBubble : PetPalette.Original.Bubble);
        if (legacy || result.Selected != saved.Selected)
        {
            try { result.Save(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return result;
    }

    public void Save(string path)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(this)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

// Map the stock artist's fill colors, retaining the original highlights, edges and alpha.
// White fabric is identified by connectivity to sweater stripes, since highlights and socks also use white.
internal sealed class SpriteColors
{
    private readonly record struct Shift(short R, short G, short B, bool Stripe);
    private readonly Shift[] map = new Shift[64 * 64 * 64];
    private readonly PetPalette colors;
    private readonly Color cloth;

    public SpriteColors(PetPalette colors)
    {
        this.colors = colors;
        cloth = PetPalette.ColorOf(colors.Fabric);
        var hair = PetPalette.ColorOf(colors.Hair);
        var eyes = PetPalette.ColorOf(colors.Eyes);
        var trim = PetPalette.ColorOf(colors.Trim);
        var white = Colors.White;
        void Key(byte r, byte g, byte b, Color target, int inner, int outer, bool stripe = false)
        {
            for (int ir = Math.Max(0, r-outer) >> 2; ir <= Math.Min(255,r+outer) >> 2; ir++)
            for (int ig = Math.Max(0, g-outer) >> 2; ig <= Math.Min(255,g+outer) >> 2; ig++)
            for (int ib = Math.Max(0, b-outer) >> 2; ib <= Math.Min(255,b+outer) >> 2; ib++)
            {
                int distance = Math.Max(Math.Abs(ir*4+2-r), Math.Max(Math.Abs(ig*4+2-g), Math.Abs(ib*4+2-b)));
                double amount = Math.Clamp((outer-distance)/(double)(outer-inner), 0, 1);
                if (amount == 0) continue;
                map[(ir<<12)|(ig<<6)|ib] = new Shift((short)Math.Round((target.R-r)*amount),
                    (short)Math.Round((target.G-g)*amount), (short)Math.Round((target.B-b)*amount), stripe && distance <= inner);
            }
        }
        if (colors.Hair != PetPalette.Original.Hair)
        {
            Key(196,194,195,hair,12,29);
            Key(224,237,244,Mix(hair,white,.48),3,10);
        }
        if (colors.Eyes != PetPalette.Original.Eyes)
        {
            Key(159,118,99,Mix(eyes,Colors.Black,.45),5,14);
            Key(255,203,104,eyes,7,22);
            Key(255,232,185,Mix(eyes,white,.44),6,18);
        }
        if (colors.Trim != PetPalette.Original.Trim)
        {
            Key(203,112,112,trim,8,19);
            Key(155,74,74,Mix(trim,Colors.Black,.29),6,15);
        }
        if (colors.Fabric != PetPalette.Original.Fabric || colors.Trim != PetPalette.Original.Trim)
            Key(244,206,205,Mix(cloth,trim,.40),8,17,true);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R+(b.R-a.R)*t),(byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));

    public BitmapSource Apply(BitmapSource source)
    {
        if (colors.SameSprite(PetPalette.Original)) return source;
        int width = source.PixelWidth, height = source.PixelHeight, count = checked(width * height);
        var rgba = new byte[checked(count * 4)];
        var bitmap = source.Format == PixelFormats.Bgra32 ? source :
            new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        bitmap.CopyPixels(rgba, width*4, 0);
        bool tintWhite = colors.Fabric != PetPalette.Original.Fabric;
        var fabric = tintWhite ? new byte[count] : Array.Empty<byte>();
        var queue = tintWhite ? new int[count] : Array.Empty<int>();
        int tail = 0;
        for (int i=0; i<count; i++)
        {
            int j=i*4;
            if (rgba[j+3]==0) continue;
            int b=rgba[j], g=rgba[j+1], r=rgba[j+2];
            var shift=map[((r>>2)<<12)|((g>>2)<<6)|(b>>2)];
            if (tintWhite)
            {
                if (shift.Stripe) { queue[tail++]=i; fabric[i]=2; }
                else if (r>=234 && g>=234 && b>=234 && Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))<=9)
                    fabric[i]=1;
            }
            rgba[j]=(byte)Math.Clamp(b+shift.B,0,255);
            rgba[j+1]=(byte)Math.Clamp(g+shift.G,0,255);
            rgba[j+2]=(byte)Math.Clamp(r+shift.R,0,255);
        }
        void Visit(int i)
        {
            if (fabric[i]!=1) return;
            fabric[i]=2;
            queue[tail++]=i;
            int j=i*4;
            rgba[j]=(byte)Math.Max(0,rgba[j]+cloth.B-255);
            rgba[j+1]=(byte)Math.Max(0,rgba[j+1]+cloth.G-255);
            rgba[j+2]=(byte)Math.Max(0,rgba[j+2]+cloth.R-255);
        }
        for (int head=0; head<tail; head++)
        {
            int i=queue[head], x=i%width;
            if(x>0) Visit(i-1);
            if(x+1<width) Visit(i+1);
            if(i>=width) Visit(i-width);
            if(i+width<count) Visit(i+width);
        }
        var result=BitmapSource.Create(width,height,source.DpiX,source.DpiY,PixelFormats.Bgra32,null,rgba,width*4);
        result.Freeze();
        return result;
    }
}
