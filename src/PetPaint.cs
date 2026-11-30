using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VPet_Simulator.Core;

namespace VPetCompanion;

internal sealed class PetPaint : IDisposable
{
    private static readonly DependencyPropertyDescriptor SourceProperty =
        DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
    private readonly Dictionary<Image, BitmapSource?> originals = new();
    // A cropped frame refers to a potentially very large sheet. Weak keys let the
    // game's normal cache eviction release those sheets, independently of our pixel cache.
    private readonly ConditionalWeakTable<BitmapSource, Dictionary<Int32Rect, WeakReference<BitmapSource>>> frames = new();
    private readonly Queue<BitmapSource> recent = new();
    private long recentBytes;
    private SpriteColors transform;
    private bool writing;

    public PetPaint(Main pet, PetPalette palette)
    {
        transform = new SpriteColors(palette);
        foreach (var image in pet.Core.Graph.CommUIElements.Values.OfType<Image>()) Attach(image);
        Attach(FoodAnimation.FoodGrid.Back);
        Attach(FoodAnimation.FoodGrid.Front);
    }

    private void Attach(Image image)
    {
        if (!originals.TryAdd(image, null)) return;
        SourceProperty.AddValueChanged(image, SourceChanged);
        SourceChanged(image, EventArgs.Empty);
    }

    private void SourceChanged(object? sender, EventArgs args)
    {
        if (writing || sender is not Image image) return;
        var source = image.Source as BitmapSource;
        originals[image] = source;
        if (source == null) return;
        // Picture.Run assigns an unfrozen BitmapImage. Wait until WPF finishes
        // attaching its inheritance context before replacing it, before rendering.
        image.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(() =>
        {
            if (ReferenceEquals(image.Source,source) && originals.ContainsKey(image))
                Display(image,source);
        }));
    }

    public void Change(PetPalette palette)
    {
        transform = new SpriteColors(palette);
        frames.Clear();
        recent.Clear();
        recentBytes=0;
        foreach (var (image, source) in originals)
            if (source != null) Display(image,source);
    }

    private void Display(Image image, BitmapSource source)
    {
        var crop = source as CroppedBitmap;
        var sheet = crop?.Source ?? source;
        var rect = crop?.SourceRect ?? Int32Rect.Empty;
        var sheetFrames = frames.GetOrCreateValue(sheet);
        if (!sheetFrames.TryGetValue(rect, out var weak) || !weak.TryGetTarget(out var result))
        {
            result=transform.Apply(source);
            if (result != source)
            {
                sheetFrames[rect]=new WeakReference<BitmapSource>(result);
                recent.Enqueue(result);
                recentBytes+=(long)result.PixelWidth*result.PixelHeight*4;
                while (recentBytes > 48L*1024*1024 && recent.Count > 1)
                {
                    var old=recent.Dequeue();
                    recentBytes-=(long)old.PixelWidth*old.PixelHeight*4;
                }
            }
        }
        if (ReferenceEquals(image.Source,result)) return;
        writing=true;
        try { image.SetCurrentValue(Image.SourceProperty,result); }
        finally { writing=false; }
    }

    public void Dispose()
    {
        foreach (var (image,source) in originals)
        {
            SourceProperty.RemoveValueChanged(image,SourceChanged);
            if(source != null) image.SetCurrentValue(Image.SourceProperty,source);
        }
        originals.Clear();
        recent.Clear();
        frames.Clear();
    }
}
