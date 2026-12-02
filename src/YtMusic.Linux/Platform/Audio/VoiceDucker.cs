namespace YtMusic.App.Platform.Audio;

/// <summary>
/// "Abaixar a música quando alguém fala" ainda não existe no Linux: no Windows ele lê os medidores de cada app no
/// mixer do sistema (WASAPI). No Linux o caminho seria ler os fluxos do PipeWire. Por enquanto o ajuste é aceito e
/// não faz nada, para o NativeAudioPlayer (que entra por link) compilar igual.
/// </summary>
internal sealed class VoiceDucker
{
	public static VoiceDucker Instance { get; } = new VoiceDucker();

	public void Configure(bool enabled, double depth)
	{
	}
}
