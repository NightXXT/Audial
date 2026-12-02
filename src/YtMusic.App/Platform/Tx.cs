using Microsoft.UI.Xaml.Markup;
using YtMusic.Core.Localization;

namespace YtMusic.App.Platform;

/// <summary>A text in the XAML in the app's language: Text="{l:Tx T='Fila'}" (the Portuguese text is the key, see L).</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class Tx : MarkupExtension
{
	public string T { get; set; } = "";

	protected override object ProvideValue()
	{
		return L.T(T);
	}
}
