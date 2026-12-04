namespace YtMusic.Mobile.Platform;

/// <summary>
/// Economia de bateria: diz se o app está na tela (tela acesa e o Audial na frente) e se o Android pediu para
/// remover as animações. Com o app escondido, nada se redesenha: a onda para, a barra não anda e o player deixa
/// de avisar a posição (a música segue tocando normal; quem avisa o fim da faixa é o próprio ExoPlayer).
/// </summary>
public static class Power
{
	private static bool _visible = true;

	/// <summary>O app está visível (o MainActivity avisa em OnStart/OnStop; tela apagada também chama OnStop).</summary>
	public static bool Visible => _visible;

	/// <summary>Muda quando o app aparece ou some. Chega na thread principal.</summary>
	public static event Action<bool>? VisibleChanged;

	public static void SetVisible(bool visible)
	{
		if (_visible == visible)
		{
			return;
		}
		_visible = visible;
		if (visible)
		{
			// a pessoa pode ter mudado o "remover animações" enquanto o app estava escondido
			_reduceMotion = null;
		}
		VisibleChanged?.Invoke(visible);
	}

	private static bool? _reduceMotion;

	/// <summary>
	/// "Remover animações" ligado nas Acessibilidades (ou escala de animação 0 nas Opções do desenvolvedor, ou o
	/// modo de economia de bateria forte de alguns celulares). Lido de novo sempre que o app volta para a tela.
	/// </summary>
	public static bool ReduceMotion => _reduceMotion ??= ReadReduceMotion();

	private static bool ReadReduceMotion()
	{
#if __ANDROID__
		try
		{
			global::Android.Content.ContentResolver? resolver = global::Android.App.Application.Context.ContentResolver;
			if (resolver != null)
			{
				float scale = global::Android.Provider.Settings.Global.GetFloat(resolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f);
				return scale == 0f;
			}
		}
		catch
		{
		}
#endif
		return false;
	}
}
