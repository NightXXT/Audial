namespace YtMusic.Mobile.Platform;

/// <summary>
/// Espaço tomado pela barra de status, pela barra de navegação e pelo teclado (em pixels de tela do Uno).
/// O Android 15+ desenha o app por baixo das barras (edge-to-edge); a tela usa isto como margem.
/// A MainActivity atualiza quando o sistema avisa.
/// </summary>
public static class SystemBars
{
	public static Thickness Insets { get; private set; }

	public static event Action? Changed;

	public static void Set(Thickness insets)
	{
		if (insets == Insets)
		{
			return;
		}
		Insets = insets;
		Changed?.Invoke();
	}
}
