using System.Windows;

namespace Microsoft.Web.WebView2.Wpf;

/// <summary>
/// Test stub matching the runtime type name of <c>Microsoft.Web.WebView2.Wpf.WebView2</c>
/// without taking a NuGet dependency on WebView2.
/// </summary>
internal sealed class WebView2 : FrameworkElement
{
    public object? CoreWebView2 { get; set; }
}
