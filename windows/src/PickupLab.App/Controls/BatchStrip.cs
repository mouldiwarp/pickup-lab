using System.Windows;
using System.Windows.Media;
using PickupLab.App.Themes;
using PickupLab.App.ViewModels;
using PickupLab.Core;

namespace PickupLab.App.Controls;

/// One block per pickup in a batch, in serial order, coloured by its latest result (BatchStrip in BatchViews.swift).
public sealed class BatchStrip : FrameworkElement
{
    public static readonly DependencyProperty VerdictsProperty = DependencyProperty.Register(
        nameof(Verdicts), typeof(IReadOnlyList<QcVerdict?>), typeof(BatchStrip),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<QcVerdict?>? Verdicts { get => (IReadOnlyList<QcVerdict?>?)GetValue(VerdictsProperty); set => SetValue(VerdictsProperty, value); }

    public BatchStrip() => ToolTip = Tips.BatchStrip;

    protected override void OnRender(DrawingContext dc)
    {
        if (Verdicts is not { Count: > 0 } v || ActualWidth <= 0) return;
        double gap = v.Count > 40 ? 1 : 2, w = Math.Max(0.5, (ActualWidth - gap * (v.Count - 1)) / v.Count);
        // Something to hover between the blocks too.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), 2, 2));
        for (var i = 0; i < v.Count; i++)
            dc.DrawRectangle(ThemeColors.Brush(v[i] is { } x ? VerdictStyle.Of(x).Color : "#408E8E8E"), null, new Rect(i * (w + gap), 0, w, ActualHeight));
        dc.Pop();
    }
}
