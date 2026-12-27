using System.Windows;

namespace PrismSnap;

// Inherited so WPF's SizeChanged/Loaded events on children cannot accidentally
// translate user text while the rest of the UI switches languages.
internal static class UserContent
{
    static readonly DependencyProperty PreserveProperty=DependencyProperty.RegisterAttached(
        "Preserve",typeof(bool),typeof(UserContent),new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.Inherits));
    internal static T Keep<T>(T element) where T:DependencyObject
    {
        element.SetValue(PreserveProperty,true);return element;
    }
    internal static bool Has(DependencyObject element)=>(bool)element.GetValue(PreserveProperty);
}
