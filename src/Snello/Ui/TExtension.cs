using System.Windows.Markup;
using Snello.Core;

namespace Snello.Ui;

/// <summary>Testo tradotto in XAML: Text="{u:T 'Testo italiano'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    public string Text { get; set; } = text;
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
