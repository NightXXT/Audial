package br.com.audial.playback

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * O vidro das barras pisca verde quando algo conecta (o PC, um fone, uma caixa, o carro) e vermelho quando a conexão
 * falha ou cai, e volta ao normal. Cada aviso tem um número novo, para o mesmo resultado duas vezes seguidas piscar
 * de novo.
 */
object ConnectionFlash {
    data class Event(val ok: Boolean, val id: Long, val at: Long = System.currentTimeMillis())

    private val _last = MutableStateFlow<Event?>(null)
    val last: StateFlow<Event?> = _last

    private var count = 0L

    @Synchronized
    fun ok() { _last.value = Event(true, ++count) }

    @Synchronized
    fun fail() { _last.value = Event(false, ++count) }

    private var shownId = 0L
    private var shownAt = 0L

    /**
     * Esta barra deve mostrar [e]? Sim se nenhuma mostrou ainda (até 10 s depois: ao abrir o app, a conexão chega antes
     * da tela) ou se outra barra começou a mostrar há menos de uma volta (as barras piscam juntas). Um aviso já mostrado não volta
     * quando a barra reaparece (ao fechar o Tocando agora, por exemplo).
     */
    @Synchronized
    fun shouldShow(e: Event): Boolean {
        val now = System.currentTimeMillis()
        if (e.id == shownId) return now - shownAt < 1_100
        if (now - e.at > 10_000) return false
        shownId = e.id
        shownAt = now
        return true
    }
}
