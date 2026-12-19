package br.com.audial.playback

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * Uma linha dá a volta inteira na borda do vidro das barras: verde, no sentido do relógio, quando algo conecta (o PC,
 * um fone, uma caixa, o carro); vermelha, no sentido contrário, quando a conexão falha ou cai; roxa quando o Audial
 * achou um aparelho e pergunta se quer conectar. Cada aviso tem um número novo, para o mesmo resultado duas vezes
 * seguidas aparecer de novo.
 */
object ConnectionFlash {
    enum class Kind { Connected, Failed, Ask }

    data class Event(val kind: Kind, val id: Long, val at: Long = System.currentTimeMillis()) {
        val ok: Boolean get() = kind != Kind.Failed
    }

    private val _last = MutableStateFlow<Event?>(null)
    val last: StateFlow<Event?> = _last

    private var count = 0L

    @Synchronized
    fun ok() { _last.value = Event(Kind.Connected, ++count) }

    @Synchronized
    fun fail() { _last.value = Event(Kind.Failed, ++count) }

    @Synchronized
    fun ask() { _last.value = Event(Kind.Ask, ++count) }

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
