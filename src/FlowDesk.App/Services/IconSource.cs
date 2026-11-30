using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Services;

public sealed class IconSource : DependencyObject
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(IconSource), new PropertyMetadata("", OnPathChanged));
    public static string GetPath(DependencyObject element) => (string)element.GetValue(PathProperty);
    public static void SetPath(DependencyObject element, string value) => element.SetValue(PathProperty, value);
    public static readonly DependencyProperty ExeNameProperty = DependencyProperty.RegisterAttached(
        "ExeName", typeof(string), typeof(IconSource), new PropertyMetadata("", OnPathChanged));
    public static string GetExeName(DependencyObject element) => (string)element.GetValue(ExeNameProperty);
    public static void SetExeName(DependencyObject element, string value) => element.SetValue(ExeNameProperty, value);
    public static readonly DependencyProperty AumidProperty = DependencyProperty.RegisterAttached(
        "Aumid", typeof(string), typeof(IconSource), new PropertyMetadata("", OnPathChanged));
    public static string GetAumid(DependencyObject element) => (string)element.GetValue(AumidProperty);
    public static void SetAumid(DependencyObject element, string value) => element.SetValue(AumidProperty, value);
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph", typeof(string), typeof(IconSource), new PropertyMetadata("", OnPathChanged));
    public static string GetGlyph(DependencyObject element) => (string)element.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject element, string value) => element.SetValue(GlyphProperty, value);
    public static readonly DependencyProperty FallbackProperty = DependencyProperty.RegisterAttached(
        "Fallback", typeof(FrameworkElement), typeof(IconSource), new PropertyMetadata(null, OnFallbackChanged));
    public static FrameworkElement? GetFallback(DependencyObject element) => element.GetValue(FallbackProperty) as FrameworkElement;
    public static void SetFallback(DependencyObject element, FrameworkElement value) => element.SetValue(FallbackProperty, value);
    private static void OnFallbackChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is Image image) UpdateFallback(image);
    }
    internal static void UpdateFallback(Image image)
    {
        if (GetFallback(image) is { } fallback)
            fallback.Visibility = image.Source is null ? Visibility.Visible : Visibility.Collapsed;
    }
    private static void OnPathChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is Image image) _ = Icons.LoadAsync(image, GetPath(image), GetExeName(image), GetAumid(image));
        else if (element is IconSourceElement icon)
            _ = Icons.LoadAsync(icon, GetPath(icon), GetExeName(icon), GetAumid(icon), GetGlyph(icon));
    }
}
