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
}
